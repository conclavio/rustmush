// Unity Content Studio Mind Envelope UI Schema, Preset Validator & House Doctrine
// Manifest Analyzer — parity with web/src/lib/content/mind-envelope-studio.ts (PR 38).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioEnvelopeField
    {
        public string SectionId = string.Empty;
        public string SectionLabel = string.Empty;
        public string Station = "helm";
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Kind = "slider";
        public double Min;
        public double Max = 100.0;
        public double Step = 1.0;
        public double Scale = 1.0;
        public string Unit = string.Empty;
        public List<string> Choices = new List<string>();
        public JsonNode DefaultValue;
    }

    public sealed class StudioEnvelopeFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string Preset = string.Empty;
        public string FieldId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioPresetComparisonRow
    {
        public string FieldId = string.Empty;
        public string Label = string.Empty;
        public string Unit = string.Empty;
        public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.Ordinal);
        public bool DiffersAcrossPresets;
    }

    public sealed class StudioMindEnvelopeReport
    {
        public string DeclaredClass = "II";
        public string MindAbi = string.Empty;
        public int SectionCount;
        public List<StudioEnvelopeField> Fields = new List<StudioEnvelopeField>();
        public List<string> PresetNames = new List<string>();
        public Dictionary<string, Dictionary<string, JsonNode>> Presets = new Dictionary<string, Dictionary<string, JsonNode>>();
        public List<StudioEnvelopeFinding> Findings = new List<StudioEnvelopeFinding>();
        public List<StudioPresetComparisonRow> ComparisonRows = new List<StudioPresetComparisonRow>();
        public int ErrorCount;
        public int WarningCount;
        public int Score = 100;
    }

    public sealed class StudioDoctrineTriadFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string Symbol = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioDoctrineTriadReport
    {
        public readonly List<string> ScriptFunctions = new List<string>();
        public readonly List<string> ScriptMemoryKeys = new List<string>();
        public readonly List<string> ScriptCardParams = new List<string>();
        public readonly List<string> EnvelopeFieldIds = new List<string>();
        public readonly List<string> ManifestFunctions = new List<string>();
        public readonly List<string> ManifestMemoryKeys = new List<string>();
        public readonly List<StudioDoctrineTriadFinding> Findings = new List<StudioDoctrineTriadFinding>();
        public int ErrorCount;
        public int WarningCount;
        public int Score = 100;
    }

    public sealed class StudioDoctrineManifestReport
    {
        public string Name = string.Empty;
        public string ContentId = string.Empty;
        public string DeclaredClass = "I";
        public long OpsCeiling = 1500;
        public string MindAbi = string.Empty;
        public string SourceSha256 = string.Empty;
        public long SourceBytes;
        public bool SourceShaValid = true;
        public string EnvelopeSha256 = string.Empty;
        public bool EnvelopeShaValid = true;
        public bool IsHouseOrAcceptance;
        public int ProfileCount;
        public int FunctionCount;
        public int MemoryKeyCount;
        public List<string> Functions = new List<string>();
        public List<string> MemoryKeys = new List<string>();
        public List<string> Warnings = new List<string>();
    }

    public static class TacSimMindEnvelopeModel
    {
        public const int MaxEnvelopeSections = 16;
        public const int MaxEnvelopeFields = 64;
        public const int MaxChoiceOptions = 32;
        public const int MaxEnvelopePresets = 8;

        public static int MaxProfilesForClass(string declaredClass)
        {
            if (declaredClass == "0") return 1;
            if (declaredClass == "I") return 2;
            if (declaredClass == "II") return 3;
            if (declaredClass == "III") return 4;
            return 2;
        }

        public static int MaxMemoryKeysForClass(string declaredClass)
        {
            if (declaredClass == "0") return 16;
            if (declaredClass == "I") return 32;
            if (declaredClass == "II") return 64;
            if (declaredClass == "III") return 128;
            return 32;
        }

        private static bool IsValidSliderScale(JsonNode n)
        {
            if (!IsNumeric(n)) return false;
            double v = n.AsDouble();
            if (Math.Abs(v - Math.Round(v)) > 1e-6) return false;
            long iv = (long)Math.Round(v);
            return iv == 1L || iv == 10L || iv == 100L || iv == 1000L;
        }

        private static bool IsNumeric(JsonNode n) => n != null && (n.Kind == JsonKind.Int || n.Kind == JsonKind.Float);

        private static bool IsOffStep(double v, double min, double step)
        {
            if (step <= 0.0) return false;
            double rem = Math.Abs((v - min) % step);
            return rem > 1e-6 && Math.Abs(rem - step) > 1e-6;
        }

        public static StudioMindEnvelopeReport AnalyzeEnvelope(JsonNode doc)
        {
            var report = new StudioMindEnvelopeReport();
            if (doc == null || !doc.IsObject) return report;

            report.DeclaredClass = doc.Str("declared_class", "II");
            report.MindAbi = doc.Str("mind_abi", string.Empty);

            if (report.DeclaredClass != "0" && report.DeclaredClass != "I" && report.DeclaredClass != "II" && report.DeclaredClass != "III")
                AddFinding(report, "error", "INVALID_DECLARED_CLASS", string.Empty, string.Empty, $"declared_class '{report.DeclaredClass}' must be 0, I, II, or III.");

            var fieldMap = new Dictionary<string, StudioEnvelopeField>(StringComparer.Ordinal);
            var seenSections = new HashSet<string>(StringComparer.Ordinal);
            var schema = doc["schema"];
            var sections = schema.IsObject ? schema["sections"].AsArray() : null;
            if (sections != null)
            {
                report.SectionCount = sections.Count;
                if (sections.Count > MaxEnvelopeSections)
                    AddFinding(report, "error", "TOO_MANY_SECTIONS", string.Empty, string.Empty, $"Envelope defines {sections.Count} sections, exceeding limit ({MaxEnvelopeSections}).");
                for (int s = 0; s < sections.Count; s++)
                {
                    var sec = sections[s];
                    if (!sec.IsObject) continue;
                    string secId = sec.Str("id", $"sec_{s}");
                    if (!seenSections.Add(secId))
                        AddFinding(report, "error", "DUPLICATE_SECTION_ID", string.Empty, string.Empty, $"Duplicate section identifier '{secId}'.");
                    string secLabel = sec.Str("label", secId);
                    string station = sec.Str("station", "helm");
                    var fields = sec["fields"].AsArray();
                    if (fields == null) continue;
                    for (int f = 0; f < fields.Count; f++)
                    {
                        var fo = fields[f];
                        if (!fo.IsObject) continue;
                        string fid = fo.Str("id", string.Empty);
                        if (string.IsNullOrEmpty(fid)) continue;
                        if (fieldMap.ContainsKey(fid))
                            AddFinding(report, "error", "DUPLICATE_FIELD_ID", string.Empty, fid, $"Duplicate field identifier '{fid}'; field IDs must be globally unique across sections.");
                        var w = fo["widget"];
                        string kind = w.IsObject ? w.Str("kind", "slider") : "slider";
                        var field = new StudioEnvelopeField
                        {
                            SectionId = secId,
                            SectionLabel = secLabel,
                            Station = station,
                            Id = fid,
                            Label = fo.Str("label", fid),
                            Kind = kind,
                            Min = w.IsObject ? w.Double("min", 0.0) : 0.0,
                            Max = w.IsObject ? w.Double("max", 100.0) : 100.0,
                            Step = w.IsObject ? w.Double("step", 1.0) : 1.0,
                            Scale = w.IsObject ? Math.Max(1.0, w.Double("scale", 1.0)) : 1.0,
                            Unit = w.IsObject ? w.Str("unit", string.Empty) : string.Empty,
                            DefaultValue = w.IsObject ? w["default"] : JsonNode.Null,
                        };
                        if (w.IsObject && w["choices"].IsArray)
                        {
                            var arr = w["choices"].AsArray();
                            for (int c = 0; c < arr.Count; c++)
                            {
                                string opt = arr[c].AsString();
                                if (!string.IsNullOrEmpty(opt)) field.Choices.Add(opt);
                            }
                        }

                        if (kind == "slider")
                        {
                            if (field.Min > field.Max)
                                AddFinding(report, "error", "SLIDER_BOUNDS_INVALID", string.Empty, fid, $"Slider '{fid}' min > max.");
                            if (field.Step <= 0.0)
                                AddFinding(report, "error", "SLIDER_STEP_INVALID", string.Empty, fid, $"Slider '{fid}' step must be > 0.");
                            if (w.IsObject && w.ContainsKey("scale") && !w["scale"].IsNull && !IsValidSliderScale(w["scale"]))
                                AddFinding(report, "error", "SLIDER_SCALE_INVALID", string.Empty, fid, $"Slider '{fid}' scale must be 1, 10, 100, or 1000.");
                            if (field.Min <= field.Max && field.Step > 0.0 && IsOffStep(field.Max, field.Min, field.Step))
                                AddFinding(report, "warning", "SLIDER_MAX_OFF_STEP", string.Empty, fid, $"Slider '{fid}' max ({field.Max}) does not lie on step grid.");
                            double dv = IsNumeric(field.DefaultValue) ? field.DefaultValue.AsDouble() : field.Min;
                            if (dv < field.Min || dv > field.Max)
                                AddFinding(report, "error", "DEFAULT_OUT_OF_RANGE", string.Empty, fid, $"Slider '{fid}' default {dv} outside [{field.Min}, {field.Max}].");
                        }
                        else if (kind == "choice")
                        {
                            bool hasStrDefault = field.DefaultValue != null && field.DefaultValue.Kind == JsonKind.String;
                            string ds = hasStrDefault
                                ? field.DefaultValue.AsString()
                                : (field.Choices.Count > 0 ? field.Choices[0] : string.Empty);
                            if (!hasStrDefault && field.Choices.Count > 0)
                                field.DefaultValue = JsonNode.FromString(ds);
                            if (field.Choices.Count == 0)
                                AddFinding(report, "error", "CHOICE_EMPTY", string.Empty, fid, $"Choice '{fid}' has no options.");
                            else
                            {
                                if (field.Choices.Count > MaxChoiceOptions)
                                    AddFinding(report, "error", "CHOICE_TOO_MANY_OPTIONS", string.Empty, fid, $"Choice '{fid}' has {field.Choices.Count} options, exceeding limit ({MaxChoiceOptions}).");
                                var distinctChoices = new HashSet<string>(field.Choices, StringComparer.Ordinal);
                                if (distinctChoices.Count != field.Choices.Count)
                                    AddFinding(report, "error", "CHOICE_DUPLICATE_OPTION", string.Empty, fid, $"Choice '{fid}' contains duplicate option identifiers.");
                                if (!field.Choices.Contains(ds))
                                    AddFinding(report, "error", "CHOICE_DEFAULT_INVALID", string.Empty, fid, $"Choice '{fid}' default '{ds}' not in choices.");
                            }
                        }

                        report.Fields.Add(field);
                        fieldMap[fid] = field;
                    }
                }
            }

            if (report.Fields.Count > MaxEnvelopeFields)
                AddFinding(report, "error", "TOO_MANY_FIELDS", string.Empty, string.Empty, $"Envelope defines {report.Fields.Count} fields, exceeding limit ({MaxEnvelopeFields}).");

            var presetsObj = doc["presets"].AsObject();
            var profilesObj = doc["profiles"].AsObject();
            if (presetsObj != null && presetsObj.Count > MaxEnvelopePresets)
                AddFinding(report, "error", "TOO_MANY_PRESETS", string.Empty, string.Empty, $"Envelope defines {presetsObj.Count} presets, exceeding limit ({MaxEnvelopePresets}).");
            int classProfileCap = MaxProfilesForClass(report.DeclaredClass);
            if (profilesObj != null && profilesObj.Count > classProfileCap)
                AddFinding(report, "error", "PROFILE_COUNT_EXCEEDS_CLASS", string.Empty, string.Empty, $"Class {report.DeclaredClass} carries at most {classProfileCap} profiles (found {profilesObj.Count}).");

            CheckCaseCollisions(report, "presets", presetsObj);
            CheckCaseCollisions(report, "profiles", profilesObj);

            var nameSet = new HashSet<string>(StringComparer.Ordinal);
            if (presetsObj != null)
            {
                foreach (var kv in presetsObj)
                    if (nameSet.Add(kv.Key)) report.PresetNames.Add(kv.Key);
            }
            if (profilesObj != null)
            {
                foreach (var kv in profilesObj)
                    if (nameSet.Add(kv.Key)) report.PresetNames.Add(kv.Key);
            }

            for (int i = 0; i < report.PresetNames.Count; i++)
            {
                string pName = report.PresetNames[i];
                JsonNode pNode = presetsObj != null && presetsObj.TryGetValue(pName, out JsonNode pn) ? pn : null;
                JsonNode prNode = profilesObj != null && profilesObj.TryGetValue(pName, out JsonNode prn) ? prn : null;
                var src = (pNode != null && pNode.IsObject ? pNode : prNode)?.AsObject();
                var parsed = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
                if (src != null)
                {
                    for (int fi = 0; fi < report.Fields.Count; fi++)
                    {
                        string reqFid = report.Fields[fi].Id;
                        if (!src.ContainsKey(reqFid))
                            AddFinding(report, "error", "PRESET_MISSING_FIELD", pName, reqFid, $"Preset '{pName}' is missing required schema field '{reqFid}'.");
                    }
                    foreach (var kv in src)
                    {
                        parsed[kv.Key] = kv.Value;
                        if (!fieldMap.TryGetValue(kv.Key, out StudioEnvelopeField spec))
                        {
                            AddFinding(report, "error", "PRESET_UNKNOWN_FIELD", pName, kv.Key, $"Preset '{pName}' sets unknown field '{kv.Key}'.");
                            continue;
                        }
                        if (spec.Kind == "slider")
                        {
                            if (!IsNumeric(kv.Value))
                                AddFinding(report, "error", "PRESET_TYPE_MISMATCH", pName, kv.Key, $"Preset '{pName}.{kv.Key}' must be numeric.");
                            else
                            {
                                double v = kv.Value.AsDouble();
                                if (v < spec.Min || v > spec.Max)
                                    AddFinding(report, "error", "PRESET_OUT_OF_RANGE", pName, kv.Key, $"Preset '{pName}.{kv.Key}' ({v}) outside [{spec.Min}, {spec.Max}].");
                                else if (IsOffStep(v, spec.Min, spec.Step))
                                    AddFinding(report, "warning", "PRESET_OFF_STEP", pName, kv.Key, $"Preset '{pName}.{kv.Key}' ({v}) is not aligned to step {spec.Step}.");
                            }
                        }
                        else if (spec.Kind == "choice")
                        {
                            string s = kv.Value.Kind == JsonKind.String ? kv.Value.AsString() : string.Empty;
                            if (!spec.Choices.Contains(s))
                                AddFinding(report, "error", "PRESET_INVALID_CHOICE", pName, kv.Key, $"Preset '{pName}.{kv.Key}' choice '{s}' is invalid.");
                        }
                        else if (spec.Kind == "toggle" && kv.Value.Kind != JsonKind.Bool)
                        {
                            AddFinding(report, "error", "PRESET_TYPE_MISMATCH", pName, kv.Key, $"Preset '{pName}.{kv.Key}' must be boolean.");
                        }
                    }
                }

                if (pNode != null && pNode.IsObject && prNode != null && prNode.IsObject)
                {
                    var pMap = pNode.AsObject();
                    var prMap = prNode.AsObject();
                    var unionKeys = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var kv in pMap) unionKeys.Add(kv.Key);
                    foreach (var kv in prMap) unionKeys.Add(kv.Key);
                    foreach (var key in unionKeys)
                    {
                        bool inP = pMap.TryGetValue(key, out JsonNode pv);
                        bool inPr = prMap.TryGetValue(key, out JsonNode prv);
                        if (!inP || !inPr || !string.Equals(pv.ToJson(), prv.ToJson(), StringComparison.Ordinal))
                        {
                            AddFinding(report, "warning", "PRESET_PROFILE_DRIFT", pName, key, $"Preset '{pName}.{key}' drifted from profiles.");
                        }
                    }
                }

                report.Presets[pName] = parsed;
            }

            for (int fi = 0; fi < report.Fields.Count; fi++)
            {
                var field = report.Fields[fi];
                var row = new StudioPresetComparisonRow
                {
                    FieldId = field.Id,
                    Label = field.Label,
                    Unit = field.Unit,
                };
                var distinct = new HashSet<string>(StringComparer.Ordinal);
                for (int pi = 0; pi < report.PresetNames.Count; pi++)
                {
                    string pName = report.PresetNames[pi];
                    JsonNode rawVal = field.DefaultValue;
                    if (report.Presets.TryGetValue(pName, out var pMap) && pMap.TryGetValue(field.Id, out var presetVal))
                        rawVal = presetVal;
                    string formatted = FormatValue(field, rawVal);
                    row.Values[pName] = formatted;
                    distinct.Add(formatted);
                }
                row.DiffersAcrossPresets = distinct.Count > 1;
                report.ComparisonRows.Add(row);
            }

            report.Score = Math.Max(0, 100 - report.ErrorCount * 15 - report.WarningCount * 5);
            return report;
        }

        public static JsonNode UpdatePresetValue(JsonNode doc, string presetName, string fieldId, JsonNode value)
        {
            var next = doc != null ? doc.Clone() : JsonNode.NewObject();
            bool hasInPresets = next["presets"].IsObject && next["presets"].ContainsKey(presetName);
            bool hasInProfiles = next["profiles"].IsObject && next["profiles"].ContainsKey(presetName);

            if (hasInPresets || !hasInProfiles)
            {
                if (!next["presets"].IsObject) next["presets"] = JsonNode.NewObject();
                if (!next["presets"][presetName].IsObject) next["presets"][presetName] = JsonNode.NewObject();
                next["presets"][presetName][fieldId] = value.Clone();
            }
            if (hasInProfiles)
            {
                if (!next["profiles"][presetName].IsObject) next["profiles"][presetName] = JsonNode.NewObject();
                next["profiles"][presetName][fieldId] = value.Clone();
            }
            return next;
        }

        public static JsonNode UpdateWidgetField(
            JsonNode doc,
            string sectionId,
            string fieldId,
            double? min = null,
            double? max = null,
            double? step = null,
            JsonNode defaultValue = null,
            string unit = null,
            string help = null)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var sections = next["schema"].IsObject ? next["schema"]["sections"].AsArray() : null;
            if (sections == null) return next;
            for (int s = 0; s < sections.Count; s++)
            {
                var sec = sections[s];
                if (!sec.IsObject || !string.Equals(sec.Str("id", string.Empty), sectionId, StringComparison.Ordinal))
                    continue;
                var fields = sec["fields"].AsArray();
                if (fields == null) continue;
                for (int f = 0; f < fields.Count; f++)
                {
                    var fo = fields[f];
                    if (!fo.IsObject || !string.Equals(fo.Str("id", string.Empty), fieldId, StringComparison.Ordinal))
                        continue;
                    if (!fo["widget"].IsObject) fo["widget"] = JsonNode.NewObject();
                    var w = fo["widget"];
                    if (min.HasValue) w["min"] = FromNumber(min.Value);
                    if (max.HasValue) w["max"] = FromNumber(max.Value);
                    if (step.HasValue) w["step"] = FromNumber(step.Value);
                    if (defaultValue != null) w["default"] = defaultValue.Clone();
                    if (unit != null) w["unit"] = JsonNode.FromString(unit);
                    if (help != null) w["help"] = JsonNode.FromString(help);
                }
            }
            return next;
        }

        public static JsonNode AddPreset(JsonNode doc, string presetName)
        {
            string trimmed = presetName != null ? presetName.Trim() : string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(trimmed)) return doc;
            var rep = AnalyzeEnvelope(doc);
            var defaults = JsonNode.NewObject();
            for (int i = 0; i < rep.Fields.Count; i++)
            {
                var f = rep.Fields[i];
                defaults[f.Id] = f.DefaultValue != null && !f.DefaultValue.IsNull
                    ? f.DefaultValue.Clone()
                    : (f.Kind == "toggle" ? JsonNode.FromBool(false) : f.Kind == "choice" ? JsonNode.FromString(f.Choices.Count > 0 ? f.Choices[0] : string.Empty) : FromNumber(f.Min));
            }
            var next = doc.Clone();
            bool hasPresets = next["presets"].IsObject && next["presets"].AsObject().Count > 0;
            bool hasProfiles = next["profiles"].IsObject && next["profiles"].AsObject().Count > 0;
            if (hasPresets || !hasProfiles)
            {
                if (!next["presets"].IsObject) next["presets"] = JsonNode.NewObject();
                next["presets"][trimmed] = defaults.Clone();
            }
            if (hasProfiles)
            {
                if (!next["profiles"].IsObject) next["profiles"] = JsonNode.NewObject();
                next["profiles"][trimmed] = defaults.Clone();
            }
            return next;
        }

        public static JsonNode DuplicatePreset(JsonNode doc, string presetName, out string newPresetName)
        {
            newPresetName = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(presetName)) return doc;
            var rep = AnalyzeEnvelope(doc);
            if (!rep.PresetNames.Contains(presetName)) return doc;

            var lowerSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rep.PresetNames.Count; i++) lowerSeen.Add(rep.PresetNames[i]);
            string first = presetName + "_copy";
            string candidate = first;
            int suffix = 2;
            while (lowerSeen.Contains(candidate))
            {
                candidate = first + "_" + suffix;
                suffix++;
            }
            newPresetName = candidate;

            var next = doc.Clone();
            JsonNode src = null;
            if (next["presets"].IsObject && next["presets"].ContainsKey(presetName))
                src = next["presets"][presetName].Clone();
            else if (next["profiles"].IsObject && next["profiles"].ContainsKey(presetName))
                src = next["profiles"][presetName].Clone();
            else
                src = JsonNode.NewObject();

            bool hasPresets = next["presets"].IsObject && next["presets"].AsObject().Count > 0;
            bool hasProfiles = next["profiles"].IsObject && next["profiles"].AsObject().Count > 0;
            if (hasPresets || !hasProfiles)
            {
                if (!next["presets"].IsObject) next["presets"] = JsonNode.NewObject();
                next["presets"][candidate] = src.Clone();
            }
            if (hasProfiles)
            {
                if (!next["profiles"].IsObject) next["profiles"] = JsonNode.NewObject();
                next["profiles"][candidate] = src.Clone();
            }
            return next;
        }

        public static JsonNode RemovePreset(JsonNode doc, string presetName, out bool removed, out string nextPresetName)
        {
            removed = false;
            nextPresetName = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(presetName)) return doc;
            var rep = AnalyzeEnvelope(doc);
            int idx = rep.PresetNames.IndexOf(presetName);
            if (idx < 0)
            {
                nextPresetName = rep.PresetNames.Count > 0 ? rep.PresetNames[0] : string.Empty;
                return doc;
            }
            if (rep.PresetNames.Count <= 1)
            {
                nextPresetName = presetName;
                return doc;
            }

            var next = doc.Clone();
            if (next["presets"].IsObject) next["presets"].RemoveKey(presetName);
            if (next["profiles"].IsObject) next["profiles"].RemoveKey(presetName);
            var remaining = new List<string>();
            for (int i = 0; i < rep.PresetNames.Count; i++)
            {
                if (!string.Equals(rep.PresetNames[i], presetName, StringComparison.Ordinal))
                    remaining.Add(rep.PresetNames[i]);
            }
            nextPresetName = remaining.Count > 0 ? remaining[Math.Min(idx, remaining.Count - 1)] : string.Empty;
            removed = true;
            return next;
        }

        public static JsonNode ClampAndSyncPresets(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();

            // Step 1: Repair schema widget bounds & defaults before clamping presets
            var sections = next["schema"].IsObject ? next["schema"]["sections"].AsArray() : null;
            if (sections != null)
            {
                for (int s = 0; s < sections.Count; s++)
                {
                    var sec = sections[s];
                    if (!sec.IsObject) continue;
                    var fields = sec["fields"].AsArray();
                    if (fields == null) continue;
                    for (int f = 0; f < fields.Count; f++)
                    {
                        var fo = fields[f];
                        if (!fo.IsObject || !fo["widget"].IsObject) continue;
                        var w = fo["widget"];
                        string kind = w.Str("kind", "slider");
                        if (kind == "slider")
                        {
                            double min = w.Double("min", 0.0);
                            double max = w.Double("max", 100.0);
                            double step = w.Double("step", 1.0);
                            if (min > max)
                            {
                                double tmp = min;
                                min = max;
                                max = tmp;
                                w["min"] = FromNumber(min);
                                w["max"] = FromNumber(max);
                                fixedCount++;
                            }
                            if (step <= 0.0)
                            {
                                step = 1.0;
                                w["step"] = FromNumber(step);
                                fixedCount++;
                            }
                            if (w.ContainsKey("scale") && !w["scale"].IsNull && !IsValidSliderScale(w["scale"]))
                            {
                                w["scale"] = JsonNode.FromLong(1L);
                                fixedCount++;
                            }
                            if (min <= max && step > 0.0 && IsOffStep(max, min, step) && (max - min) >= step)
                            {
                                max = min + Math.Floor((max - min) / step) * step;
                                w["max"] = FromNumber(max);
                                fixedCount++;
                            }
                            var defNode = w["default"];
                            double dv = IsNumeric(defNode) ? defNode.AsDouble() : min;
                            bool defOffStep = min <= max && step > 0.0 && IsOffStep(dv, min, step);
                            if (!IsNumeric(defNode) || dv < min || dv > max || defOffStep)
                            {
                                double clamped = Math.Max(min, Math.Min(max, dv));
                                double snapped = min + Math.Floor((clamped - min) / step + 0.5) * step;
                                snapped = Math.Max(min, Math.Min(max, snapped));
                                w["default"] = FromNumber(snapped);
                                fixedCount++;
                            }
                        }
                        else if (kind == "choice")
                        {
                            var choices = new List<string>();
                            var seenChoices = new HashSet<string>(StringComparer.Ordinal);
                            int rawCount = 0;
                            if (w["choices"].IsArray)
                            {
                                var arr = w["choices"].AsArray();
                                rawCount = arr.Count;
                                for (int c = 0; c < arr.Count; c++)
                                {
                                    string opt = arr[c].AsString();
                                    if (!string.IsNullOrEmpty(opt) && seenChoices.Add(opt)) choices.Add(opt);
                                }
                            }
                            if (choices.Count != rawCount && w["choices"].IsArray)
                            {
                                var dedupArr = JsonNode.NewArray();
                                for (int c = 0; c < choices.Count; c++) dedupArr.Add(JsonNode.FromString(choices[c]));
                                w["choices"] = dedupArr;
                                fixedCount++;
                            }
                            string ds = w["default"].Kind == JsonKind.String ? w["default"].AsString() : string.Empty;
                            if (choices.Count > 0 && !choices.Contains(ds))
                            {
                                w["default"] = JsonNode.FromString(choices[0]);
                                fixedCount++;
                            }
                        }
                    }
                }
            }

            var rep = AnalyzeEnvelope(next);
            var fieldMap = new Dictionary<string, StudioEnvelopeField>(StringComparer.Ordinal);
            for (int i = 0; i < rep.Fields.Count; i++) fieldMap[rep.Fields[i].Id] = rep.Fields[i];

            fixedCount += RepairBucket(next["presets"], fieldMap, rep.Fields);
            fixedCount += RepairBucket(next["profiles"], fieldMap, rep.Fields);

            var pObj = next["presets"].AsObject();
            var prObj = next["profiles"].AsObject();
            if (pObj != null && prObj != null)
            {
                foreach (var kv in pObj)
                {
                    if (!prObj.ContainsKey(kv.Key)) continue;
                    if (!string.Equals(kv.Value.ToJson(), prObj[kv.Key].ToJson(), StringComparison.Ordinal))
                    {
                        next["profiles"][kv.Key] = kv.Value.Clone();
                        fixedCount++;
                    }
                }
            }
            return fixedCount > 0 ? next : doc;
        }

        public static JsonNode RepairDoctrineManifest(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var rep = AnalyzeDoctrineManifest(doc);
            var next = doc.Clone();

            long cap = rep.DeclaredClass == "III" ? 4500L : rep.DeclaredClass == "II" ? 3000L : 1500L;
            if (rep.OpsCeiling > cap || rep.OpsCeiling < 250L)
            {
                long clamped = Math.Max(250L, Math.Min(cap, rep.OpsCeiling));
                if (next.ContainsKey("ops_ceiling") || !next["limits"].IsObject)
                    next["ops_ceiling"] = JsonNode.FromLong(clamped);
                else
                    next["limits"]["ops"] = JsonNode.FromLong(clamped);
                fixedCount++;
            }

            var seenFns = new HashSet<string>(StringComparer.Ordinal);
            var dedupFns = JsonNode.NewArray();
            bool dupFn = false;
            for (int i = 0; i < rep.Functions.Count; i++)
            {
                if (seenFns.Add(rep.Functions[i])) dedupFns.Add(JsonNode.FromString(rep.Functions[i]));
                else dupFn = true;
            }
            bool needsThink = rep.IsHouseOrAcceptance && !seenFns.Contains("think");
            if (needsThink)
            {
                dedupFns.Add(JsonNode.FromString("think"));
                next["functions"] = dedupFns;
                fixedCount++;
                if (dupFn) fixedCount++;
            }
            else if (dupFn && next["functions"].IsArray)
            {
                next["functions"] = dedupFns;
                fixedCount++;
            }

            if (next["memory_keys"].IsArray)
            {
                var seenMem = new HashSet<string>(StringComparer.Ordinal);
                var cleanMem = JsonNode.NewArray();
                bool changedMem = false;
                for (int i = 0; i < rep.MemoryKeys.Count; i++)
                {
                    string mk = rep.MemoryKeys[i];
                    if (string.IsNullOrEmpty(mk))
                    {
                        changedMem = true;
                        continue;
                    }
                    if (seenMem.Add(mk)) cleanMem.Add(JsonNode.FromString(mk));
                    else changedMem = true;
                }
                if (changedMem)
                {
                    next["memory_keys"] = cleanMem;
                    fixedCount++;
                }
            }

            string srcSha = next.Str("source_sha256", string.Empty);
            if (!string.IsNullOrEmpty(srcSha) && !IsHex64(srcSha) && IsHex64CaseInsensitive(srcSha))
            {
                next["source_sha256"] = JsonNode.FromString(srcSha.ToLowerInvariant());
                fixedCount++;
            }

            string envSha = next.Str("envelope_sha256", string.Empty);
            if (!string.IsNullOrEmpty(envSha) && !IsHex64(envSha) && IsHex64CaseInsensitive(envSha))
            {
                next["envelope_sha256"] = JsonNode.FromString(envSha.ToLowerInvariant());
                fixedCount++;
            }

            return fixedCount > 0 ? next : doc;
        }

        public static StudioDoctrineManifestReport AnalyzeDoctrineManifest(JsonNode doc)
        {
            var rep = new StudioDoctrineManifestReport();
            if (doc == null || !doc.IsObject) return rep;

            rep.Name = doc.Str("name", "Unnamed Doctrine");
            rep.ContentId = doc.Str("content_id", string.Empty);
            rep.MindAbi = doc.Str("mind_abi", string.Empty);
            rep.SourceSha256 = doc.Str("source_sha256", string.Empty);
            rep.SourceBytes = doc.Long("source_bytes", 0L);
            rep.EnvelopeSha256 = doc.Str("envelope_sha256", string.Empty);

            string cls = doc.Str("declared_class", string.Empty);
            if (string.IsNullOrEmpty(cls)) cls = doc.Str("core", string.Empty);
            if (string.IsNullOrEmpty(cls)) cls = doc.Str("rated_class", "I");
            rep.DeclaredClass = cls;

            long ops = doc.Long("ops_ceiling", 0L);
            if (ops <= 0 && doc["limits"].IsObject) ops = doc["limits"].Long("ops", 1500L);
            if (ops <= 0) ops = 1500L;
            rep.OpsCeiling = ops;

            if (doc["profiles"].IsArray) rep.ProfileCount += doc["profiles"].Count;
            if (doc["roles"].IsArray) rep.ProfileCount += doc["roles"].Count;
            if (doc["functions"].IsArray)
            {
                var arr = doc["functions"].AsArray();
                for (int i = 0; i < arr.Count; i++)
                {
                    string fn = arr[i].AsString();
                    if (!string.IsNullOrEmpty(fn)) rep.Functions.Add(fn);
                }
                rep.FunctionCount = rep.Functions.Count;
            }
            if (doc["memory_keys"].IsArray)
            {
                var marr = doc["memory_keys"].AsArray();
                for (int i = 0; i < marr.Count; i++)
                {
                    if (marr[i].Kind == JsonKind.String) rep.MemoryKeys.Add(marr[i].AsString());
                }
                rep.MemoryKeyCount = rep.MemoryKeys.Count;
            }

            rep.IsHouseOrAcceptance = !string.IsNullOrEmpty(rep.SourceSha256) || !string.IsNullOrEmpty(rep.ContentId) || rep.FunctionCount > 0;
            rep.SourceShaValid = string.IsNullOrEmpty(rep.SourceSha256) || IsHex64(rep.SourceSha256);
            rep.EnvelopeShaValid = string.IsNullOrEmpty(rep.EnvelopeSha256) || IsHex64(rep.EnvelopeSha256);
            if (rep.IsHouseOrAcceptance && !rep.SourceShaValid)
                rep.Warnings.Add("source_sha256 must be 64 lowercase hex characters.");
            if (!string.IsNullOrEmpty(rep.EnvelopeSha256) && !rep.EnvelopeShaValid)
                rep.Warnings.Add("envelope_sha256 must be 64 lowercase hex characters.");

            long cap = cls == "III" ? 4500L : cls == "II" ? 3000L : 1500L;
            if (rep.OpsCeiling > cap)
                rep.Warnings.Add($"Ops ceiling ({rep.OpsCeiling}) exceeds Class {cls} cap ({cap}).");
            if (rep.IsHouseOrAcceptance && !rep.Functions.Contains("think"))
                rep.Warnings.Add("Declared functions list is missing entrypoint 'think'.");
            if (rep.Functions.Count > TacSimMindScriptModel.MaxSandboxFunctions)
                rep.Warnings.Add($"Declared functions ({rep.Functions.Count}) exceed D-UM-25 sandbox limit ({TacSimMindScriptModel.MaxSandboxFunctions}).");
            if (new HashSet<string>(rep.Functions, StringComparer.Ordinal).Count != rep.Functions.Count)
                rep.Warnings.Add("Declared functions list contains duplicate entries.");

            int memCap = MaxMemoryKeysForClass(cls);
            if (rep.MemoryKeys.Count > memCap)
                rep.Warnings.Add($"Declared memory_keys ({rep.MemoryKeys.Count}) exceed Class {cls} cap ({memCap}, D-UM-30).");
            var badMemKeys = new List<string>();
            for (int i = 0; i < rep.MemoryKeys.Count; i++)
            {
                if (rep.MemoryKeys[i].Length == 0 || rep.MemoryKeys[i].Length > TacSimMindScriptModel.MaxSandboxMemoryKeyChars)
                    badMemKeys.Add(rep.MemoryKeys[i]);
            }
            if (badMemKeys.Count > 0)
                rep.Warnings.Add($"Declared memory_keys contain empty or >24-char key(s) (D-UM-30): {string.Join(", ", badMemKeys)}.");
            if (new HashSet<string>(rep.MemoryKeys, StringComparer.Ordinal).Count != rep.MemoryKeys.Count)
                rep.Warnings.Add("Declared memory_keys list contains duplicate entries.");

            return rep;
        }

        public static string ComputeSha256HexUtf8(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        public static StudioDoctrineTriadReport AuditDoctrineTriad(
            string scriptSource,
            JsonNode envelopeDoc,
            JsonNode manifestDoc,
            string envelopeRawText = null)
        {
            var script = TacSimMindScriptModel.Analyze(scriptSource ?? string.Empty);
            var env = AnalyzeEnvelope(envelopeDoc);
            var man = AnalyzeDoctrineManifest(manifestDoc);

            var rep = new StudioDoctrineTriadReport();
            rep.ScriptFunctions.AddRange(script.Functions);
            rep.ScriptMemoryKeys.AddRange(script.MemoryKeys);
            rep.ScriptCardParams.AddRange(script.CardParams);
            for (int i = 0; i < env.Fields.Count; i++) rep.EnvelopeFieldIds.Add(env.Fields[i].Id);
            rep.ManifestFunctions.AddRange(man.Functions);
            rep.ManifestMemoryKeys.AddRange(man.MemoryKeys);

            var envFieldSet = new HashSet<string>(rep.EnvelopeFieldIds, StringComparer.Ordinal);
            var scriptParamSet = new HashSet<string>(script.CardParams, StringComparer.Ordinal);
            var manFnSet = new HashSet<string>(man.Functions, StringComparer.Ordinal);
            var manMemSet = new HashSet<string>(man.MemoryKeys, StringComparer.Ordinal);
            bool hasEnvelope = envelopeDoc != null && envelopeDoc.IsObject;
            bool hasManifest = manifestDoc != null && manifestDoc.IsObject;

            if (hasEnvelope)
            {
                for (int i = 0; i < script.CardParams.Count; i++)
                {
                    string p = script.CardParams[i];
                    if (!envFieldSet.Contains(p))
                        AddTriadFinding(rep, "error", "UNDECLARED_CARD_PARAM", p, $"Script reads card param '{p}' which is not declared in envelope schema.");
                }
                if (!string.IsNullOrWhiteSpace(scriptSource))
                {
                    for (int i = 0; i < rep.EnvelopeFieldIds.Count; i++)
                    {
                        string fid = rep.EnvelopeFieldIds[i];
                        if (!scriptParamSet.Contains(fid))
                            AddTriadFinding(rep, "warning", "UNUSED_ENVELOPE_FIELD", fid, $"Envelope field '{fid}' is never read by the Rhai script.");
                    }
                }
            }

            if (hasManifest)
            {
                for (int i = 0; i < script.MemoryKeys.Count; i++)
                {
                    string k = script.MemoryKeys[i];
                    if (!manMemSet.Contains(k))
                        AddTriadFinding(rep, "warning", "UNDECLARED_MEMORY_KEY", k, $"Script writes memory key '{k}' not listed in manifest memory_keys.");
                }
                for (int i = 0; i < script.Functions.Count; i++)
                {
                    string fn = script.Functions[i];
                    if (!manFnSet.Contains(fn))
                        AddTriadFinding(rep, "warning", "UNDECLARED_MANIFEST_FN", fn, $"Script defines function '{fn}' not listed in manifest functions.");
                }
                if (man.SourceBytes > 0L && man.SourceBytes != script.ByteCount)
                    AddTriadFinding(rep, "warning", "SOURCE_BYTES_DRIFT", string.Empty, $"Manifest source_bytes ({man.SourceBytes}) differs from script byte count ({script.ByteCount}).");
                if (!string.IsNullOrEmpty(man.SourceSha256) && !string.IsNullOrEmpty(scriptSource))
                {
                    string expectedSrc = ComputeSha256HexUtf8(scriptSource);
                    if (!string.Equals(man.SourceSha256, expectedSrc, StringComparison.Ordinal))
                        AddTriadFinding(rep, "error", "SOURCE_SHA256_MISMATCH", string.Empty, $"Manifest source_sha256 differs from script SHA-256 ({expectedSrc.Substring(0, 12)}...); launch registration rejects stale digests.");
                }
                if (!string.IsNullOrEmpty(man.EnvelopeSha256) && hasEnvelope)
                {
                    string envText = envelopeRawText ?? (envelopeDoc.ToPrettyJson() + "\n");
                    string expectedEnv = ComputeSha256HexUtf8(envText);
                    if (!string.Equals(man.EnvelopeSha256, expectedEnv, StringComparison.Ordinal))
                        AddTriadFinding(rep, "error", "ENVELOPE_SHA256_MISMATCH", string.Empty, $"Manifest envelope_sha256 differs from envelope SHA-256 ({expectedEnv.Substring(0, 12)}...); launch registration rejects stale digests.");
                }
            }

            if (hasEnvelope && hasManifest)
            {
                if (!string.IsNullOrEmpty(env.DeclaredClass) && !string.IsNullOrEmpty(man.DeclaredClass) && env.DeclaredClass != man.DeclaredClass)
                    AddTriadFinding(rep, "error", "TRIAD_CLASS_MISMATCH", string.Empty, $"Envelope declared_class ('{env.DeclaredClass}') disagrees with manifest ('{man.DeclaredClass}').");
                if (!string.IsNullOrEmpty(env.MindAbi) && !string.IsNullOrEmpty(man.MindAbi) && env.MindAbi != man.MindAbi)
                    AddTriadFinding(rep, "error", "TRIAD_ABI_MISMATCH", string.Empty, $"Envelope mind_abi ('{env.MindAbi}') disagrees with manifest ('{man.MindAbi}').");
            }

            rep.Score = Math.Max(0, 100 - rep.ErrorCount * 15 - rep.WarningCount * 5);
            return rep;
        }

        public static JsonNode SyncManifestToTriad(
            string scriptSource,
            JsonNode envelopeDoc,
            JsonNode manifestDoc,
            out int fixedCount,
            string envelopeRawText = null)
        {
            fixedCount = 0;
            if (manifestDoc == null || !manifestDoc.IsObject) return manifestDoc;
            var script = TacSimMindScriptModel.Analyze(scriptSource ?? string.Empty);
            var env = AnalyzeEnvelope(envelopeDoc);
            var man = AnalyzeDoctrineManifest(manifestDoc);
            var next = manifestDoc.Clone();

            if (script.Functions.Count > 0 && !SequenceEqual(man.Functions, script.Functions))
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < script.Functions.Count; i++) arr.Add(JsonNode.FromString(script.Functions[i]));
                next["functions"] = arr;
                fixedCount++;
            }
            if (!SequenceEqual(man.MemoryKeys, script.MemoryKeys))
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < script.MemoryKeys.Count; i++) arr.Add(JsonNode.FromString(script.MemoryKeys[i]));
                next["memory_keys"] = arr;
                fixedCount++;
            }
            if (script.ByteCount > 0 && man.SourceBytes != script.ByteCount)
            {
                next["source_bytes"] = JsonNode.FromLong(script.ByteCount);
                fixedCount++;
            }
            if (!string.IsNullOrEmpty(scriptSource) && (next.ContainsKey("source_sha256") || !string.IsNullOrEmpty(man.SourceSha256)))
            {
                string expectedSrc = ComputeSha256HexUtf8(scriptSource);
                if (!string.Equals(next.Str("source_sha256", string.Empty), expectedSrc, StringComparison.Ordinal))
                {
                    next["source_sha256"] = JsonNode.FromString(expectedSrc);
                    fixedCount++;
                }
            }
            if (envelopeDoc != null && envelopeDoc.IsObject)
            {
                if (next.ContainsKey("envelope_sha256") || !string.IsNullOrEmpty(man.EnvelopeSha256))
                {
                    string envText = envelopeRawText ?? (envelopeDoc.ToPrettyJson() + "\n");
                    string expectedEnv = ComputeSha256HexUtf8(envText);
                    if (!string.Equals(next.Str("envelope_sha256", string.Empty), expectedEnv, StringComparison.Ordinal))
                    {
                        next["envelope_sha256"] = JsonNode.FromString(expectedEnv);
                        fixedCount++;
                    }
                }
                if (!string.IsNullOrEmpty(env.DeclaredClass) && man.DeclaredClass != env.DeclaredClass)
                {
                    if (next.ContainsKey("declared_class") || !next.ContainsKey("core"))
                        next["declared_class"] = JsonNode.FromString(env.DeclaredClass);
                    else
                        next["core"] = JsonNode.FromString(env.DeclaredClass);
                    fixedCount++;
                }
                if (!string.IsNullOrEmpty(env.MindAbi) && !string.IsNullOrEmpty(man.MindAbi) && man.MindAbi != env.MindAbi)
                {
                    next["mind_abi"] = JsonNode.FromString(env.MindAbi);
                    fixedCount++;
                }
            }
            return fixedCount > 0 ? next : manifestDoc;
        }

        public static string FormatValue(StudioEnvelopeField field, JsonNode val)
        {
            if (val == null || val.IsNull) return "-";
            if (field.Kind == "toggle") return val.AsBool() ? "On" : "Off";
            if (field.Kind == "choice") return val.AsString();
            double num = val.AsDouble();
            double scaled = field.Scale > 1.0 ? Math.Round(num / field.Scale, 2, MidpointRounding.AwayFromZero) : num;
            string s = scaled.ToString("0.##", CultureInfo.InvariantCulture);
            return string.IsNullOrEmpty(field.Unit) ? s : $"{s} {field.Unit}";
        }

        private static int RepairBucket(
            JsonNode bucketNode,
            Dictionary<string, StudioEnvelopeField> fieldMap,
            List<StudioEnvelopeField> orderedFields)
        {
            int fixes = 0;
            var bucket = bucketNode != null ? bucketNode.AsObject() : null;
            if (bucket == null) return 0;
            foreach (var pKv in bucket)
            {
                var pMap = pKv.Value.AsObject();
                if (pMap == null) continue;
                var keys = new List<string>(pMap.Keys);
                for (int i = 0; i < keys.Count; i++)
                {
                    string key = keys[i];
                    if (!fieldMap.TryGetValue(key, out StudioEnvelopeField spec))
                    {
                        pMap.Remove(key);
                        fixes++;
                        continue;
                    }
                    var val = pMap[key];
                    if (spec.Kind == "slider")
                    {
                        double num = IsNumeric(val) ? val.AsDouble() : (spec.DefaultValue != null ? spec.DefaultValue.AsDouble() : spec.Min);
                        double clamped = Math.Max(spec.Min, Math.Min(spec.Max, num));
                        if (spec.Step > 0.0)
                            clamped = spec.Min + Math.Floor((clamped - spec.Min) / spec.Step + 0.5) * spec.Step;
                        clamped = Math.Max(spec.Min, Math.Min(spec.Max, clamped));
                        if (!IsNumeric(val) || Math.Abs(val.AsDouble() - clamped) > 1e-6)
                        {
                            pMap[key] = FromNumber(clamped);
                            fixes++;
                        }
                    }
                    else if (spec.Kind == "choice")
                    {
                        string s = val.Kind == JsonKind.String ? val.AsString() : string.Empty;
                        if (!spec.Choices.Contains(s))
                        {
                            pMap[key] = JsonNode.FromString(spec.DefaultValue != null ? spec.DefaultValue.AsString() : (spec.Choices.Count > 0 ? spec.Choices[0] : string.Empty));
                            fixes++;
                        }
                    }
                    else if (spec.Kind == "toggle" && val.Kind != JsonKind.Bool)
                    {
                        pMap[key] = JsonNode.FromBool(spec.DefaultValue != null && spec.DefaultValue.AsBool());
                        fixes++;
                    }
                }
                for (int fi = 0; fi < orderedFields.Count; fi++)
                {
                    var spec = orderedFields[fi];
                    if (pMap.ContainsKey(spec.Id)) continue;
                    pMap[spec.Id] = spec.DefaultValue != null && !spec.DefaultValue.IsNull
                        ? spec.DefaultValue.Clone()
                        : (spec.Kind == "toggle"
                            ? JsonNode.FromBool(false)
                            : spec.Kind == "choice"
                                ? JsonNode.FromString(spec.Choices.Count > 0 ? spec.Choices[0] : string.Empty)
                                : FromNumber(spec.Min));
                    fixes++;
                }
            }
            return fixes;
        }

        private static void CheckCaseCollisions(
            StudioMindEnvelopeReport report,
            string bucketName,
            Dictionary<string, JsonNode> bucket)
        {
            if (bucket == null) return;
            var lowerSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in bucket)
            {
                if (!lowerSeen.Add(kv.Key))
                    AddFinding(report, "error", "CASE_COLLISION_CARD_NAME", kv.Key, string.Empty, $"Duplicate {bucketName} name '{kv.Key}' collides case-insensitively with another card.");
            }
        }

        private static bool SequenceEqual(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            return true;
        }

        private static void AddTriadFinding(StudioDoctrineTriadReport rep, string severity, string code, string symbol, string msg)
        {
            rep.Findings.Add(new StudioDoctrineTriadFinding
            {
                Severity = severity,
                Code = code,
                Symbol = symbol,
                Message = msg,
            });
            if (severity == "error") rep.ErrorCount++;
            else rep.WarningCount++;
        }

        private static JsonNode FromNumber(double v) =>
            Math.Abs(v - Math.Round(v, MidpointRounding.AwayFromZero)) < 1e-6
                ? JsonNode.FromLong((long)Math.Round(v, MidpointRounding.AwayFromZero))
                : JsonNode.FromDouble(v);

        private static bool IsHex64(string s)
        {
            if (s == null || s.Length != 64) return false;
            for (int i = 0; i < 64; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }
            return true;
        }

        private static bool IsHex64CaseInsensitive(string s)
        {
            if (s == null || s.Length != 64) return false;
            for (int i = 0; i < 64; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
            }
            return true;
        }

        private static void AddFinding(StudioMindEnvelopeReport rep, string severity, string code, string preset, string fieldId, string msg)
        {
            rep.Findings.Add(new StudioEnvelopeFinding
            {
                Severity = severity,
                Code = code,
                Preset = preset,
                FieldId = fieldId,
                Message = msg,
            });
            if (severity == "error") rep.ErrorCount++;
            else rep.WarningCount++;
        }

        public static JsonNode GeneratePosturePreset(JsonNode doc, string posture, out string createdPresetName)
        {
            createdPresetName = string.Empty;
            if (doc == null || !doc.IsObject) return doc;
            string norm = string.IsNullOrWhiteSpace(posture) ? "balanced" : posture.Trim().ToLowerInvariant();
            if (norm != "aggressive" && norm != "defensive" && norm != "balanced") norm = "balanced";

            var report = AnalyzeEnvelope(doc);
            var next = doc.Clone();
            var presets = next["presets"].IsObject ? next["presets"].AsObject() : null;
            var profiles = next["profiles"].IsObject ? next["profiles"].AsObject() : null;
            int presetCount = presets != null ? presets.Count : 0;
            int profileCount = profiles != null ? profiles.Count : 0;
            int profileCap = MaxProfilesForClass(report.DeclaredClass);

            bool canAddPreset = presetCount < MaxEnvelopePresets;
            bool canAddProfile = profileCount > 0 && profileCount < profileCap;
            if (!canAddPreset && !canAddProfile) return doc;

            var lowerSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < report.PresetNames.Count; i++) lowerSeen.Add(report.PresetNames[i]);
            string name = norm;
            int suffix = 2;
            while (lowerSeen.Contains(name))
            {
                name = $"{norm}_{suffix}";
                suffix++;
            }

            double ratio = norm == "aggressive" ? 0.75 : norm == "defensive" ? 0.25 : 0.5;
            var values = JsonNode.NewObject();
            for (int i = 0; i < report.Fields.Count; i++)
            {
                var f = report.Fields[i];
                if (f.Kind == "slider")
                {
                    double step = f.Step > 0.0 ? f.Step : 1.0;
                    double raw = f.Min + (f.Max - f.Min) * ratio;
                    double k = Math.Round((raw - f.Min) / step, MidpointRounding.AwayFromZero);
                    double snapped = f.Min + k * step;
                    while (snapped > f.Max && snapped - step >= f.Min) snapped -= step;
                    snapped = Math.Max(f.Min, Math.Min(f.Max, snapped));
                    snapped = Math.Round(snapped, 6, MidpointRounding.AwayFromZero);
                    values[f.Id] = FromNumber(snapped);
                }
                else if (f.Kind == "choice")
                {
                    string picked;
                    if (f.Choices.Count == 0)
                        picked = f.DefaultValue != null ? f.DefaultValue.AsString(string.Empty) : string.Empty;
                    else if (norm == "aggressive")
                        picked = f.Choices[f.Choices.Count - 1];
                    else if (norm == "defensive")
                        picked = f.Choices[0];
                    else
                        picked = f.Choices[(f.Choices.Count - 1) / 2];
                    values[f.Id] = JsonNode.FromString(picked);
                }
                else
                {
                    bool b = norm == "aggressive" ? true : norm == "defensive" ? false : (f.DefaultValue != null && f.DefaultValue.AsBool());
                    values[f.Id] = JsonNode.FromBool(b);
                }
            }

            if (canAddPreset && (presetCount > 0 || profileCount == 0 || !canAddProfile))
            {
                if (!next["presets"].IsObject) next["presets"] = JsonNode.NewObject();
                next["presets"][name] = values.Clone();
            }
            if (canAddProfile)
            {
                if (!next["profiles"].IsObject) next["profiles"] = JsonNode.NewObject();
                next["profiles"][name] = values.Clone();
            }
            createdPresetName = name;
            return next;
        }

        public static JsonNode ApplyDoctrineManifestClassPreset(JsonNode doc, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(presetId)) return doc;
            string cls, defaultRole;
            long opsCeiling;
            string[] starterFns, starterMem;
            (string name, string behavior)[] starterProfiles;

            switch (presetId.Trim())
            {
                case "class_1_doctrine":
                    cls = "I"; opsCeiling = 1500; defaultRole = "picket";
                    starterFns = new[] { "think", "hold_lane" };
                    starterMem = new[] { "phase", "target_id" };
                    starterProfiles = new[]
                    {
                        ("patrol", "Hold sector and warn intruders"),
                        ("withdraw", "Break contact at threshold"),
                    };
                    break;
                case "class_2_line":
                    cls = "II"; opsCeiling = 3000; defaultRole = "line_combat";
                    starterFns = new[] { "think", "pick_target", "flank_step", "manage_heat" };
                    starterMem = new[] { "phase", "target_id", "flank_dir", "heat_guard" };
                    starterProfiles = new[]
                    {
                        ("advance", "Close to effective range"),
                        ("hold", "Hold hull-down firing line"),
                        ("withdraw", "Fall back when armor drops"),
                    };
                    break;
                case "class_3_command":
                    cls = "III"; opsCeiling = 4500; defaultRole = "command_lance";
                    starterFns = new[] { "think", "pick_target", "assign_lance", "coordinate_focus", "manage_heat", "ew_counter" };
                    starterMem = new[] { "phase", "target_id", "lance_focus", "flank_dir", "ew_mode", "heat_guard" };
                    starterProfiles = new[]
                    {
                        ("assault", "Focus-fire breakthrough with lance"),
                        ("screen", "Escort high-value carrier hulls"),
                        ("flank", "Envelop exposed rear arcs"),
                        ("withdraw", "Coordinated fighting withdrawal"),
                    };
                    break;
                default:
                    return doc;
            }

            var next = doc.Clone();
            if (next.ContainsKey("declared_class"))
                next["declared_class"] = JsonNode.FromString(cls);
            else if (next.ContainsKey("core"))
                next["core"] = JsonNode.FromString(cls);
            else if (next.ContainsKey("rated_class"))
                next["rated_class"] = JsonNode.FromString(cls);
            else
                next["declared_class"] = JsonNode.FromString(cls);

            if (next.ContainsKey("ops_ceiling") || !next.ContainsKey("limits"))
                next["ops_ceiling"] = JsonNode.FromLong(opsCeiling);
            else
            {
                if (!next["limits"].IsObject) next["limits"] = JsonNode.NewObject();
                next["limits"]["ops"] = JsonNode.FromLong(opsCeiling);
            }

            if (string.IsNullOrWhiteSpace(next.Str("role", string.Empty)))
                next["role"] = JsonNode.FromString(defaultRole);

            var dedupFns = new List<string>();
            var fnSeen = new HashSet<string>(StringComparer.Ordinal);
            var rawFns = next["functions"].AsArray();
            if (rawFns != null)
            {
                for (int i = 0; i < rawFns.Count; i++)
                {
                    if (rawFns[i].Kind == JsonKind.String)
                    {
                        string s = rawFns[i].AsString();
                        if (!string.IsNullOrWhiteSpace(s) && fnSeen.Add(s)) dedupFns.Add(s);
                    }
                }
            }
            var outFns = JsonNode.NewArray();
            if (dedupFns.Count == 0)
            {
                for (int i = 0; i < starterFns.Length; i++) outFns.Add(JsonNode.FromString(starterFns[i]));
            }
            else
            {
                if (!fnSeen.Contains("think")) dedupFns.Insert(0, "think");
                int capFn = Math.Min(32, dedupFns.Count);
                for (int i = 0; i < capFn; i++) outFns.Add(JsonNode.FromString(dedupFns[i]));
            }
            next["functions"] = outFns;

            int memCap = MaxMemoryKeysForClass(cls);
            var dedupMem = new List<string>();
            var memSeen = new HashSet<string>(StringComparer.Ordinal);
            var rawMem = next["memory_keys"].AsArray();
            if (rawMem != null)
            {
                for (int i = 0; i < rawMem.Count; i++)
                {
                    if (rawMem[i].Kind == JsonKind.String)
                    {
                        string k = rawMem[i].AsString();
                        if (k.Length > 0 && k.Length <= 24 && memSeen.Add(k)) dedupMem.Add(k);
                    }
                }
            }
            var outMem = JsonNode.NewArray();
            if (dedupMem.Count == 0)
            {
                for (int i = 0; i < starterMem.Length; i++) outMem.Add(JsonNode.FromString(starterMem[i]));
            }
            else
            {
                int takeMem = Math.Min(memCap, dedupMem.Count);
                for (int i = 0; i < takeMem; i++) outMem.Add(JsonNode.FromString(dedupMem[i]));
            }
            next["memory_keys"] = outMem;

            var rawRoles = next["roles"].AsArray();
            if (rawRoles == null || rawRoles.Count == 0)
            {
                int profCap = MaxProfilesForClass(cls);
                var rawProf = next["profiles"].AsArray();
                var outProf = JsonNode.NewArray();
                if (rawProf == null || rawProf.Count == 0)
                {
                    for (int i = 0; i < starterProfiles.Length; i++)
                    {
                        var p = JsonNode.NewObject();
                        p["name"] = JsonNode.FromString(starterProfiles[i].name);
                        p["behavior"] = JsonNode.FromString(starterProfiles[i].behavior);
                        outProf.Add(p);
                    }
                }
                else
                {
                    int takeProf = Math.Min(profCap, rawProf.Count);
                    for (int i = 0; i < takeProf; i++) outProf.Add(rawProf[i].Clone());
                }
                next["profiles"] = outProf;
            }

            string srcSha = next.Str("source_sha256", string.Empty);
            if (!string.IsNullOrEmpty(srcSha) && IsHex64CaseInsensitive(srcSha))
                next["source_sha256"] = JsonNode.FromString(srcSha.ToLowerInvariant());
            string envSha = next.Str("envelope_sha256", string.Empty);
            if (!string.IsNullOrEmpty(envSha) && IsHex64CaseInsensitive(envSha))
                next["envelope_sha256"] = JsonNode.FromString(envSha.ToLowerInvariant());

            return next;
        }
    }
}
