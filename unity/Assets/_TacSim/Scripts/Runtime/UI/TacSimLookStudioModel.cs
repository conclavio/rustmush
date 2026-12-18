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
        public bool IsShip;
        public string CoveredByLookId = string.Empty;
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
                    model.Weapons[kv.Key] = kv.Value.AsString(string.Empty);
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
                        string r = rowsArr[i].AsString(string.Empty);
                        doll.Rows.Add(r);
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

        public static JsonNode ApplyToDoc(JsonNode originalDoc, StudioUnitLookModel look)
        {
            var outObj = JsonNode.NewObject();
            var unitsArr = JsonNode.NewArray();
            for (int i = 0; i < look.Units.Count; i++)
                unitsArr.Add(JsonNode.FromString(look.Units[i]));
            outObj["units"] = unitsArr;
            outObj["label"] = JsonNode.FromString(look.Label ?? string.Empty);
            outObj["short"] = JsonNode.FromString(look.Short ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(look.Model))
                outObj["model"] = JsonNode.FromString(look.Model.Trim());

            var szArr = JsonNode.NewArray();
            szArr.Add(JsonNode.FromLong(Math.Max(1, Math.Min(MaxSizeCm, look.SizeWidthCm))));
            szArr.Add(JsonNode.FromLong(Math.Max(1, Math.Min(MaxSizeCm, look.SizeHeightCm))));
            outObj["size_cm"] = szArr;

            if (look.Weapons.Count > 0)
            {
                var wObj = JsonNode.NewObject();
                foreach (var kv in look.Weapons)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                        wObj[kv.Key.Trim()] = JsonNode.FromString(kv.Value.Trim());
                }
                outObj["weapons"] = wObj;
            }

            if (look.Doll != null)
            {
                var dObj = JsonNode.NewObject();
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
                    var entryObj = JsonNode.NewObject();
                    entryObj["section"] = JsonNode.FromString(e.Section ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(e.Facet))
                        entryObj["facet"] = JsonNode.FromString(e.Facet.Trim());
                    legObj[e.Glyph.ToString()] = entryObj;
                }
                dObj["legend"] = legObj;
                outObj["doll"] = dObj;
            }

            if (originalDoc != null && originalDoc.IsObject && originalDoc["sprites"].IsObject)
                outObj["sprites"] = originalDoc["sprites"].Clone();

            return outObj;
        }

        public static void PaintCell(StudioDollModel doll, int x, int y, char glyph, bool mirrorHorizontal)
        {
            if (doll == null || y < 0 || y >= doll.Rows.Count || x < 0 || x >= doll.Width) return;
            char[] chars = doll.Rows[y].ToCharArray();
            if (x >= chars.Length) return;
            chars[x] = glyph;
            if (mirrorHorizontal)
            {
                int mx = doll.Width - 1 - x;
                if (mx >= 0 && mx < chars.Length)
                    chars[mx] = glyph;
            }
            doll.Rows[y] = new string(chars);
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
                issues.Add(new StudioLookValidationIssue { IsError = true, Message = "Look must target at least one unit id." });
            if (string.IsNullOrWhiteSpace(look.Label))
                issues.Add(new StudioLookValidationIssue { IsError = true, Message = "Label cannot be empty." });
            if (string.IsNullOrWhiteSpace(look.Short))
                issues.Add(new StudioLookValidationIssue { IsError = true, Message = "Short badge code cannot be empty." });
            if (look.SizeWidthCm <= 0 || look.SizeHeightCm <= 0 || look.SizeWidthCm > MaxSizeCm || look.SizeHeightCm > MaxSizeCm)
                issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"size_cm [{look.SizeWidthCm}, {look.SizeHeightCm}] out of bounds." });

            if (!string.IsNullOrWhiteSpace(look.Model) && models != null && models.Count > 0)
            {
                bool found = false;
                for (int i = 0; i < models.Count; i++)
                {
                    if (string.Equals(models[i].Id, look.Model.Trim(), StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                    issues.Add(new StudioLookValidationIssue { IsError = true, Message = $"Baked model '{look.Model}' is not in the shipped model catalog." });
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
                    legSet.Add(e.Glyph);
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
                    IsShip = u.IsShip,
                    CoveredByLookId = map.TryGetValue(u.UnitId, out string lkId) ? lkId : string.Empty,
                });
            }
            return rows;
        }
    }
}
