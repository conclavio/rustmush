using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioDollLegendEntry
    {
        public char Glyph;
        public string Section = string.Empty;
        public string Facet = string.Empty;
    }

    public sealed class StudioDollModel
    {
        public string View = "top";
        public int Width;
        public int Height;
        public readonly List<string> Rows = new List<string>();
        public readonly List<StudioDollLegendEntry> Legend = new List<StudioDollLegendEntry>();
    }

    public sealed class StudioUnitLookModel
    {
        public readonly List<string> Units = new List<string>();
        public string Label = string.Empty;
        public string Short = string.Empty;
        public string Model = string.Empty;
        public int SizeWidthCm = 400;
        public int SizeHeightCm = 200;
        public readonly Dictionary<string, string> Weapons = new Dictionary<string, string>(StringComparer.Ordinal);
        public StudioDollModel Doll;
        public bool HasSprites;
    }

    public sealed class StudioLookValidationIssue
    {
        public bool IsError;
        public string Message = string.Empty;
    }

    public sealed class StudioUnitLookCoverageRow
    {
        public string UnitId = string.Empty;
        public string Label = string.Empty;
        public string UnitClass = string.Empty;
        public bool IsShip;
        public string CoveredByLookId = string.Empty;
    }

    public sealed class StudioLookBindingFinding
    {
        public bool IsError;
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioLookUnitBindingAuditReport
    {
        public int BoundUnitsMatched;
        public int TotalBoundUnits;
        public readonly List<string> CoveredSections = new List<string>();
        public readonly List<string> MissingSections = new List<string>();
        public readonly List<char> OrphanLegendGlyphs = new List<char>();
        public readonly List<string> MissingWeaponSlots = new List<string>();
        public readonly List<string> OrphanWeaponSlots = new List<string>();
        public int ErrorCount;
        public int WarningCount;
        public int BindingScore = 100;
        public readonly List<StudioLookBindingFinding> Findings = new List<StudioLookBindingFinding>();
    }

    /// <summary>
    /// Pure C# parity model for Unit Looks, Damage Paper-Doll Grid Painter, Baked 3D Model
    /// assignment, and Unit-to-Look coverage (mirrors `web/src/lib/content/look-editor.ts`
    /// and `crates/mush-pixel/src/look.rs`).
    /// </summary>
    public static class TacSimLookStudioModel
    {
        public const int DollMaxW = 24;
        public const int DollMaxH = 16;
        public const int MaxSizeCm = 100000;

        public static StudioUnitLookModel Parse(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return null;
            if (!doc["units"].IsArray && doc["label"].AsString() == null) return null;

            var model = new StudioUnitLookModel
            {
                Label = doc.Str("label", string.Empty),
                Short = doc.Str("short", string.Empty),
                Model = doc.Str("model", string.Empty),
                HasSprites = doc["sprites"].IsObject,
            };
            ContentStudioCatalog.ReadStringList(doc["units"], model.Units);
            var sz = doc["size_cm"].AsArray();
            if (sz != null && sz.Count >= 2)
            {
                model.SizeWidthCm = sz[0].AsInt(400);
                model.SizeHeightCm = sz[1].AsInt(200);
            }
            var weaponsObj = doc["weapons"].AsObject();
            if (weaponsObj != null)
            {
                foreach (var kv in weaponsObj)
                {
                    if (kv.Value.Kind == JsonKind.String)
                        model.Weapons[kv.Key] = kv.Value.AsString(string.Empty);
                }
            }

            if (doc["doll"].IsObject)
            {
                var d = doc["doll"];
                var doll = new StudioDollModel
                {
                    View = string.Equals(d.Str("view", "top"), "upright", StringComparison.Ordinal) ? "upright" : "top",
                };
                var rowsArr = d["rows"].AsArray();
                if (rowsArr != null)
                {
                    for (int i = 0; i < rowsArr.Count; i++)
                    {
                        if (rowsArr[i].Kind == JsonKind.String)
                            doll.Rows.Add(rowsArr[i].AsString(string.Empty));
                    }
                }
                doll.Height = doll.Rows.Count;
                doll.Width = doll.Rows.Count > 0 ? doll.Rows[0].Length : 0;
                var legendObj = d["legend"].AsObject();
                if (legendObj != null)
                {
                    foreach (var kv in legendObj)
                    {
                        if (string.IsNullOrEmpty(kv.Key) || !kv.Value.IsObject) continue;
                        doll.Legend.Add(new StudioDollLegendEntry
                        {
                            Glyph = kv.Key[0],
                            Section = kv.Value.Str("section", string.Empty),
                            Facet = kv.Value.Str("facet", string.Empty),
                        });
                    }
                }
                model.Doll = doll;
            }

            return model;
        }

        /// <summary>Write a look into the document it was read from. A field that the model does not know stays.</summary>
        public static JsonNode ApplyToDoc(JsonNode originalDoc, StudioUnitLookModel look)
        {
            var outObj = originalDoc != null && originalDoc.IsObject ? originalDoc.Clone() : JsonNode.NewObject();
            var unitsArr = JsonNode.NewArray();
            for (int i = 0; i < look.Units.Count; i++)
                unitsArr.Add(JsonNode.FromString(look.Units[i]));
            outObj["units"] = unitsArr;
            outObj["label"] = JsonNode.FromString(look.Label ?? string.Empty);
            outObj["short"] = JsonNode.FromString(look.Short ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(look.Model))
                outObj["model"] = JsonNode.FromString(look.Model.Trim());
            else
                outObj.RemoveKey("model");

            var szArr = JsonNode.NewArray();
            szArr.Add(JsonNode.FromLong(Math.Max(1, Math.Min(MaxSizeCm, look.SizeWidthCm))));
            szArr.Add(JsonNode.FromLong(Math.Max(1, Math.Min(MaxSizeCm, look.SizeHeightCm))));
            outObj["size_cm"] = szArr;

            outObj.RemoveKey("weapons");
            if (look.Weapons.Count > 0)
            {
                var wObj = JsonNode.NewObject();
                int written = 0;
                foreach (var kv in look.Weapons)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        wObj[kv.Key.Trim()] = JsonNode.FromString(kv.Value.Trim());
                        written++;
                    }
                }
                if (written > 0) outObj["weapons"] = wObj;
            }

            if (look.Doll != null)
            {
                var dObj = outObj["doll"].IsObject ? outObj["doll"] : JsonNode.NewObject();
                var oldLegend = dObj["legend"];
                dObj["view"] = JsonNode.FromString(look.Doll.View == "upright" ? "upright" : "top");
                var rowsArr = JsonNode.NewArray();
                for (int i = 0; i < look.Doll.Rows.Count; i++)
                    rowsArr.Add(JsonNode.FromString(look.Doll.Rows[i]));
                dObj["rows"] = rowsArr;

                var legObj = JsonNode.NewObject();
                for (int i = 0; i < look.Doll.Legend.Count; i++)
                {
                    var e = look.Doll.Legend[i];
                    if (e.Glyph == '.' || char.IsWhiteSpace(e.Glyph)) continue;
                    string glyph = e.Glyph.ToString();
                    var entryObj = oldLegend.IsObject && oldLegend[glyph].IsObject ? oldLegend[glyph] : JsonNode.NewObject();
                    entryObj["section"] = JsonNode.FromString(e.Section ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(e.Facet))
                        entryObj["facet"] = JsonNode.FromString(e.Facet.Trim());
                    else
                        entryObj.RemoveKey("facet");
                    legObj[glyph] = entryObj;
                }
                dObj["legend"] = legObj;
                outObj["doll"] = dObj;
            }
            else
            {
                outObj.RemoveKey("doll");
            }

            return outObj;
        }

        public static void PaintCell(StudioDollModel doll, int x, int y, char glyph, bool mirrorHorizontal)
        {
            if (doll == null || y < 0 || y >= doll.Rows.Count || x < 0 || x >= doll.Width) return;
            string row = doll.Rows[y] ?? string.Empty;
            if (row.Length < doll.Width) row = row + new string('.', doll.Width - row.Length);
            char[] chars = row.ToCharArray();
            chars[x] = glyph;
            if (mirrorHorizontal)
            {
                int mx = doll.Width - 1 - x;
                if (mx >= 0 && mx < chars.Length)
                    chars[mx] = glyph;
            }
            doll.Rows[y] = new string(chars);
        }

        public static char SampleGlyph(StudioDollModel doll, int x, int y)
        {
            if (doll == null || y < 0 || y >= doll.Rows.Count || x < 0 || x >= doll.Width) return '.';
            string row = doll.Rows[y] ?? string.Empty;
            return x < row.Length ? row[x] : '.';
        }

        public static bool FloodFill(StudioDollModel doll, int x, int y, char glyph, bool mirrorHorizontal)
        {
            if (doll == null) return false;
            int w = doll.Width;
            int h = doll.Rows.Count;
            if (w <= 0 || h <= 0 || x < 0 || x >= w || y < 0 || y >= h) return false;
            char[][] grid = new char[h][];
            for (int ry = 0; ry < h; ry++)
            {
                string r = doll.Rows[ry] ?? string.Empty;
                if (r.Length >= w) grid[ry] = r.Substring(0, w).ToCharArray();
                else grid[ry] = (r + new string('.', w - r.Length)).ToCharArray();
            }
            char target = grid[y][x];
            if (target == glyph) return false;

            bool changed = false;
            void FillFrom(int sx, int sy)
            {
                if (sx < 0 || sx >= w || sy < 0 || sy >= h) return;
                if (grid[sy][sx] != target) return;
                var q = new Queue<(int cx, int cy)>();
                grid[sy][sx] = glyph;
                changed = true;
                q.Enqueue((sx, sy));
                while (q.Count > 0)
                {
                    var (cx, cy) = q.Dequeue();
                    int[] dx = { -1, 1, 0, 0 };
                    int[] dy = { 0, 0, -1, 1 };
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = cx + dx[k];
                        int ny = cy + dy[k];
                        if (nx >= 0 && nx < w && ny >= 0 && ny < h && grid[ny][nx] == target)
                        {
                            grid[ny][nx] = glyph;
                            q.Enqueue((nx, ny));
                        }
                    }
                }
            }

            FillFrom(x, y);
            if (mirrorHorizontal)
                FillFrom(w - 1 - x, y);

            if (!changed) return false;
            for (int ry = 0; ry < h; ry++)
                doll.Rows[ry] = new string(grid[ry]);
            return true;
        }

        public static bool ShiftGrid(StudioDollModel doll, int dx, int dy)
        {
            if (doll == null || (dx == 0 && dy == 0)) return false;
            int w = doll.Width;
            int h = doll.Rows.Count;
            if (w <= 0 || h <= 0) return false;
            var next = new List<string>(h);
            for (int y = 0; y < h; y++)
            {
                int sy = y - dy;
                string src = sy >= 0 && sy < h ? (doll.Rows[sy] ?? string.Empty) : string.Empty;
                char[] row = new char[w];
                for (int x = 0; x < w; x++)
                {
                    int sx = x - dx;
                    row[x] = (sx >= 0 && sx < w && sx < src.Length) ? src[sx] : '.';
                }
                next.Add(new string(row));
            }
            doll.Rows.Clear();
            doll.Rows.AddRange(next);
            return true;
        }

        public static bool FlipHorizontal(StudioDollModel doll)
        {
            if (doll == null || doll.Width <= 0 || doll.Rows.Count == 0) return false;
            int w = doll.Width;
            for (int y = 0; y < doll.Rows.Count; y++)
            {
                string r = doll.Rows[y] ?? string.Empty;
                string padded = r.Length >= w ? r.Substring(0, w) : r + new string('.', w - r.Length);
                char[] chars = padded.ToCharArray();
                Array.Reverse(chars);
                doll.Rows[y] = new string(chars);
            }
            return true;
        }

        public static void ResizeGrid(StudioDollModel doll, int nextW, int nextH)
        {
            if (doll == null) return;
            int w = Math.Max(1, Math.Min(DollMaxW, nextW));
            int h = Math.Max(1, Math.Min(DollMaxH, nextH));
            var nextRows = new List<string>(h);
            for (int y = 0; y < h; y++)
            {
                string row = y < doll.Rows.Count ? doll.Rows[y] : string.Empty;
                if (row.Length >= w)
                    nextRows.Add(row.Substring(0, w));
                else
                    nextRows.Add(row + new string('.', w - row.Length));
            }
            doll.Rows.Clear();
            doll.Rows.AddRange(nextRows);
            doll.Width = w;
            doll.Height = h;
        }

        public static int PruneUnusedLegend(StudioDollModel doll)
        {
            if (doll == null) return 0;
            var drawn = new HashSet<char>();
            for (int y = 0; y < doll.Rows.Count; y++)
            {
                string row = doll.Rows[y];
                for (int x = 0; x < row.Length; x++)
                {
                    char c = row[x];
                    if (c != '.' && c != ' ') drawn.Add(c);
                }
            }
            int removed = 0;
            for (int i = doll.Legend.Count - 1; i >= 0; i--)
            {
                if (!drawn.Contains(doll.Legend[i].Glyph))
                {
                    doll.Legend.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        public static StudioDollModel BuildStarterDoll(string view)
        {
            if (string.Equals(view, "upright", StringComparison.Ordinal))
            {
                var d = new StudioDollModel { View = "upright", Width = 12, Height = 11 };
                d.Rows.AddRange(new[]
                {
                    "....HHHH....",
                    "....HHHH....",
                    ".LL.TTTT.RR.",
                    ".LL.TTTT.RR.",
                    ".LL.TTTT.RR.",
                    ".LL.CCCC.RR.",
                    "....CCCC....",
                    "...ll..rr...",
                    "...ll..rr...",
                    "...ll..rr...",
                    "..lll..rrr..",
                });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'H', Section = "head" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'T', Section = "torso", Facet = "front" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'C', Section = "torso" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'L', Section = "left_arm" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'R', Section = "right_arm" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'l', Section = "left_leg" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'r', Section = "right_leg" });
                return d;
            }
            var top = new StudioDollModel { View = "top", Width = 14, Height = 8 };
            top.Rows.AddRange(new[]
            {
                "ll.FFFFFFFF.rr",
                "ll.LHHHHHHR.rr",
                "ll.LHHTTTHR.rr",
                "ll.LHHTTTHR.rr",
                "ll.LHHTTTHR.rr",
                "ll.LHEEEEHR.rr",
                "ll.LHEEEEHR.rr",
                "ll.BBBBBBBB.rr",
            });
            top.Legend.Add(new StudioDollLegendEntry { Glyph = 'F', Section = "hull", Facet = "front" });
            top.Legend.Add(new StudioDollLegendEntry { Glyph = 'B', Section = "hull", Facet = "rear" });
            top.Legend.Add(new StudioDollLegendEntry { Glyph = 'L', Section = "hull", Facet = "left" });
            top.Legend.Add(new StudioDollLegendEntry { Glyph = 'R', Section = "hull", Facet = "right" });
            top.Legend.Add(new StudioDollLegendEntry { Glyph = 'H', Section = "hull" });
            top.Legend.Add(new StudioDollLegendEntry { Glyph = 'T', Section = "turret" });
            top.Legend.Add(new StudioDollLegendEntry { Glyph = 'E', Section = "engine" });
            top.Legend.Add(new StudioDollLegendEntry { Glyph = 'l', Section = "left_track" });
            top.Legend.Add(new StudioDollLegendEntry { Glyph = 'r', Section = "right_track" });
            return top;
        }

        public static List<StudioLookValidationIssue> Validate(StudioUnitLookModel look, IReadOnlyList<StudioModelCatalogEntry> models = null)
        {
            var issues = new List<StudioLookValidationIssue>();
            if (look == null)
            {
                issues.Add(new StudioLookValidationIssue { IsError = true, Message = "Look document is null." });
                return issues;
            }
            if (look.Units.Count == 0)
            {
                issues.Add(new StudioLookValidationIssue { IsError = true, Message = "Look must target at least one unit id." });
            }
            else
            {
                var seenUnits = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < look.Units.Count; i++)
                {
                    string uid = (look.Units[i] ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(uid))
                        issues.Add(new StudioLookValidationIssue { IsError = true, Message = "Look contains a blank unit id." });
                    else if (!seenUnits.Add(uid))
                        issues.Add(new StudioLookValidationIssue { IsError = false, Message = $"Duplicate unit binding '{uid}'." });
                }
            }
            if (string.IsNullOrWhiteSpace(look.Label))
                issues.Add(new StudioLookValidationIssue { IsError = true, Message = "Label cannot be empty." });
            if (string.IsNullOrWhiteSpace(look.Short))
                issues.Add(new StudioLookValidationIssue { IsError = true, Message = "Short badge code cannot be empty." });
            if (look.SizeWidthCm <= 0 || look.SizeHeightCm <= 0 || look.SizeWidthCm > MaxSizeCm || look.SizeHeightCm > MaxSizeCm)
                issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"size_cm [{look.SizeWidthCm}, {look.SizeHeightCm}] out of bounds." });

            if (!string.IsNullOrWhiteSpace(look.Model) && models != null && models.Count > 0)
            {
                StudioModelCatalogEntry matched = null;
                for (int i = 0; i < models.Count; i++)
                {
                    if (string.Equals(models[i].Id, look.Model.Trim(), StringComparison.Ordinal))
                    {
                        matched = models[i];
                        break;
                    }
                }
                if (matched == null)
                {
                    issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Baked model '{look.Model}' is not in the shipped model catalog." });
                }
                else if (matched.SizeWidthCm > 0 && matched.SizeHeightCm > 0 && look.SizeWidthCm > 0 && look.SizeHeightCm > 0)
                {
                    long lw = look.SizeWidthCm;
                    long lh = look.SizeHeightCm;
                    long mw = matched.SizeWidthCm;
                    long mh = matched.SizeHeightCm;
                    if (Math.Abs(mh - lh) * 50L > lh)
                        issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Look height {lh} cm exceeds 2% tolerance of model '{matched.Id}' height ({mh} cm)." });
                    if (mw * 2L < lw || mw > lw * 2L)
                        issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Look width {lw} cm is outside 0.5x-2x of model '{matched.Id}' width ({mw} cm)." });
                }
            }
            else if (string.IsNullOrWhiteSpace(look.Model) && !look.HasSprites)
            {
                issues.Add(new StudioLookValidationIssue { IsError = false, Message = "Look has neither a baked model nor hand-drawn sprites." });
            }

            if (look.Doll != null)
            {
                var d = look.Doll;
                if (d.Width <= 0 || d.Height <= 0 || d.Width > DollMaxW || d.Height > DollMaxH)
                    issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Doll grid {d.Width}x{d.Height} exceeds {DollMaxW}x{DollMaxH}." });

                var legSet = new HashSet<char>();
                var counts = new Dictionary<char, int>();
                for (int i = 0; i < d.Legend.Count; i++)
                {
                    var e = d.Legend[i];
                    if (e.Glyph == '.' || char.IsWhiteSpace(e.Glyph))
                        issues.Add(new StudioLookValidationIssue { IsError = true, Message = "Legend glyph cannot be '.' or whitespace." });
                    if (string.IsNullOrWhiteSpace(e.Section))
                        issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Legend '{e.Glyph}' requires a section name." });
                    if (!legSet.Add(e.Glyph))
                        issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Legend glyph '{e.Glyph}' is declared more than once." });
                }
                for (int y = 0; y < d.Rows.Count; y++)
                {
                    string row = d.Rows[y];
                    if (row.Length != d.Width)
                        issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Doll row {y} width {row.Length} != {d.Width}." });
                    for (int x = 0; x < row.Length; x++)
                    {
                        char c = row[x];
                        if (c == '.' || c == ' ') continue;
                        if (!legSet.Contains(c))
                            issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Doll row {y} uses unmapped glyph '{c}'." });
                        counts[c] = counts.TryGetValue(c, out int prev) ? prev + 1 : 1;
                    }
                }
                for (int i = 0; i < d.Legend.Count; i++)
                {
                    char g = d.Legend[i].Glyph;
                    if (!counts.ContainsKey(g))
                        issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Legend glyph '{g}' is never drawn." });
                }
            }

            return issues;
        }

        public static List<StudioUnitLookCoverageRow> ComputeCoverage(ContentStudioCatalog catalog)
        {
            var rows = new List<StudioUnitLookCoverageRow>();
            if (catalog == null) return rows;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < catalog.Looks.Count; i++)
            {
                var lk = catalog.Looks[i];
                for (int j = 0; j < lk.Units.Count; j++)
                {
                    if (!map.ContainsKey(lk.Units[j]))
                        map[lk.Units[j]] = lk.Id;
                }
            }
            for (int i = 0; i < catalog.Units.Count; i++)
            {
                var u = catalog.Units[i];
                rows.Add(new StudioUnitLookCoverageRow
                {
                    UnitId = u.UnitId,
                    Label = u.Label,
                    UnitClass = u.UnitClass,
                    IsShip = u.IsShip,
                    CoveredByLookId = map.TryGetValue(u.UnitId, out string lkId) ? lkId : string.Empty,
                });
            }
            return rows;
        }

        private static string DefaultWeaponBadge(string slotId)
        {
            string low = (slotId ?? string.Empty).ToLowerInvariant();
            if (low.Contains("autocannon")) return "30MM";
            if (low.Contains("cannon")) return "105";
            if (low.Contains("laser")) return "LSR";
            if (low.Contains("machine_gun") || low == "mg") return "MG";
            if (low.Contains("missile")) return "MSL";
            var sb = new StringBuilder();
            for (int i = 0; i < low.Length && sb.Length < 4; i++)
            {
                char ch = low[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                    sb.Append(char.ToUpperInvariant(ch));
            }
            return sb.Length > 0 ? sb.ToString() : "WPN";
        }

        public static StudioLookUnitBindingAuditReport AuditUnitBinding(
            StudioUnitLookModel look,
            IReadOnlyList<StudioUnitCatalogEntry> catalogUnits)
        {
            var rep = new StudioLookUnitBindingAuditReport
            {
                TotalBoundUnits = look != null ? look.Units.Count : 0,
            };
            if (look == null || catalogUnits == null || catalogUnits.Count == 0) return rep;

            var byId = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            for (int i = 0; i < catalogUnits.Count; i++)
                byId[catalogUnits[i].UnitId] = catalogUnits[i];

            var matched = new List<StudioUnitCatalogEntry>();
            for (int i = 0; i < look.Units.Count; i++)
            {
                string uid = (look.Units[i] ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(uid) || uid == "*") continue;
                if (byId.TryGetValue(uid, out StudioUnitCatalogEntry u))
                {
                    matched.Add(u);
                }
                else
                {
                    rep.Findings.Add(new StudioLookBindingFinding
                    {
                        IsError = true,
                        Code = "UNKNOWN_BOUND_UNIT",
                        Message = $"Look binds unknown unit '{uid}' (not in shipped unit catalog).",
                    });
                }
            }
            rep.BoundUnitsMatched = matched.Count;

            var unionSections = new List<string>();
            var unionSectionSet = new HashSet<string>(StringComparer.Ordinal);
            var unionFacets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var unionWeapons = new List<string>();
            var unionWeaponSet = new HashSet<string>(StringComparer.Ordinal);
            bool hasSectionMeta = false;

            for (int i = 0; i < matched.Count; i++)
            {
                var u = matched[i];
                if (u.Sections.Count > 0)
                {
                    hasSectionMeta = true;
                    for (int s = 0; s < u.Sections.Count; s++)
                    {
                        if (unionSectionSet.Add(u.Sections[s]))
                            unionSections.Add(u.Sections[s]);
                    }
                }
                foreach (var kv in u.SectionFacets)
                {
                    if (!unionFacets.TryGetValue(kv.Key, out var fSet))
                    {
                        fSet = new HashSet<string>(StringComparer.Ordinal);
                        unionFacets[kv.Key] = fSet;
                    }
                    for (int f = 0; f < kv.Value.Count; f++) fSet.Add(kv.Value[f]);
                }
                for (int w = 0; w < u.WeaponSlots.Count; w++)
                {
                    if (unionWeaponSet.Add(u.WeaponSlots[w]))
                        unionWeapons.Add(u.WeaponSlots[w]);
                }
            }

            var coveredSet = new HashSet<string>(StringComparer.Ordinal);
            if (look.Doll != null && hasSectionMeta)
            {
                for (int i = 0; i < look.Doll.Legend.Count; i++)
                {
                    var e = look.Doll.Legend[i];
                    string sec = (e.Section ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(sec) || !unionSectionSet.Contains(sec))
                    {
                        rep.OrphanLegendGlyphs.Add(e.Glyph);
                        rep.Findings.Add(new StudioLookBindingFinding
                        {
                            IsError = true,
                            Code = "ORPHAN_DOLL_SECTION",
                            Message = $"Paper-doll glyph '{e.Glyph}' targets section '{sec}', not present on bound unit(s).",
                        });
                    }
                    else
                    {
                        if (coveredSet.Add(sec)) rep.CoveredSections.Add(sec);
                        string facet = (e.Facet ?? string.Empty).Trim();
                        if (!string.IsNullOrEmpty(facet) &&
                            unionFacets.TryGetValue(sec, out var validFacets) &&
                            validFacets.Count > 0 &&
                            !validFacets.Contains(facet))
                        {
                            rep.Findings.Add(new StudioLookBindingFinding
                            {
                                IsError = false,
                                Code = "ORPHAN_DOLL_FACET",
                                Message = $"Paper-doll glyph '{e.Glyph}' targets facet '{sec}.{facet}', not declared on bound unit(s).",
                            });
                        }
                    }
                }

                for (int i = 0; i < unionSections.Count; i++)
                {
                    string sid = unionSections[i];
                    if (!coveredSet.Contains(sid))
                    {
                        rep.MissingSections.Add(sid);
                        rep.Findings.Add(new StudioLookBindingFinding
                        {
                            IsError = false,
                            Code = "UNCOVERED_UNIT_SECTION",
                            Message = $"Bound unit section '{sid}' has no damage paper-doll legend glyph.",
                        });
                    }
                }
            }

            for (int i = 0; i < unionWeapons.Count; i++)
            {
                string slot = unionWeapons[i];
                if (!look.Weapons.TryGetValue(slot, out string badge) || string.IsNullOrWhiteSpace(badge))
                {
                    rep.MissingWeaponSlots.Add(slot);
                    rep.Findings.Add(new StudioLookBindingFinding
                    {
                        IsError = false,
                        Code = "MISSING_WEAPON_SHORT_LABEL",
                        Message = $"Weapon slot '{slot}' has no short badge label in look.weapons.",
                    });
                }
            }

            if (unionWeaponSet.Count > 0)
            {
                foreach (var kv in look.Weapons)
                {
                    string clean = (kv.Key ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(clean) && !unionWeaponSet.Contains(clean))
                    {
                        rep.OrphanWeaponSlots.Add(clean);
                        rep.Findings.Add(new StudioLookBindingFinding
                        {
                            IsError = true,
                            Code = "ORPHAN_WEAPON_SHORT_LABEL",
                            Message = $"Weapon badge '{clean}' in look.weapons is fitted to none of the bound unit(s).",
                        });
                    }
                }
            }

            int errs = 0;
            int warns = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].IsError) errs++;
                else warns++;
            }
            rep.ErrorCount = errs;
            rep.WarningCount = warns;
            rep.BindingScore = Math.Max(0, 100 - errs * 20 - warns * 8);
            return rep;
        }

        public static StudioDollModel BuildUnitFittedDoll(IReadOnlyList<string> sectionIds, string view = "top")
        {
            var unique = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (sectionIds != null)
            {
                for (int i = 0; i < sectionIds.Count; i++)
                {
                    string s = (sectionIds[i] ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(s) && seen.Add(s)) unique.Add(s);
                }
            }
            if (unique.Count == 0) return BuildStarterDoll(view);

            var used = new HashSet<char> { '.', ' ' };
            const string pool = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz123456789";
            var doll = new StudioDollModel
            {
                View = string.Equals(view, "upright", StringComparison.Ordinal) ? "upright" : "top",
                Width = 14,
                Height = 8,
            };

            for (int i = 0; i < unique.Count; i++)
            {
                string sec = unique[i];
                char chosen = '\0';
                char firstUp = char.ToUpperInvariant(sec[0]);
                char firstLo = char.ToLowerInvariant(sec[0]);
                if (char.IsLetterOrDigit(firstUp) && used.Add(firstUp)) chosen = firstUp;
                else if (char.IsLetterOrDigit(firstLo) && used.Add(firstLo)) chosen = firstLo;
                else
                {
                    for (int k = 0; k < sec.Length && chosen == '\0'; k++)
                    {
                        char c = char.ToUpperInvariant(sec[k]);
                        if (char.IsLetterOrDigit(c) && used.Add(c)) chosen = c;
                    }
                    for (int k = 0; k < pool.Length && chosen == '\0'; k++)
                    {
                        if (used.Add(pool[k])) chosen = pool[k];
                    }
                }
                if (chosen == '\0') continue;
                doll.Legend.Add(new StudioDollLegendEntry { Glyph = chosen, Section = sec, Facet = string.Empty });
            }
            if (doll.Legend.Count == 0) return BuildStarterDoll(view);

            char[,] grid = new char[8, 14];
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 14; x++)
                    grid[y, x] = '.';

            int n = doll.Legend.Count;
            if (n <= 6)
            {
                for (int i = 0; i < n; i++)
                {
                    int y0 = 1 + (i * 6) / n;
                    int y1 = Math.Max(y0 + 1, 1 + ((i + 1) * 6) / n);
                    char g = doll.Legend[i].Glyph;
                    for (int y = y0; y < Math.Min(7, y1); y++)
                        for (int x = 2; x <= 11; x++)
                            grid[y, x] = g;
                }
            }
            else
            {
                int idx = 0;
                for (int y = 1; y < 7; y++)
                {
                    for (int h = 0; h < 5; h++)
                    {
                        char g = doll.Legend[idx % n].Glyph;
                        grid[y, 2 + h] = g;
                        grid[y, 11 - h] = g;
                        idx++;
                    }
                }
            }

            for (int y = 0; y < 8; y++)
            {
                var rowChars = new char[14];
                for (int x = 0; x < 14; x++) rowChars[x] = grid[y, x];
                doll.Rows.Add(new string(rowChars));
            }
            return doll;
        }

        public static int SyncLookToBoundUnits(
            StudioUnitLookModel look,
            IReadOnlyList<StudioUnitCatalogEntry> catalogUnits)
        {
            if (look == null || catalogUnits == null || catalogUnits.Count == 0) return 0;
            var byId = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            for (int i = 0; i < catalogUnits.Count; i++)
                byId[catalogUnits[i].UnitId] = catalogUnits[i];

            int fixedCount = 0;
            var validUnits = new List<string>();
            var seenValidUnits = new HashSet<string>(StringComparer.Ordinal);
            int trimmedUnits = 0;
            for (int i = 0; i < look.Units.Count; i++)
            {
                string rawUnit = look.Units[i] ?? string.Empty;
                string uid = rawUnit.Trim();
                if (byId.ContainsKey(uid) && seenValidUnits.Add(uid))
                {
                    validUnits.Add(uid);
                    if (!string.Equals(uid, rawUnit, StringComparison.Ordinal)) trimmedUnits++;
                }
            }
            if (validUnits.Count > 0 && (validUnits.Count < look.Units.Count || trimmedUnits > 0))
            {
                fixedCount += (look.Units.Count - validUnits.Count) + trimmedUnits;
                look.Units.Clear();
                look.Units.AddRange(validUnits);
            }

            var matched = new List<StudioUnitCatalogEntry>();
            for (int i = 0; i < look.Units.Count; i++)
            {
                if (byId.TryGetValue((look.Units[i] ?? string.Empty).Trim(), out var u))
                    matched.Add(u);
            }
            if (matched.Count == 0) return fixedCount;

            var unionSections = new List<string>();
            var seenSec = new HashSet<string>(StringComparer.Ordinal);
            var unionWeapons = new List<string>();
            var seenWpn = new HashSet<string>(StringComparer.Ordinal);
            bool anyWalker = false;

            for (int i = 0; i < matched.Count; i++)
            {
                var u = matched[i];
                if (u.UnitClass == "walker") anyWalker = true;
                for (int s = 0; s < u.Sections.Count; s++)
                    if (seenSec.Add(u.Sections[s])) unionSections.Add(u.Sections[s]);
                for (int w = 0; w < u.WeaponSlots.Count; w++)
                    if (seenWpn.Add(u.WeaponSlots[w])) unionWeapons.Add(u.WeaponSlots[w]);
            }

            var cleanWeapons = new Dictionary<string, string>(StringComparer.Ordinal);
            var weaponKeys = new List<string>(look.Weapons.Keys);
            for (int i = 0; i < weaponKeys.Count; i++)
            {
                string rawKey = weaponKeys[i];
                string val = look.Weapons[rawKey];
                string cleanKey = (rawKey ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(cleanKey))
                {
                    fixedCount++;
                    continue;
                }
                if (unionWeapons.Count > 0 && !seenWpn.Contains(cleanKey))
                {
                    fixedCount++;
                    continue;
                }
                if (!string.Equals(cleanKey, rawKey, StringComparison.Ordinal))
                    fixedCount++;
                if (!cleanWeapons.TryGetValue(cleanKey, out string existingBadge) || string.IsNullOrWhiteSpace(existingBadge) || string.Equals(cleanKey, rawKey, StringComparison.Ordinal))
                    cleanWeapons[cleanKey] = val;
            }
            look.Weapons.Clear();
            foreach (var kv in cleanWeapons) look.Weapons[kv.Key] = kv.Value;

            for (int i = 0; i < unionWeapons.Count; i++)
            {
                string slot = unionWeapons[i];
                if (!look.Weapons.TryGetValue(slot, out string badge) || string.IsNullOrWhiteSpace(badge))
                {
                    look.Weapons[slot] = DefaultWeaponBadge(slot);
                    fixedCount++;
                }
            }

            var audit = AuditUnitBinding(look, catalogUnits);
            bool hasOrphanFacet = false;
            for (int i = 0; i < audit.Findings.Count; i++)
            {
                if (audit.Findings[i].Code == "ORPHAN_DOLL_FACET") { hasOrphanFacet = true; break; }
            }
            bool needsDollSync = unionSections.Count > 0 &&
                                 (look.Doll == null || audit.OrphanLegendGlyphs.Count > 0 || audit.MissingSections.Count > 0 || hasOrphanFacet);
            if (needsDollSync)
            {
                string view = look.Doll != null ? look.Doll.View : (anyWalker ? "upright" : "top");
                look.Doll = BuildUnitFittedDoll(unionSections, view);
                fixedCount += Math.Max(1, audit.OrphanLegendGlyphs.Count + audit.MissingSections.Count);
            }

            return fixedCount;
        }

        public static readonly IReadOnlyList<(string Id, string Label, string View)> DollArchetypeStamps = new[]
        {
            ("line_tank", "Line Tank (Top 14x8)", "top"),
            ("heavy_walker", "Biped Walker (Upright 12x11)", "upright"),
            ("freighter_hull", "Freighter Ship (Top 12x10)", "top"),
            ("gunship_corvette", "Armed Corvette (Top 14x10)", "top"),
            ("fixed_turret", "Turret Emplacement (Top 10x10)", "top"),
        };

        public static StudioDollModel BuildArchetypeDoll(string stampId)
        {
            if (string.Equals(stampId, "heavy_walker", StringComparison.Ordinal))
                return BuildStarterDoll("upright");
            if (string.Equals(stampId, "freighter_hull", StringComparison.Ordinal))
            {
                var d = new StudioDollModel { View = "top", Width = 12, Height = 10 };
                d.Rows.AddRange(new[]
                {
                    "....FFFF....",
                    "...FBBBBF...",
                    "..FLCCCCRF..",
                    ".ALCCCCCCRA.",
                    ".ALCCCCCCRA.",
                    ".ALCCCCCCRA.",
                    ".ALCCCCCCRA.",
                    "..LDDDDDDR..",
                    "..LDDDDDDR..",
                    "...EEEEEE...",
                });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'F', Section = "hull", Facet = "front" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'B', Section = "bridge" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'L', Section = "hull", Facet = "left" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'R', Section = "hull", Facet = "right" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'C', Section = "cargo" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'A', Section = "radiator" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'D', Section = "drive" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'E', Section = "hull", Facet = "rear" });
                return d;
            }
            if (string.Equals(stampId, "gunship_corvette", StringComparison.Ordinal))
            {
                var d = new StudioDollModel { View = "top", Width = 14, Height = 10 };
                d.Rows.AddRange(new[]
                {
                    "......FF......",
                    ".....FFFF.....",
                    "....WFFFFW....",
                    "...WLBBBBRW...",
                    "..WWLHHHHRWW..",
                    "..LHHHHHHHHR..",
                    "..LHHDDDDHHR..",
                    "...LDDDDDDR...",
                    "....LEEEER....",
                    ".....EEEE.....",
                });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'F', Section = "hull", Facet = "front" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'W', Section = "weapons" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'B', Section = "bridge" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'L', Section = "hull", Facet = "left" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'R', Section = "hull", Facet = "right" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'H', Section = "hull" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'D', Section = "drive" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'E', Section = "hull", Facet = "rear" });
                return d;
            }
            if (string.Equals(stampId, "fixed_turret", StringComparison.Ordinal))
            {
                var d = new StudioDollModel { View = "top", Width = 10, Height = 10 };
                d.Rows.AddRange(new[]
                {
                    "...FFFF...",
                    "..FTTTTF..",
                    ".LTTTTTTR.",
                    ".LTTGGTTR.",
                    ".LTGPPGTR.",
                    ".LTGPPGTR.",
                    ".LTTGGTTR.",
                    ".LTTTTTTR.",
                    "..BTTTTB..",
                    "...BBBB...",
                });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'F', Section = "hull", Facet = "front" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'B', Section = "hull", Facet = "rear" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'L', Section = "hull", Facet = "left" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'R', Section = "hull", Facet = "right" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'T', Section = "turret" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'G', Section = "gun" });
                d.Legend.Add(new StudioDollLegendEntry { Glyph = 'P', Section = "power" });
                return d;
            }
            var tank = new StudioDollModel { View = "top", Width = 14, Height = 8 };
            tank.Rows.AddRange(new[]
            {
                "ll.FFFFFFFF.rr",
                "ll.LHHHHHHR.rr",
                "ll.LHTTTTHR.rr",
                "ll.LHTTTTHR.rr",
                "ll.LHTTTTHR.rr",
                "ll.LHEEEEHR.rr",
                "ll.LHEEEEHR.rr",
                "ll.BBBBBBBB.rr",
            });
            tank.Legend.Add(new StudioDollLegendEntry { Glyph = 'F', Section = "hull", Facet = "front" });
            tank.Legend.Add(new StudioDollLegendEntry { Glyph = 'B', Section = "hull", Facet = "rear" });
            tank.Legend.Add(new StudioDollLegendEntry { Glyph = 'L', Section = "hull", Facet = "left" });
            tank.Legend.Add(new StudioDollLegendEntry { Glyph = 'R', Section = "hull", Facet = "right" });
            tank.Legend.Add(new StudioDollLegendEntry { Glyph = 'H', Section = "hull" });
            tank.Legend.Add(new StudioDollLegendEntry { Glyph = 'T', Section = "turret" });
            tank.Legend.Add(new StudioDollLegendEntry { Glyph = 'E', Section = "engine" });
            tank.Legend.Add(new StudioDollLegendEntry { Glyph = 'l', Section = "left_track" });
            tank.Legend.Add(new StudioDollLegendEntry { Glyph = 'r', Section = "right_track" });
            return tank;
        }

        private static string MirrorSideToken(string section)
        {
            if (string.IsNullOrEmpty(section)) return string.Empty;
            if (section.StartsWith("left_", StringComparison.Ordinal)) return "right_" + section.Substring(5);
            if (section.StartsWith("right_", StringComparison.Ordinal)) return "left_" + section.Substring(6);
            if (section.StartsWith("port_", StringComparison.Ordinal)) return "starboard_" + section.Substring(5);
            if (section.StartsWith("starboard_", StringComparison.Ordinal)) return "port_" + section.Substring(10);
            return section;
        }

        private static string MirrorFacetToken(string facet)
        {
            string f = (facet ?? string.Empty).Trim();
            if (string.Equals(f, "left", StringComparison.Ordinal)) return "right";
            if (string.Equals(f, "right", StringComparison.Ordinal)) return "left";
            if (string.Equals(f, "port", StringComparison.Ordinal)) return "starboard";
            if (string.Equals(f, "starboard", StringComparison.Ordinal)) return "port";
            return f;
        }

        private static char ExpectedMirrorGlyph(StudioDollModel doll, char glyph)
        {
            if (glyph == '.' || glyph == ' ') return '.';
            StudioDollLegendEntry entry = null;
            for (int i = 0; i < doll.Legend.Count; i++)
            {
                if (doll.Legend[i].Glyph == glyph) { entry = doll.Legend[i]; break; }
            }
            if (entry == null) return glyph;
            string mSec = MirrorSideToken(entry.Section);
            string mFac = MirrorFacetToken(entry.Facet);
            string curFac = (entry.Facet ?? string.Empty).Trim();
            if (!string.Equals(mSec, entry.Section, StringComparison.Ordinal) ||
                !string.Equals(mFac, curFac, StringComparison.Ordinal))
            {
                for (int i = 0; i < doll.Legend.Count; i++)
                {
                    var e = doll.Legend[i];
                    if (string.Equals(e.Section, mSec, StringComparison.Ordinal) &&
                        string.Equals((e.Facet ?? string.Empty).Trim(), mFac, StringComparison.Ordinal))
                    {
                        return e.Glyph;
                    }
                }
            }
            return glyph;
        }

        public static StudioDollCoverageReport AnalyzeDollCoverage(StudioDollModel doll)
        {
            var rep = new StudioDollCoverageReport();
            if (doll == null || doll.Width <= 0 || doll.Rows.Count == 0)
            {
                rep.SemanticSymmetryPct = 100;
                return rep;
            }
            int w = doll.Width;
            int h = doll.Rows.Count;
            rep.TotalGridCells = w * h;
            var counts = new Dictionary<char, int>();
            int filled = 0;
            int symFilled = 0;

            for (int y = 0; y < h; y++)
            {
                string row = doll.Rows[y] ?? string.Empty;
                for (int x = 0; x < w; x++)
                {
                    char ch = x < row.Length ? row[x] : '.';
                    if (ch == '.' || ch == ' ') continue;
                    filled++;
                    counts[ch] = counts.TryGetValue(ch, out int prev) ? prev + 1 : 1;
                    int mx = w - 1 - x;
                    char mCh = mx < row.Length ? row[mx] : '.';
                    if (mCh == ExpectedMirrorGlyph(doll, ch)) symFilled++;
                }
            }

            rep.TotalFilledCells = filled;
            rep.FillPct = rep.TotalGridCells > 0 ? (int)Math.Round(filled * 100.0 / rep.TotalGridCells, MidpointRounding.AwayFromZero) : 0;
            rep.SemanticSymmetryPct = filled > 0 ? (int)Math.Round(symFilled * 100.0 / filled, MidpointRounding.AwayFromZero) : 100;
            rep.AsymmetricCells = filled - symFilled;

            var legMap = new Dictionary<char, StudioDollLegendEntry>();
            for (int i = 0; i < doll.Legend.Count; i++) legMap[doll.Legend[i].Glyph] = doll.Legend[i];

            foreach (var kv in counts)
            {
                legMap.TryGetValue(kv.Key, out var leg);
                rep.Sections.Add(new StudioDollSectionCoverageRow
                {
                    Glyph = kv.Key,
                    Section = leg != null ? leg.Section : "(unmapped)",
                    Facet = leg != null ? leg.Facet : string.Empty,
                    Cells = kv.Value,
                    SharePct = filled > 0 ? (int)Math.Round(kv.Value * 100.0 / filled, MidpointRounding.AwayFromZero) : 0,
                });
            }
            rep.Sections.Sort((a, b) =>
            {
                int cmp = b.Cells.CompareTo(a.Cells);
                return cmp != 0 ? cmp : a.Glyph.CompareTo(b.Glyph);
            });
            return rep;
        }

        public static bool MirrorLeftToRight(StudioDollModel doll)
        {
            if (doll == null || doll.Width <= 1 || doll.Rows.Count == 0) return false;
            int w = doll.Width;
            int half = w / 2;
            bool changed = false;
            for (int y = 0; y < doll.Rows.Count; y++)
            {
                string r = doll.Rows[y] ?? string.Empty;
                var chars = new char[w];
                for (int x = 0; x < w; x++) chars[x] = x < r.Length ? r[x] : '.';
                for (int x = 0; x < half; x++)
                {
                    char mirrored = ExpectedMirrorGlyph(doll, chars[x]);
                    if (chars[w - 1 - x] != mirrored)
                    {
                        chars[w - 1 - x] = mirrored;
                        changed = true;
                    }
                }
                doll.Rows[y] = new string(chars);
            }
            return changed;
        }

        private static string LookSlugFromUnitId(string unitId)
        {
            string s = unitId ?? string.Empty;
            if (s.StartsWith("tacsim.unit.", StringComparison.Ordinal))
                s = s.Substring("tacsim.unit.".Length);
            s = s.Trim().ToLowerInvariant();
            var sb = new StringBuilder();
            bool prevUnderscore = false;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                bool ok = (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_';
                if (ok)
                {
                    if (ch == '_')
                    {
                        if (sb.Length > 0 && !prevUnderscore) { sb.Append('_'); prevUnderscore = true; }
                    }
                    else
                    {
                        sb.Append(ch);
                        prevUnderscore = false;
                    }
                }
                else if (sb.Length > 0 && !prevUnderscore)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string res = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(res) ? "unit_look" : res;
        }

        private static string LookShortCodeFromSlug(string slug)
        {
            var sb = new StringBuilder();
            string s = slug ?? string.Empty;
            for (int i = 0; i < s.Length && sb.Length < 3; i++)
            {
                char ch = s[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                    sb.Append(char.ToUpperInvariant(ch));
            }
            return sb.Length > 0 ? sb.ToString() : "UNT";
        }

        public static StudioCatalogLookCoverageReport AuditCatalogLookCoverage(ContentStudioCatalog catalog)
        {
            var units = catalog != null ? new List<StudioUnitCatalogEntry>(catalog.Units) : new List<StudioUnitCatalogEntry>();
            units.Sort((a, b) => string.CompareOrdinal(a.UnitId, b.UnitId));
            var looks = catalog != null ? new List<StudioLookCatalogEntry>(catalog.Looks) : new List<StudioLookCatalogEntry>();
            looks.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var models = catalog != null ? catalog.Models : new List<StudioModelCatalogEntry>();

            var unitById = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            for (int i = 0; i < units.Count; i++) unitById[units[i].UnitId] = units[i];

            var knownModels = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < models.Count; i++) knownModels.Add(models[i].Id);

            var looksByUnit = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var looksByShort = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var rep = new StudioCatalogLookCoverageReport { TotalLookCount = looks.Count };

            for (int i = 0; i < looks.Count; i++)
            {
                var lk = looks[i];
                string modelId = (lk.Model ?? string.Empty).Trim();
                if (lk.HasSprites) rep.SpritesLookCount++;
                if (!string.IsNullOrEmpty(modelId)) rep.ModelLookCount++;
                if (lk.HasDoll) rep.DollReadyLookCount++;

                if (!lk.HasSprites && string.IsNullOrEmpty(modelId))
                {
                    rep.Findings.Add(new StudioCatalogLookCoverageFinding
                    {
                        Severity = "error",
                        Code = "LOOK_MISSING_VISUAL_ASSET",
                        TargetId = lk.Id,
                        Message = $"Look '{lk.Id}' has neither hand-drawn sprites nor a baked 3D model.",
                    });
                }
                if (!string.IsNullOrEmpty(modelId) && knownModels.Count > 0 && !knownModels.Contains(modelId))
                {
                    rep.Findings.Add(new StudioCatalogLookCoverageFinding
                    {
                        Severity = "error",
                        Code = "LOOK_UNKNOWN_MODEL",
                        TargetId = lk.Id,
                        Message = $"Look '{lk.Id}' references unknown baked model '{modelId}'.",
                    });
                }
                if (!lk.HasDoll)
                {
                    rep.Findings.Add(new StudioCatalogLookCoverageFinding
                    {
                        Severity = "warn",
                        Code = "LOOK_MISSING_DOLL",
                        TargetId = lk.Id,
                        Message = $"Look '{lk.Id}' is missing a damage paper-doll grid.",
                    });
                }

                string shortKey = (lk.Short ?? string.Empty).Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(shortKey))
                {
                    if (!looksByShort.TryGetValue(shortKey, out var sl))
                    {
                        sl = new List<string>();
                        looksByShort[shortKey] = sl;
                    }
                    sl.Add(lk.Id);
                }

                int boundWalkerCount = 0;
                int boundNonWalkerGroundCount = 0;
                var seenOnThisLook = new HashSet<string>(StringComparer.Ordinal);
                for (int j = 0; j < lk.Units.Count; j++)
                {
                    string uid = (lk.Units[j] ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(uid) || uid == "*" || !seenOnThisLook.Add(uid)) continue;

                    if (!looksByUnit.TryGetValue(uid, out var bl))
                    {
                        bl = new List<string>();
                        looksByUnit[uid] = bl;
                    }
                    bl.Add(lk.Id);

                    if (!unitById.TryGetValue(uid, out var u))
                    {
                        if (units.Count > 0)
                        {
                            rep.Findings.Add(new StudioCatalogLookCoverageFinding
                            {
                                Severity = "error",
                                Code = "ORPHAN_LOOK_BINDING",
                                TargetId = lk.Id + ":" + uid,
                                Message = $"Look '{lk.Id}' binds unknown unit '{uid}'.",
                            });
                        }
                    }
                    else if (!u.IsShip)
                    {
                        if (string.Equals((u.UnitClass ?? string.Empty).ToLowerInvariant(), "walker", StringComparison.Ordinal))
                            boundWalkerCount++;
                        else
                            boundNonWalkerGroundCount++;
                    }
                }

                string dollView = (lk.DollView ?? string.Empty).Trim().ToLowerInvariant();
                if (lk.HasDoll && !string.IsNullOrEmpty(dollView))
                {
                    if (boundWalkerCount > 0 && dollView == "top")
                    {
                        rep.Findings.Add(new StudioCatalogLookCoverageFinding
                        {
                            Severity = "warn",
                            Code = "LOOK_VIEW_MISMATCH",
                            TargetId = lk.Id,
                            Message = $"Look '{lk.Id}' binds walker unit(s) with 'top' doll view (expected 'upright').",
                        });
                    }
                    else if (boundWalkerCount == 0 && boundNonWalkerGroundCount > 0 && dollView == "upright")
                    {
                        rep.Findings.Add(new StudioCatalogLookCoverageFinding
                        {
                            Severity = "warn",
                            Code = "LOOK_VIEW_MISMATCH",
                            TargetId = lk.Id,
                            Message = $"Look '{lk.Id}' binds non-walker ground unit(s) with 'upright' doll view (expected 'top').",
                        });
                    }
                }
            }

            var conflictUnits = new List<KeyValuePair<string, List<string>>>();
            foreach (var kv in looksByUnit)
                if (kv.Value.Count > 1) conflictUnits.Add(kv);
            conflictUnits.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            for (int i = 0; i < conflictUnits.Count; i++)
            {
                rep.ConflictUnitCount++;
                rep.Findings.Add(new StudioCatalogLookCoverageFinding
                {
                    Severity = "error",
                    Code = "DUPLICATE_LOOK_BINDING",
                    TargetId = conflictUnits[i].Key,
                    Message = $"Unit '{conflictUnits[i].Key}' is claimed by {conflictUnits[i].Value.Count} looks ({string.Join(", ", conflictUnits[i].Value)}).",
                });
            }

            var dupShorts = new List<KeyValuePair<string, List<string>>>();
            foreach (var kv in looksByShort)
                if (kv.Value.Count > 1) dupShorts.Add(kv);
            dupShorts.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            for (int i = 0; i < dupShorts.Count; i++)
            {
                rep.Findings.Add(new StudioCatalogLookCoverageFinding
                {
                    Severity = "warn",
                    Code = "LOOK_DUPLICATE_SHORT_CODE",
                    TargetId = dupShorts[i].Key,
                    Message = $"Short map badge '{dupShorts[i].Key}' is shared by {dupShorts[i].Value.Count} looks ({string.Join(", ", dupShorts[i].Value)}).",
                });
            }

            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u.IsShip) continue;
                rep.GroundUnitCount++;
                if (looksByUnit.TryGetValue(u.UnitId, out var bound) && bound.Count > 0)
                {
                    rep.CoveredGroundUnitCount++;
                }
                else
                {
                    string slug = LookSlugFromUnitId(u.UnitId);
                    string cls = (u.UnitClass ?? string.Empty).ToLowerInvariant();
                    string spriteKind = cls == "walker" ? "walker" : (cls == "drone" ? "drone" : "vehicle");
                    rep.ScaffoldTargets.Add(new StudioLookScaffoldTarget
                    {
                        UnitId = u.UnitId,
                        Slug = slug,
                        Label = string.IsNullOrWhiteSpace(u.Label) ? slug : u.Label.Trim(),
                        ShortCode = LookShortCodeFromSlug(slug),
                        SpriteKind = spriteKind,
                        RecommendedDollView = spriteKind == "walker" ? "upright" : "top",
                    });
                    rep.Findings.Add(new StudioCatalogLookCoverageFinding
                    {
                        Severity = "warn",
                        Code = "UNCOVERED_GROUND_UNIT",
                        TargetId = u.UnitId,
                        Message = $"Ground unit '{u.UnitId}' has no bound Look file.",
                    });
                }
            }

            rep.Findings.Sort((a, b) =>
            {
                int cmp = (a.Severity == "error" ? 0 : 1).CompareTo(b.Severity == "error" ? 0 : 1);
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(a.Code, b.Code);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.TargetId, b.TargetId);
            });

            rep.UncoveredGroundUnitCount = rep.GroundUnitCount - rep.CoveredGroundUnitCount;
            rep.CoveragePct = rep.GroundUnitCount == 0
                ? 100
                : (int)Math.Round(rep.CoveredGroundUnitCount * 100.0 / rep.GroundUnitCount, MidpointRounding.AwayFromZero);
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") rep.ErrorCount++;
                else rep.WarnCount++;
            }
            rep.ReadinessScore = Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 16 - rep.WarnCount * 6));
            rep.ReadyForRelease = rep.ErrorCount == 0 && rep.UncoveredGroundUnitCount == 0 && rep.ReadinessScore >= 85;
            rep.Summary = $"Look Coverage: advice score {rep.ReadinessScore}% · {rep.CoveredGroundUnitCount}/{rep.GroundUnitCount} ground ({rep.CoveragePct}%) · {looks.Count} look(s) ({rep.SpritesLookCount} sprites, {rep.ModelLookCount} models) · {rep.ErrorCount}e/{rep.WarnCount}w";

            var sb = new StringBuilder();
            sb.Append($"### Catalog Look & Sprite Coverage Matrix (advice score {rep.ReadinessScore}%)\n");
            sb.Append($"- **Ground Unit Coverage**: {rep.CoveredGroundUnitCount}/{rep.GroundUnitCount} ({rep.CoveragePct}%) · **Conflicts**: {rep.ConflictUnitCount}\n");
            sb.Append($"- **Looks**: {looks.Count} total ({rep.DollReadyLookCount} dolls · {rep.SpritesLookCount} sprites · {rep.ModelLookCount} baked models)");
            if (rep.ScaffoldTargets.Count > 0)
            {
                sb.Append("\n\n| Uncovered Unit | Suggested Slug | Short | Archetype | Doll View |\n");
                sb.Append("| :--- | :--- | :---: | :---: | :---: |");
                for (int i = 0; i < rep.ScaffoldTargets.Count; i++)
                {
                    var s = rep.ScaffoldTargets[i];
                    sb.Append($"\n| `{s.UnitId}` | `{s.Slug}` | `{s.ShortCode}` | {s.SpriteKind} | {s.RecommendedDollView} |");
                }
            }
            rep.MarkdownMatrix = sb.ToString();
            return rep;
        }
    }

    public sealed class StudioCatalogLookCoverageFinding
    {
        public string Severity = "warn";
        public string Code = string.Empty;
        public string TargetId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioLookScaffoldTarget
    {
        public string UnitId = string.Empty;
        public string Slug = string.Empty;
        public string Label = string.Empty;
        public string ShortCode = string.Empty;
        public string SpriteKind = "vehicle";
        public string RecommendedDollView = "top";
    }

    public sealed class StudioCatalogLookCoverageReport
    {
        public int GroundUnitCount;
        public int CoveredGroundUnitCount;
        public int UncoveredGroundUnitCount;
        public int CoveragePct = 100;
        public int TotalLookCount;
        public int SpritesLookCount;
        public int ModelLookCount;
        public int DollReadyLookCount;
        public int ConflictUnitCount;
        public int ErrorCount;
        public int WarnCount;
        public int ReadinessScore = 100;
        public bool ReadyForRelease = true;
        public readonly List<StudioLookScaffoldTarget> ScaffoldTargets = new List<StudioLookScaffoldTarget>();
        public readonly List<StudioCatalogLookCoverageFinding> Findings = new List<StudioCatalogLookCoverageFinding>();
        public string Summary = string.Empty;
        public string MarkdownMatrix = string.Empty;
    }

    public sealed class StudioDollSectionCoverageRow
    {
        public char Glyph;
        public string Section = string.Empty;
        public string Facet = string.Empty;
        public int Cells;
        public int SharePct;
    }

    public sealed class StudioDollCoverageReport
    {
        public int TotalFilledCells;
        public int TotalGridCells;
        public int FillPct;
        public int SemanticSymmetryPct = 100;
        public int AsymmetricCells;
        public readonly List<StudioDollSectionCoverageRow> Sections = new List<StudioDollSectionCoverageRow>();
    }
}
