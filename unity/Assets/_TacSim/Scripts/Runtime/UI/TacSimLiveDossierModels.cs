using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    public sealed class LiveSheetFieldEntry
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Kind = "text";
        public bool StaffOnly;
        /// <summary>The figure of a rating or of a number, or null for what nobody told.</summary>
        internal int? Value;
        /// <summary>How many dots a rating has, and 0 for everything else.</summary>
        internal int Most;
        /// <summary>It in words, null where nothing was written, and `unknown` for what this client cannot read.</summary>
        internal string Says;

        internal LiveSheetFieldEntry Told(JsonNode type, JsonNode value)
        {
            bool isNumber = Kind == "dots" || Kind == "number", isNothing = value == null || value.IsNull || value.Kind == JsonKind.String && string.IsNullOrWhiteSpace(value.AsString()) || value.IsArray && value.Count == 0;
            Value = isNumber && value != null && value.IsNumber ? value.AsInt() : (int?)null;
            Most = Kind == "dots" && type != null ? Mathf.Clamp(type.Int("max"), 0, 12) : 0;
            Says = isNumber ? Value?.ToString(CultureInfo.InvariantCulture) ?? TacSimFeedWords.Unknown : isNothing || Kind == "map" ? null : LiveSheetDocument.WordsOf(type, value) ?? TacSimFeedWords.Unknown;
            return this;
        }
    }

    public sealed class LiveSheetSectionModel
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Layout = "list";
        public readonly List<LiveSheetFieldEntry> Fields = new List<LiveSheetFieldEntry>();
    }

    /// <summary>
    /// Ruleset-agnostic schema-driven character sheet model matching `web/src/lib/sheet.ts`
    /// (`Query::Sheet` -> `<ruleset>.sheet` panel keyframe). Zero hardcoded ruleset or field names.
    /// </summary>
    public sealed class LiveSheetDocument
    {
        public string Target = string.Empty;
        public string Ruleset = string.Empty;
        public int Version;
        public string ApprovalState = "unknown";
        public bool Approved;
        public readonly List<LiveSheetSectionModel> Sections = new List<LiveSheetSectionModel>();

        public static bool TryDecode(JsonNode raw, out LiveSheetDocument doc)
        {
            doc = null;
            if (raw == null || !raw.IsObject) return false;
            var schema = raw["schema"];
            if (schema == null || !schema.IsObject) return false;
            if (schema["ruleset"].Kind != JsonKind.String) return false;
            if (schema["version"].Kind != JsonKind.Int && schema["version"].Kind != JsonKind.Float) return false;

            var parsed = new LiveSheetDocument
            {
                Target = raw["target"].Kind == JsonKind.String ? raw.Str("target", string.Empty) : string.Empty,
                Ruleset = schema.Str("ruleset", string.Empty),
                Version = schema.Int("version", 1)
            };

            var appr = raw["approved"];
            if (appr != null && appr.IsObject)
            {
                parsed.ApprovalState = appr["state"].Kind == JsonKind.String ? appr.Str("state", "unknown") : "unknown";
                parsed.Approved = appr.Bool("approved", false);
            }

            var dataObj = raw["data"];
            var sectionsArr = schema["sections"].AsArray();
            if (sectionsArr != null)
            {
                int secCap = Math.Min(sectionsArr.Count, 32);
                for (int s = 0; s < secCap; s++)
                {
                    var secRaw = sectionsArr[s];
                    if (secRaw == null || !secRaw.IsObject) continue;
                    string sid = secRaw.Str("id", string.Empty);
                    string slabel = secRaw.Str("label", sid);
                    if (string.IsNullOrEmpty(sid)) continue;

                    string layout = "list";
                    var layoutNode = secRaw["layout"];
                    if (layoutNode.Kind == JsonKind.String)
                        layout = layoutNode.AsString();
                    else if (layoutNode.IsObject && layoutNode["grid"].IsObject)
                        layout = "grid";

                    var secModel = new LiveSheetSectionModel
                    {
                        Id = sid,
                        Label = slabel,
                        Layout = layout
                    };

                    var fieldsArr = secRaw["fields"].AsArray();
                    if (fieldsArr != null)
                    {
                        int fCap = Math.Min(fieldsArr.Count, 64);
                        for (int f = 0; f < fCap; f++)
                        {
                            var fRaw = fieldsArr[f];
                            if (fRaw == null || !fRaw.IsObject) continue;
                            string fid = fRaw.Str("id", string.Empty);
                            string flabel = fRaw.Str("label", fid);
                            var ty = fRaw["ty"];
                            if (string.IsNullOrEmpty(fid) || ty == null || !ty.IsObject) continue;
                            string kind = ty.Str("kind", string.Empty);
                            if (string.IsNullOrEmpty(kind)) continue;

                            bool staffOnly = fRaw.Bool("staff_only", false);
                            bool presentInData = dataObj != null && dataObj.IsObject && dataObj.ContainsKey(fid);
                            if (staffOnly && !presentInData)
                                continue;

                            JsonNode valNode = presentInData ? dataObj[fid] : fRaw["default"];
                            if (kind == "map")
                            {
                                AppendMapFieldEntries(secModel.Fields, fid, flabel, ty["value"], valNode, staffOnly);
                            }
                            else
                            {
                                secModel.Fields.Add(new LiveSheetFieldEntry
                                {
                                    Id = fid,
                                    Label = flabel,
                                    Kind = kind,
                                    StaffOnly = staffOnly
                                }.Told(ty, valNode));
                            }
                        }
                    }

                    if (secModel.Fields.Count > 0)
                        parsed.Sections.Add(secModel);
                }
            }

            doc = parsed;
            return true;
        }

        private static void AppendMapFieldEntries(
            List<LiveSheetFieldEntry> dest,
            string fid,
            string flabel,
            JsonNode valueType,
            JsonNode mapNode,
            bool staffOnly)
        {
            var dict = mapNode != null && mapNode.IsObject ? mapNode.AsObject() : null;
            if (dict == null || dict.Count == 0)
            {
                dest.Add(new LiveSheetFieldEntry
                {
                    Id = fid,
                    Label = flabel,
                    Kind = "map",
                    StaffOnly = staffOnly
                }.Told(null, mapNode));
                return;
            }

            var keys = new List<string>(dict.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            int kCap = Math.Min(keys.Count, 32);
            for (int i = 0; i < kCap; i++)
            {
                string k = keys[i];
                dest.Add(new LiveSheetFieldEntry
                {
                    Id = $"{fid}.{k}",
                    Label = k,
                    Kind = valueType != null && valueType.IsObject ? valueType.Str("kind", "text") : "text",
                    StaffOnly = staffOnly
                }.Told(valueType, dict[k]));
            }
        }

        /// <summary>It in words, or null for what this client cannot read. A rating and a number have their figure instead.</summary>
        internal static string WordsOf(JsonNode ty, JsonNode val)
        {
            switch (ty.Str("kind", string.Empty))
            {
                case "text":
                    return val.Kind == JsonKind.String ? val.AsString().Trim() : null;
                case "enum":
                    return val.Kind == JsonKind.String ? TacSimFeedWords.Capital(val.AsString().Trim()) : null;
                case "list":
                {
                    var items = (val.AsArray() ?? new List<JsonNode>()).Take(12).Select(Scalar).Where(item => !string.IsNullOrEmpty(item)).ToList();
                    return items.Count > 0 ? string.Join(", ", items) : null;
                }
                case "track":
                    return FormatTrack(val, ty["levels"].AsArray());
                default:
                    return Scalar(val);
            }
        }

        private static string FormatTrackBoxes(List<string> boxes, string levelLabel, int levelPenalty)
        {
            if (boxes.Count == 0) return null;
            var sb = new StringBuilder(48);
            foreach (string box in boxes) sb.Append('[').Append(TrackBoxGlyph(box)).Append(']');
            if (!string.IsNullOrEmpty(levelLabel))
            {
                sb.Append(' ').Append(levelLabel);
                if (levelPenalty < 0) sb.Append(" (").Append(levelPenalty).Append(')');
            }
            return sb.ToString();
        }

        private static string TrackBoxGlyph(string mark)
        {
            if (string.IsNullOrEmpty(mark)) return " ";
            switch (mark)
            {
                case "bashing": return "/";
                case "lethal": return "X";
                case "aggravated": return "*";
                default: return char.ToUpperInvariant(mark[0]).ToString(CultureInfo.InvariantCulture);
            }
        }

        private static string FormatTrack(JsonNode val, List<JsonNode> levels)
        {
            var boxes = new List<string>();
            var arr = val != null ? val.AsArray() : null;
            int filledCount = 0;
            if (arr != null)
            {
                for (int i = 0; i < arr.Count && i < 16; i++)
                {
                    string mk = arr[i].Kind == JsonKind.String ? arr[i].AsString() : null;
                    boxes.Add(mk);
                    if (!string.IsNullOrEmpty(mk)) filledCount++;
                }
            }

            string levelLabel = null;
            int penalty = 0;
            if (filledCount > 0 && levels != null && levels.Count > 0)
            {
                int idx = Mathf.Clamp(filledCount - 1, 0, levels.Count - 1);
                var lv = levels[idx];
                if (lv != null && lv.IsObject)
                {
                    levelLabel = lv.Str("label", lv.Str("id", string.Empty));
                    penalty = lv.Int("penalty", 0);
                }
            }
            return FormatTrackBoxes(boxes, levelLabel, penalty);
        }

        private static string Scalar(JsonNode val)
        {
            switch (val.Kind)
            {
                case JsonKind.String: return val.AsString();
                case JsonKind.Bool: return val.AsBool() ? "Yes" : "No";
                case JsonKind.Int: return val.AsLong().ToString(CultureInfo.InvariantCulture);
                case JsonKind.Float: return val.AsDouble().ToString("0.##", CultureInfo.InvariantCulture);
                default: return null;
            }
        }
    }
}
