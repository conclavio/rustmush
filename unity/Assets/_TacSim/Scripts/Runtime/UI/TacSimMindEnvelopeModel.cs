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

            long ops = doc["ops_ceiling"] != null && doc["ops_ceiling"].IsNumber
                ? doc["ops_ceiling"].AsLong(1500L)
                : (doc["limits"] != null && doc["limits"].IsObject && doc["limits"]["ops"] != null && doc["limits"]["ops"].IsNumber
                    ? doc["limits"]["ops"].AsLong(1500L)
                    : 1500L);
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

        // =========================================================================
        // Unified Mind Suite Readiness Scorecard & 1-Click 3-Format Hygiene Healer
        // (`mind_script`, `mind_envelope`, `mind_manifest`) (PR 210 / Engine #92)
        // =========================================================================

        public sealed class StudioMindSuiteReadinessFinding
        {
            public bool IsError;
            public string Code = string.Empty;
            public string Subject = string.Empty;
            public bool AutoFixable;
            public string Message = string.Empty;
        }

        public sealed class StudioMindSuiteTriadContext
        {
            public string ScriptSource = string.Empty;
            public JsonNode EnvelopeDoc;
            public string EnvelopeRawText;
        }

        public sealed class StudioMindSuiteReadinessReport
        {
            public string SuiteKind = "unknown";
            public string DeclaredClass = string.Empty;
            public string RecommendedClass = string.Empty;
            public int ItemCount;
            public int PresetCount;
            public int SandboxErrorCount;
            public int HygieneWarningCount;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ManualActionCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioMindSuiteReadinessFinding> Findings = new List<StudioMindSuiteReadinessFinding>();
        }

        public sealed class StudioMindSuiteHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int RepairedSchemaFields;
            public int RepairedPresetValues;
            public int PrunedOrTrimmedItems;
            public int SynthesizedItems;
            public int SyncedTriadFields;
            public int TotalActions;
            public StudioMindSuiteReadinessReport BeforeReadiness;
            public StudioMindSuiteReadinessReport AfterReadiness;
        }

        private static bool IsValidMindClass(string cls)
        {
            return cls == "0" || cls == "I" || cls == "II" || cls == "III";
        }

        private static string ComputeMindSuiteGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static long ClassOpsCap(string declaredClass)
        {
            if (declaredClass == "III") return 4500L;
            if (declaredClass == "II") return 3000L;
            return 1500L;
        }

        public static StudioMindSuiteReadinessReport AnalyzeMindSuiteReadiness(
            JsonNode doc,
            string suiteKind,
            StudioMindSuiteTriadContext triad = null)
        {
            string kind = string.IsNullOrEmpty(suiteKind) ? "unknown" : suiteKind;
            var res = new StudioMindSuiteReadinessReport { SuiteKind = kind };
            int penalty = 0;

            void Push(bool isError, string code, string subject, bool autoFixable, string message, int pts)
            {
                res.Findings.Add(new StudioMindSuiteReadinessFinding
                {
                    IsError = isError,
                    Code = code,
                    Subject = subject ?? string.Empty,
                    AutoFixable = autoFixable,
                    Message = message,
                });
                penalty += pts;
            }

            if (kind == "mind_script")
            {
                string source = doc != null && doc.IsObject ? doc.Str("source", string.Empty) : string.Empty;
                var analysis = TacSimMindScriptModel.Analyze(source);
                var cg = TacSimMindScriptModel.AuditCallGraph(source);
                res.RecommendedClass = analysis.RecommendedClass;
                res.ItemCount = analysis.Functions.Count;

                bool hasUnclosed = false;
                bool hasUnbounded = false;
                for (int i = 0; i < analysis.Warnings.Count; i++)
                {
                    if (analysis.Warnings[i].StartsWith("Unclosed /*", StringComparison.Ordinal)) hasUnclosed = true;
                    if (analysis.Warnings[i].StartsWith("Unbounded", StringComparison.Ordinal)) hasUnbounded = true;
                }
                if (hasUnclosed)
                    Push(true, "UNCLOSED_BLOCK_COMMENT", "source", true, "Unclosed /* block comment prevents Rhai compilation.", 25);
                if (!analysis.HasThinkFn)
                    Push(true, "MISSING_THINK_ENTRYPOINT", "think", true, "Missing required `fn think(v, c)` entry point.", 30);
                if (hasUnbounded)
                    Push(false, "UNBOUNDED_LOOP", "source", false, "Unbounded `loop {}` detected; prefer bounded `for` loops.", 10);
                if (analysis.ForbiddenSymbols.Count > 0)
                    Push(true, "FORBIDDEN_SANDBOX_SYMBOL", analysis.ForbiddenSymbols[0], false, $"Sandbox-disabled symbol(s): {string.Join(", ", analysis.ForbiddenSymbols)}.", 25);
                if (analysis.UnknownCalls.Count > 0)
                    Push(true, "UNKNOWN_HOST_CALL", analysis.UnknownCalls[0], false, $"Unknown host function call(s): {string.Join(", ", analysis.UnknownCalls)}.", 18);
                if (analysis.Functions.Count > TacSimMindScriptModel.MaxSandboxFunctions)
                    Push(true, "TOO_MANY_FUNCTIONS", "functions", false, $"Script defines {analysis.Functions.Count} functions (limit {TacSimMindScriptModel.MaxSandboxFunctions}).", 18);

                var longKeys = new List<string>();
                for (int i = 0; i < analysis.MemoryKeys.Count; i++)
                {
                    if (analysis.MemoryKeys[i].Length > TacSimMindScriptModel.MaxSandboxMemoryKeyChars)
                        longKeys.Add(analysis.MemoryKeys[i]);
                }
                if (longKeys.Count > 0)
                    Push(true, "MEMORY_KEY_TOO_LONG", longKeys[0], false, $"Memory key(s) exceed {TacSimMindScriptModel.MaxSandboxMemoryKeyChars} chars: {string.Join(", ", longKeys)}.", 16);
                if (analysis.MemoryKeys.Count > TacSimMindScriptModel.MaxSandboxMemoryKeysClassIII)
                    Push(true, "TOO_MANY_MEMORY_KEYS", "memory_keys", false, $"Script writes {analysis.MemoryKeys.Count} memory keys (Class III cap {TacSimMindScriptModel.MaxSandboxMemoryKeysClassIII}).", 18);
                if (analysis.EstimatedOps > 4500)
                    Push(false, "OPS_EXCEEDS_CLASS_III", "think", false, $"Static worst-case estimate ({analysis.EstimatedOps} ops/think) exceeds Class III ceiling (4,500 ops).", 6);
                if (analysis.ApiCalls.Count == 0 && !string.IsNullOrWhiteSpace(source) && analysis.HasThinkFn)
                    Push(false, "NO_TACTICAL_API_CALLS", "think", false, "No tactical host calls detected in script.", 8);
                if (cg.HasRecursion)
                    Push(true, "RECURSIVE_CALL_CYCLE", "think", false, "Recursive function call cycle detected in mind call graph.", 20);
                if (cg.ReachableFunctions.Contains("think"))
                {
                    for (int i = 0; i < cg.DeadFunctions.Count; i++)
                    {
                        string deadFn = cg.DeadFunctions[i];
                        Push(false, "DEAD_FUNCTION", deadFn, true, $"Helper function `{deadFn}()` is unreachable from `think()`.", 8);
                    }
                }
            }
            else if (kind == "mind_envelope")
            {
                var env = AnalyzeEnvelope(doc);
                res.DeclaredClass = env.DeclaredClass;
                res.RecommendedClass = IsValidMindClass(env.DeclaredClass) ? env.DeclaredClass : "II";
                res.ItemCount = env.Fields.Count;
                res.PresetCount = env.PresetNames.Count;

                for (int i = 0; i < env.Findings.Count; i++)
                {
                    var f = env.Findings[i];
                    bool isErr = string.Equals(f.Severity, "error", StringComparison.Ordinal);
                    string subj = !string.IsNullOrEmpty(f.FieldId) ? f.FieldId : (!string.IsNullOrEmpty(f.Preset) ? f.Preset : "schema");
                    Push(isErr, f.Code, subj, true, f.Message, isErr ? 15 : 5);
                }
                if (env.Fields.Count > 0 && env.PresetNames.Count == 0)
                    Push(false, "EMPTY_ENVELOPE_PRESETS", "presets", true, "Mind envelope declares controls but has no presets or profiles authored.", 10);
            }
            else if (kind == "mind_manifest")
            {
                var man = AnalyzeDoctrineManifest(doc);
                res.DeclaredClass = man.DeclaredClass;
                res.RecommendedClass = IsValidMindClass(man.DeclaredClass) ? man.DeclaredClass : "I";
                res.ItemCount = man.Functions.Count + man.ProfileCount;
                res.PresetCount = man.ProfileCount;

                string rawName = doc != null && doc.IsObject ? doc.Str("name", string.Empty) : string.Empty;
                if (string.IsNullOrWhiteSpace(rawName))
                    Push(true, "MISSING_MANIFEST_NAME", "name", true, "Doctrine manifest is missing a non-empty name.", 15);
                if (!IsValidMindClass(man.DeclaredClass))
                    Push(true, "INVALID_DECLARED_CLASS", "declared_class", true, $"Declared class '{man.DeclaredClass}' must be 0, I, II, or III.", 18);

                bool hasScriptSrc = triad != null && !string.IsNullOrEmpty(triad.ScriptSource);
                bool hasEnvDoc = triad != null && triad.EnvelopeDoc != null && triad.EnvelopeDoc.IsObject;
                if (man.IsHouseOrAcceptance && !man.SourceShaValid)
                    Push(true, "INVALID_SOURCE_SHA256", "source_sha256", IsHex64CaseInsensitive(man.SourceSha256) || hasScriptSrc, "source_sha256 must be 64 lowercase hex characters.", 20);
                if (!string.IsNullOrEmpty(man.EnvelopeSha256) && !man.EnvelopeShaValid)
                    Push(true, "INVALID_ENVELOPE_SHA256", "envelope_sha256", IsHex64CaseInsensitive(man.EnvelopeSha256) || hasEnvDoc, "envelope_sha256 must be 64 lowercase hex characters.", 20);

                long cap = ClassOpsCap(man.DeclaredClass);
                if (man.OpsCeiling > cap || man.OpsCeiling < 250L)
                    Push(true, "OPS_CEILING_OUT_OF_CLASS_CAP", "ops_ceiling", true, $"Ops ceiling ({man.OpsCeiling}) must lie within 250..={cap} for Class {man.DeclaredClass}.", 16);
                if (man.IsHouseOrAcceptance && !man.Functions.Contains("think"))
                    Push(true, "MISSING_MANIFEST_THINK", "functions", true, "Declared functions list is missing entrypoint 'think'.", 18);
                if (man.Functions.Count > TacSimMindScriptModel.MaxSandboxFunctions)
                    Push(true, "TOO_MANY_MANIFEST_FUNCTIONS", "functions", true, $"Declared functions ({man.Functions.Count}) exceed D-UM-25 limit ({TacSimMindScriptModel.MaxSandboxFunctions}).", 16);
                if (new HashSet<string>(man.Functions, StringComparer.Ordinal).Count != man.Functions.Count)
                    Push(false, "DUPLICATE_MANIFEST_FUNCTIONS", "functions", true, "Declared functions list contains duplicate entries.", 8);

                int memCap = MaxMemoryKeysForClass(man.DeclaredClass);
                if (man.MemoryKeys.Count > memCap)
                    Push(true, "TOO_MANY_MANIFEST_MEMORY_KEYS", "memory_keys", true, $"Declared memory_keys ({man.MemoryKeys.Count}) exceed Class {man.DeclaredClass} cap ({memCap}).", 16);
                bool hasBadMem = false;
                for (int i = 0; i < man.MemoryKeys.Count; i++)
                {
                    if (man.MemoryKeys[i].Length == 0 || man.MemoryKeys[i].Length > TacSimMindScriptModel.MaxSandboxMemoryKeyChars)
                    {
                        hasBadMem = true;
                        break;
                    }
                }
                if (hasBadMem)
                    Push(true, "INVALID_MANIFEST_MEMORY_KEY", "memory_keys", true, "Declared memory_keys contain empty or >24-char key(s).", 16);
                if (new HashSet<string>(man.MemoryKeys, StringComparer.Ordinal).Count != man.MemoryKeys.Count)
                    Push(false, "DUPLICATE_MANIFEST_MEMORY_KEYS", "memory_keys", true, "Declared memory_keys list contains duplicate entries.", 8);

                if (hasScriptSrc || hasEnvDoc)
                {
                    var triadRep = AuditDoctrineTriad(
                        triad != null ? triad.ScriptSource : string.Empty,
                        triad?.EnvelopeDoc,
                        doc,
                        triad?.EnvelopeRawText);
                    for (int i = 0; i < triadRep.Findings.Count; i++)
                    {
                        var tf = triadRep.Findings[i];
                        if (tf.Code == "UNDECLARED_CARD_PARAM" || tf.Code == "UNUSED_ENVELOPE_FIELD") continue;
                        if (tf.Code == "SOURCE_SHA256_MISMATCH" && !man.SourceShaValid) continue;
                        if (tf.Code == "ENVELOPE_SHA256_MISMATCH" && !man.EnvelopeShaValid) continue;
                        bool isErr = string.Equals(tf.Severity, "error", StringComparison.Ordinal);
                        Push(isErr, tf.Code, !string.IsNullOrEmpty(tf.Symbol) ? tf.Symbol : "manifest", true, tf.Message, isErr ? 15 : 5);
                    }
                }
            }

            int errs = 0;
            int autoFix = 0;
            for (int i = 0; i < res.Findings.Count; i++)
            {
                if (res.Findings[i].IsError) errs++;
                if (res.Findings[i].AutoFixable) autoFix++;
            }
            res.TotalErrors = errs;
            res.TotalWarnings = res.Findings.Count - errs;
            res.SandboxErrorCount = errs;
            res.HygieneWarningCount = res.TotalWarnings;
            res.AutoFixableCount = autoFix;
            res.ManualActionCount = res.Findings.Count - autoFix;
            res.ReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            res.Grade = ComputeMindSuiteGrade(res.ReadinessScore);
            res.ReadyForRelease = errs == 0 && res.ReadinessScore >= 85;
            return res;
        }

        public static StudioMindSuiteHealResult HealMindSuite(
            JsonNode doc,
            string suiteKind,
            StudioMindSuiteTriadContext triad = null)
        {
            string kind = string.IsNullOrEmpty(suiteKind) ? "unknown" : suiteKind;
            var before = AnalyzeMindSuiteReadiness(doc, kind, triad);
            if (before.AutoFixableCount == 0 || kind == "unknown")
            {
                return new StudioMindSuiteHealResult
                {
                    Doc = doc != null ? doc.Clone() : JsonNode.NewObject(),
                    Changed = false,
                    BeforeReadiness = before,
                    AfterReadiness = before,
                };
            }

            var workingDoc = (doc != null && doc.IsObject) ? doc.Clone() : JsonNode.NewObject();
            int repairedSchemaFields = 0;
            int repairedPresetValues = 0;
            int prunedOrTrimmedItems = 0;
            int synthesizedItems = 0;
            int syncedTriadFields = 0;

            if (kind == "mind_script")
            {
                string src = workingDoc.Str("source", string.Empty);
                var analysis = TacSimMindScriptModel.Analyze(src);

                bool hasUnclosed = false;
                for (int i = 0; i < analysis.Warnings.Count; i++)
                    if (analysis.Warnings[i].StartsWith("Unclosed /*", StringComparison.Ordinal)) hasUnclosed = true;
                if (hasUnclosed)
                {
                    src = src.EndsWith("\n", StringComparison.Ordinal) ? src + "*/\n" : src + "\n*/\n";
                    repairedSchemaFields++;
                    analysis = TacSimMindScriptModel.Analyze(src);
                }
                if (!analysis.HasThinkFn)
                {
                    if (string.IsNullOrWhiteSpace(src))
                    {
                        src = TacSimMindScriptModel.BuildStarterTemplate("picket");
                    }
                    else
                    {
                        string sep = src.EndsWith("\n", StringComparison.Ordinal) ? "\n" : "\n\n";
                        src = src + sep + "fn think(v, c) {\n    hold();\n    trace(\"standby\");\n}\n";
                    }
                    synthesizedItems++;
                }
                var cg = TacSimMindScriptModel.AuditCallGraph(src);
                if (cg.DeadFunctions.Count > 0 && cg.ReachableFunctions.Contains("think"))
                {
                    string prunedSrc = TacSimMindScriptModel.PruneDeadFunctions(src, out var prunedFns, out _);
                    if (prunedFns.Count > 0)
                    {
                        src = prunedSrc;
                        prunedOrTrimmedItems += prunedFns.Count;
                    }
                }
                workingDoc["source"] = JsonNode.FromString(src);
            }
            else if (kind == "mind_envelope")
            {
                if (workingDoc.ContainsKey("declared_class") && workingDoc["declared_class"].Kind == JsonKind.String)
                {
                    string rawCls = workingDoc.Str("declared_class", "II");
                    if (!IsValidMindClass(rawCls))
                    {
                        workingDoc["declared_class"] = JsonNode.FromString("II");
                        repairedSchemaFields++;
                    }
                }
                string effectiveClass = workingDoc["declared_class"].Kind == JsonKind.String
                    ? workingDoc.Str("declared_class", "II")
                    : "II";

                if (workingDoc["schema"].IsObject && workingDoc["schema"]["sections"].IsArray)
                {
                    var rawSections = workingDoc["schema"]["sections"].AsArray();
                    if (rawSections.Count > MaxEnvelopeSections)
                    {
                        prunedOrTrimmedItems += rawSections.Count - MaxEnvelopeSections;
                        var trimmedSec = JsonNode.NewArray();
                        for (int i = 0; i < MaxEnvelopeSections; i++) trimmedSec.Add(rawSections[i].Clone());
                        workingDoc["schema"]["sections"] = trimmedSec;
                        rawSections = workingDoc["schema"]["sections"].AsArray();
                    }

                    var seenSections = new HashSet<string>(StringComparer.Ordinal);
                    var seenFields = new HashSet<string>(StringComparer.Ordinal);
                    int totalFields = 0;

                    for (int si = 0; si < rawSections.Count; si++)
                    {
                        var so = rawSections[si];
                        if (!so.IsObject) continue;
                        string rawSecId = so.Str("id", string.Empty);
                        string baseSecId = !string.IsNullOrWhiteSpace(rawSecId) ? rawSecId : $"sec_{si}";
                        if (!seenSections.Add(baseSecId))
                        {
                            int n = 2;
                            while (!seenSections.Add($"{baseSecId}_{n}")) n++;
                            so["id"] = JsonNode.FromString($"{baseSecId}_{n}");
                            repairedSchemaFields++;
                        }

                        var rawFields = so["fields"].AsArray();
                        if (rawFields != null)
                        {
                            var keptFields = JsonNode.NewArray();
                            for (int fi = 0; fi < rawFields.Count; fi++)
                            {
                                var fo = rawFields[fi];
                                if (!fo.IsObject) continue;
                                string rawFid = fo.Str("id", string.Empty);
                                if (string.IsNullOrEmpty(rawFid)) continue;
                                if (totalFields >= MaxEnvelopeFields)
                                {
                                    prunedOrTrimmedItems++;
                                    continue;
                                }
                                totalFields++;
                                if (!seenFields.Add(rawFid))
                                {
                                    int n = 2;
                                    while (!seenFields.Add($"{rawFid}_{n}")) n++;
                                    fo["id"] = JsonNode.FromString($"{rawFid}_{n}");
                                    repairedSchemaFields++;
                                }
                                if (fo["widget"].IsObject)
                                {
                                    var w = fo["widget"];
                                    string wKind = w.Str("kind", "slider");
                                    if (wKind == "choice")
                                    {
                                        var choicesList = new List<string>();
                                        if (w["choices"].IsArray)
                                        {
                                            var cArr = w["choices"].AsArray();
                                            for (int ci = 0; ci < cArr.Count; ci++)
                                            {
                                                string s = cArr[ci].AsString();
                                                if (!string.IsNullOrEmpty(s)) choicesList.Add(s);
                                            }
                                        }
                                        if (choicesList.Count == 0)
                                        {
                                            var seeded = JsonNode.NewArray();
                                            seeded.Add(JsonNode.FromString("default"));
                                            seeded.Add(JsonNode.FromString("alt"));
                                            w["choices"] = seeded;
                                            w["default"] = JsonNode.FromString("default");
                                            synthesizedItems++;
                                        }
                                        else if (choicesList.Count > MaxChoiceOptions)
                                        {
                                            prunedOrTrimmedItems += choicesList.Count - MaxChoiceOptions;
                                            var trimmedCh = JsonNode.NewArray();
                                            for (int ci = 0; ci < MaxChoiceOptions; ci++) trimmedCh.Add(JsonNode.FromString(choicesList[ci]));
                                            w["choices"] = trimmedCh;
                                        }
                                    }
                                    else if (wKind == "slider")
                                    {
                                        double min = w.Double("min", 0.0);
                                        double max = w.Double("max", 100.0);
                                        double step = w.Double("step", 1.0);
                                        if (min <= max && step > 0.0 && IsOffStep(max, min, step) && (max - min) < step)
                                        {
                                            w["max"] = FromNumber(min + step);
                                            repairedSchemaFields++;
                                        }
                                    }
                                }
                                keptFields.Add(fo.Clone());
                            }
                            so["fields"] = keptFields;
                        }
                    }
                }

                void CleanBucket(string bucketKey, int cap)
                {
                    var rawBucket = workingDoc[bucketKey].AsObject();
                    if (rawBucket == null) return;
                    var nextBucket = JsonNode.NewObject();
                    var lowerSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    int count = 0;
                    bool changedBucket = false;
                    foreach (var kv in rawBucket)
                    {
                        if (!lowerSeen.Add(kv.Key))
                        {
                            repairedPresetValues++;
                            changedBucket = true;
                            continue;
                        }
                        if (count >= cap)
                        {
                            prunedOrTrimmedItems++;
                            changedBucket = true;
                            continue;
                        }
                        nextBucket[kv.Key] = kv.Value.Clone();
                        count++;
                    }
                    if (changedBucket)
                        workingDoc[bucketKey] = nextBucket;
                }
                CleanBucket("presets", MaxEnvelopePresets);
                CleanBucket("profiles", MaxProfilesForClass(effectiveClass));

                workingDoc = ClampAndSyncPresets(workingDoc, out int clampFixes);
                repairedPresetValues += clampFixes;

                var midEnv = AnalyzeEnvelope(workingDoc);
                if (midEnv.Fields.Count > 0 && midEnv.PresetNames.Count == 0)
                {
                    workingDoc = AddPreset(workingDoc, "Standard");
                    synthesizedItems++;
                }
            }
            else if (kind == "mind_manifest")
            {
                if (string.IsNullOrWhiteSpace(workingDoc.Str("name", string.Empty)))
                {
                    workingDoc["name"] = JsonNode.FromString("Unnamed Doctrine");
                    repairedSchemaFields++;
                }
                var initMan = AnalyzeDoctrineManifest(workingDoc);
                if (!IsValidMindClass(initMan.DeclaredClass))
                {
                    if (workingDoc.ContainsKey("declared_class")) workingDoc["declared_class"] = JsonNode.FromString("I");
                    else if (workingDoc.ContainsKey("core")) workingDoc["core"] = JsonNode.FromString("I");
                    else if (workingDoc.ContainsKey("rated_class")) workingDoc["rated_class"] = JsonNode.FromString("I");
                    else workingDoc["declared_class"] = JsonNode.FromString("I");
                    repairedSchemaFields++;
                }

                workingDoc = RepairDoctrineManifest(workingDoc, out int repFixes);
                repairedSchemaFields += repFixes;

                var curMan = AnalyzeDoctrineManifest(workingDoc);
                if (workingDoc["functions"].IsArray && curMan.Functions.Count > TacSimMindScriptModel.MaxSandboxFunctions)
                {
                    bool hasThink = curMan.Functions.Contains("think");
                    var trimmed = JsonNode.NewArray();
                    if (hasThink)
                    {
                        int added = 0;
                        for (int i = 0; i < curMan.Functions.Count && added < TacSimMindScriptModel.MaxSandboxFunctions - 1; i++)
                        {
                            if (curMan.Functions[i] == "think") continue;
                            trimmed.Add(JsonNode.FromString(curMan.Functions[i]));
                            added++;
                        }
                        trimmed.Add(JsonNode.FromString("think"));
                    }
                    else
                    {
                        for (int i = 0; i < TacSimMindScriptModel.MaxSandboxFunctions; i++)
                            trimmed.Add(JsonNode.FromString(curMan.Functions[i]));
                    }
                    prunedOrTrimmedItems += curMan.Functions.Count - trimmed.Count;
                    workingDoc["functions"] = trimmed;
                }

                if (workingDoc["memory_keys"].IsArray)
                {
                    int memCap = MaxMemoryKeysForClass(curMan.DeclaredClass);
                    var validMem = new List<string>();
                    for (int i = 0; i < curMan.MemoryKeys.Count; i++)
                    {
                        string mk = curMan.MemoryKeys[i];
                        if (mk.Length > 0 && mk.Length <= TacSimMindScriptModel.MaxSandboxMemoryKeyChars)
                            validMem.Add(mk);
                    }
                    int take = Math.Min(memCap, validMem.Count);
                    if (take != curMan.MemoryKeys.Count)
                    {
                        var outMem = JsonNode.NewArray();
                        for (int i = 0; i < take; i++) outMem.Add(JsonNode.FromString(validMem[i]));
                        prunedOrTrimmedItems += curMan.MemoryKeys.Count - take;
                        workingDoc["memory_keys"] = outMem;
                    }
                }

                bool hasScriptSrc = triad != null && !string.IsNullOrEmpty(triad.ScriptSource);
                bool hasEnvDoc = triad != null && triad.EnvelopeDoc != null && triad.EnvelopeDoc.IsObject;
                if (hasScriptSrc || hasEnvDoc)
                {
                    workingDoc = SyncManifestToTriad(
                        triad != null ? triad.ScriptSource : string.Empty,
                        triad?.EnvelopeDoc,
                        workingDoc,
                        out int synced,
                        triad?.EnvelopeRawText);
                    if (synced > 0)
                    {
                        syncedTriadFields += synced;
                        workingDoc = RepairDoctrineManifest(workingDoc, out int postFixes);
                        repairedSchemaFields += postFixes;
                    }
                }
            }

            var after = AnalyzeMindSuiteReadiness(workingDoc, kind, triad);
            int totalActions =
                repairedSchemaFields +
                repairedPresetValues +
                prunedOrTrimmedItems +
                synthesizedItems +
                syncedTriadFields;
            return new StudioMindSuiteHealResult
            {
                Doc = workingDoc,
                Changed = totalActions > 0,
                RepairedSchemaFields = repairedSchemaFields,
                RepairedPresetValues = repairedPresetValues,
                PrunedOrTrimmedItems = prunedOrTrimmedItems,
                SynthesizedItems = synthesizedItems,
                SyncedTriadFields = syncedTriadFields,
                TotalActions = totalActions,
                BeforeReadiness = before,
                AfterReadiness = after,
            };
        }

        // =========================================================================
        // Fleet-Wide Mind Doctrine Suite Compatibility & ABI Coverage Matrix (PR 260 / Engine #142)
        // =========================================================================

        public const string CanonicalMindAbi = "rhai=1.26.0;api=10;stock=3";

        public sealed class StudioMindDoctrineBundleInput
        {
            public string Id = string.Empty;
            public JsonNode ManifestDoc;
            public JsonNode EnvelopeDoc;
            public string EnvelopeRawText;
            public string ScriptSource;
        }

        public sealed class StudioMindDoctrineFleetRow
        {
            public string Id = string.Empty;
            public string Name = string.Empty;
            public string ContentId = string.Empty;
            public string DeclaredClass = "I";
            public long OpsCeiling = 1500;
            public string MindAbi = string.Empty;
            public bool AbiAligned = true;
            public bool HasManifest;
            public bool HasEnvelope;
            public bool HasScript;
            public bool TriadComplete;
            public int PresetCount;
            public int ReadinessScore;
            public string ReadinessGrade = "F";
            public int ErrorCount;
            public int WarningCount;
            public bool ReadyForFleet;
        }

        public sealed class StudioMindFleetClassCoverageRow
        {
            public string CoreClass = "I";
            public int OpsCap = 1500;
            public int Count;
            public bool Covered;
        }

        public sealed class StudioMindFleetFinding
        {
            public string Severity = "warning";
            public string Code = string.Empty;
            public string DoctrineId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioMindDoctrineFleetMatrixReport
        {
            public string CanonicalAbi = CanonicalMindAbi;
            public int TotalDoctrines;
            public int CompleteTriadCount;
            public int AbiAlignedCount;
            public int AbiDriftedCount;
            public int ReadyDoctrineCount;
            public int CoveredClassCount;
            public readonly List<string> MissingClasses = new List<string>();
            public int AvgReadinessScore;
            public int ErrorCount;
            public int WarningCount;
            public int FleetScore;
            public string Grade = "F";
            public readonly List<StudioMindFleetClassCoverageRow> ClassCoverage = new List<StudioMindFleetClassCoverageRow>();
            public readonly List<StudioMindDoctrineFleetRow> Rows = new List<StudioMindDoctrineFleetRow>();
            public readonly List<StudioMindFleetFinding> Findings = new List<StudioMindFleetFinding>();
            public string Summary = string.Empty;
            public string MarkdownMatrix = string.Empty;
        }

        private static readonly string[] FleetTargetClasses = new[] { "I", "II", "III" };

        private static int RoundIntAwayMind(double val)
        {
            return val >= 0.0 ? (int)Math.Floor(val + 0.5) : -(int)Math.Floor(-val + 0.5);
        }

        private static string MindFleetGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        public static StudioMindDoctrineFleetMatrixReport AuditMindDoctrineFleetMatrix(
            IReadOnlyList<StudioMindDoctrineBundleInput> bundles)
        {
            var sortedBundles = new List<StudioMindDoctrineBundleInput>();
            if (bundles != null)
            {
                for (int i = 0; i < bundles.Count; i++)
                    if (bundles[i] != null) sortedBundles.Add(bundles[i]);
            }
            sortedBundles.Sort((a, b) => string.CompareOrdinal((a.Id ?? string.Empty).Trim(), (b.Id ?? string.Empty).Trim()));

            var rep = new StudioMindDoctrineFleetMatrixReport();
            var contentIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var lowerNameOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var classCounts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["0"] = 0,
                ["I"] = 0,
                ["II"] = 0,
                ["III"] = 0,
            };

            if (sortedBundles.Count == 0)
            {
                rep.Findings.Add(new StudioMindFleetFinding
                {
                    Severity = "error",
                    Code = "EMPTY_MIND_FLEET",
                    DoctrineId = "fleet",
                    Message = "No mind doctrines provided in fleet bundle list.",
                });
            }

            for (int bi = 0; bi < sortedBundles.Count; bi++)
            {
                var b = sortedBundles[bi];
                string id = (b.Id ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(id)) id = "unnamed";
                bool hasManifest = b.ManifestDoc != null && b.ManifestDoc.IsObject;
                bool hasEnvelope = b.EnvelopeDoc != null && b.EnvelopeDoc.IsObject;
                string scriptText = b.ScriptSource ?? string.Empty;
                bool hasScript = !string.IsNullOrWhiteSpace(scriptText);
                bool triadComplete = hasManifest && hasEnvelope && hasScript;

                var man = hasManifest ? AnalyzeDoctrineManifest(b.ManifestDoc) : null;
                var env = hasEnvelope ? AnalyzeEnvelope(b.EnvelopeDoc) : null;
                var scr = hasScript ? TacSimMindScriptModel.Analyze(scriptText) : null;

                StudioMindSuiteReadinessReport readiness = null;
                if (hasManifest)
                {
                    readiness = AnalyzeMindSuiteReadiness(b.ManifestDoc, "mind_manifest", new StudioMindSuiteTriadContext
                    {
                        ScriptSource = hasScript ? scriptText : string.Empty,
                        EnvelopeDoc = hasEnvelope ? b.EnvelopeDoc : null,
                        EnvelopeRawText = b.EnvelopeRawText,
                    });
                }
                else if (hasEnvelope)
                {
                    readiness = AnalyzeMindSuiteReadiness(b.EnvelopeDoc, "mind_envelope");
                }
                else if (hasScript)
                {
                    var scrDoc = JsonNode.NewObject();
                    scrDoc["kind"] = JsonNode.FromString("mind_script");
                    scrDoc["source"] = JsonNode.FromString(scriptText);
                    readiness = AnalyzeMindSuiteReadiness(scrDoc, "mind_script");
                }

                string name = man != null && !string.IsNullOrEmpty(man.Name) && man.Name != "Unnamed Doctrine" ? man.Name : id;
                string contentId = man != null ? (man.ContentId ?? string.Empty) : string.Empty;
                string declaredClass = man != null && !string.IsNullOrEmpty(man.DeclaredClass)
                    ? man.DeclaredClass
                    : env != null && !string.IsNullOrEmpty(env.DeclaredClass)
                        ? env.DeclaredClass
                        : (scr != null && !string.IsNullOrEmpty(scr.RecommendedClass) && scr.RecommendedClass != "exceeds"
                            ? scr.RecommendedClass
                            : "I");
                long opsCeiling = man != null ? man.OpsCeiling : ClassOpsCap(declaredClass);
                string mindAbi = man != null && !string.IsNullOrEmpty(man.MindAbi)
                    ? man.MindAbi
                    : (env != null && !string.IsNullOrEmpty(env.MindAbi) ? env.MindAbi : string.Empty);
                bool abiAligned = string.IsNullOrEmpty(mindAbi) || string.Equals(mindAbi, CanonicalMindAbi, StringComparison.Ordinal);
                int presetCount = env != null ? env.PresetNames.Count : (man != null ? man.ProfileCount : 0);
                int readinessScore = readiness != null ? readiness.ReadinessScore : 0;
                string readinessGrade = readiness != null ? readiness.Grade : "F";
                int readinessErrors = readiness != null ? readiness.TotalErrors : 1;
                int readinessWarnings = readiness != null ? readiness.TotalWarnings : 0;

                if (!hasManifest && !hasEnvelope && !hasScript)
                {
                    rep.Findings.Add(new StudioMindFleetFinding
                    {
                        Severity = "error",
                        Code = "INCOMPLETE_MIND_BUNDLE",
                        DoctrineId = id,
                        Message = $"Doctrine '{id}' contains no manifest, envelope, or script payload.",
                    });
                }
                else
                {
                    if (!string.IsNullOrEmpty(mindAbi) && !abiAligned)
                    {
                        rep.Findings.Add(new StudioMindFleetFinding
                        {
                            Severity = "error",
                            Code = "ABI_VERSION_DRIFT",
                            DoctrineId = id,
                            Message = $"Doctrine '{id}' targets ABI '{mindAbi}' instead of canonical '{CanonicalMindAbi}'.",
                        });
                    }
                    if (man != null && env != null &&
                        !string.IsNullOrEmpty(man.DeclaredClass) &&
                        !string.IsNullOrEmpty(env.DeclaredClass) &&
                        !string.Equals(man.DeclaredClass, env.DeclaredClass, StringComparison.Ordinal))
                    {
                        rep.Findings.Add(new StudioMindFleetFinding
                        {
                            Severity = "error",
                            Code = "CLASS_MISMATCH_IN_BUNDLE",
                            DoctrineId = id,
                            Message = $"Doctrine '{id}' declares Class {man.DeclaredClass} in manifest vs Class {env.DeclaredClass} in envelope.",
                        });
                    }
                    if (!triadComplete)
                    {
                        var missingParts = new List<string>();
                        if (!hasManifest) missingParts.Add("manifest");
                        if (!hasEnvelope) missingParts.Add("envelope");
                        if (!hasScript) missingParts.Add("script");
                        rep.Findings.Add(new StudioMindFleetFinding
                        {
                            Severity = "warning",
                            Code = "PARTIAL_TRIAD_BUNDLE",
                            DoctrineId = id,
                            Message = $"Doctrine '{id}' is missing triad sibling(s): {string.Join(", ", missingParts)}.",
                        });
                    }
                    if (readiness != null && readiness.TotalErrors > 0)
                    {
                        rep.Findings.Add(new StudioMindFleetFinding
                        {
                            Severity = "error",
                            Code = "DOCTRINE_READINESS_ERRORS",
                            DoctrineId = id,
                            Message = $"Doctrine '{id}' has {readiness.TotalErrors} readiness error(s) (score {readiness.ReadinessScore}%).",
                        });
                    }
                }

                if (classCounts.ContainsKey(declaredClass))
                    classCounts[declaredClass] = classCounts[declaredClass] + 1;

                if (!string.IsNullOrEmpty(contentId))
                {
                    if (!contentIdOwners.TryGetValue(contentId, out var list))
                    {
                        list = new List<string>();
                        contentIdOwners[contentId] = list;
                    }
                    list.Add(id);
                }

                string lowerName = name.Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(lowerName))
                {
                    if (!lowerNameOwners.TryGetValue(lowerName, out var list))
                    {
                        list = new List<string>();
                        lowerNameOwners[lowerName] = list;
                    }
                    list.Add(id);
                }

                bool classMismatch = man != null && env != null &&
                    !string.IsNullOrEmpty(man.DeclaredClass) &&
                    !string.IsNullOrEmpty(env.DeclaredClass) &&
                    !string.Equals(man.DeclaredClass, env.DeclaredClass, StringComparison.Ordinal);

                bool readyForFleet =
                    (hasManifest || hasEnvelope || hasScript) &&
                    readinessScore >= 85 &&
                    readinessErrors == 0 &&
                    abiAligned &&
                    !classMismatch;

                rep.Rows.Add(new StudioMindDoctrineFleetRow
                {
                    Id = id,
                    Name = name,
                    ContentId = contentId,
                    DeclaredClass = declaredClass,
                    OpsCeiling = opsCeiling,
                    MindAbi = mindAbi,
                    AbiAligned = abiAligned,
                    HasManifest = hasManifest,
                    HasEnvelope = hasEnvelope,
                    HasScript = hasScript,
                    TriadComplete = triadComplete,
                    PresetCount = presetCount,
                    ReadinessScore = readinessScore,
                    ReadinessGrade = readinessGrade,
                    ErrorCount = readinessErrors,
                    WarningCount = readinessWarnings,
                    ReadyForFleet = readyForFleet,
                });
            }

            // Duplicate content_ids
            var sortedContentIds = new List<string>(contentIdOwners.Keys);
            sortedContentIds.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sortedContentIds.Count; i++)
            {
                string cid = sortedContentIds[i];
                var owners = contentIdOwners[cid];
                if (owners.Count > 1)
                {
                    var sortedOwners = new List<string>(owners);
                    sortedOwners.Sort(StringComparer.Ordinal);
                    rep.Findings.Add(new StudioMindFleetFinding
                    {
                        Severity = "error",
                        Code = "DUPLICATE_CONTENT_ID",
                        DoctrineId = sortedOwners[0],
                        Message = $"Duplicate content_id '{cid}' shared by {string.Join(", ", sortedOwners)}.",
                    });
                }
            }

            // Duplicate doctrine names
            var sortedLowerNames = new List<string>(lowerNameOwners.Keys);
            sortedLowerNames.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sortedLowerNames.Count; i++)
            {
                string ln = sortedLowerNames[i];
                var owners = lowerNameOwners[ln];
                if (owners.Count > 1)
                {
                    var sortedOwners = new List<string>(owners);
                    sortedOwners.Sort(StringComparer.Ordinal);
                    rep.Findings.Add(new StudioMindFleetFinding
                    {
                        Severity = "warning",
                        Code = "DUPLICATE_DOCTRINE_NAME",
                        DoctrineId = sortedOwners[0],
                        Message = $"Duplicate doctrine name shared by {string.Join(", ", sortedOwners)}.",
                    });
                }
            }

            // Core Class I / II / III tier coverage
            int coveredClassCount = 0;
            for (int i = 0; i < FleetTargetClasses.Length; i++)
            {
                string cls = FleetTargetClasses[i];
                int cnt = classCounts[cls];
                int cap = (int)ClassOpsCap(cls);
                bool covered = cnt > 0;
                rep.ClassCoverage.Add(new StudioMindFleetClassCoverageRow
                {
                    CoreClass = cls,
                    OpsCap = cap,
                    Count = cnt,
                    Covered = covered,
                });
                if (covered)
                {
                    coveredClassCount++;
                }
                else
                {
                    rep.MissingClasses.Add(cls);
                    if (rep.Rows.Count > 0)
                    {
                        rep.Findings.Add(new StudioMindFleetFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_CLASS_TIER_COVERAGE",
                            DoctrineId = "class_" + cls,
                            Message = $"Fleet mind catalog has zero Class {cls} ({cap} ops) doctrines.",
                        });
                    }
                }
            }
            rep.CoveredClassCount = coveredClassCount;

            // Sort rows weakest-first
            rep.Rows.Sort((a, b) =>
            {
                int cmp = a.ReadinessScore.CompareTo(b.ReadinessScore);
                if (cmp != 0) return cmp;
                cmp = b.ErrorCount.CompareTo(a.ErrorCount);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Id, b.Id);
            });

            int completeTriadCount = 0;
            int abiAlignedCount = 0;
            int abiDriftedCount = 0;
            int readyDoctrineCount = 0;
            int sumReadiness = 0;
            for (int i = 0; i < rep.Rows.Count; i++)
            {
                var r = rep.Rows[i];
                if (r.TriadComplete) completeTriadCount++;
                if (r.AbiAligned) abiAlignedCount++;
                else abiDriftedCount++;
                if (r.ReadyForFleet) readyDoctrineCount++;
                sumReadiness += r.ReadinessScore;
            }

            int errCount = 0;
            int warnCount = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") errCount++;
                else warnCount++;
            }

            rep.TotalDoctrines = rep.Rows.Count;
            rep.CompleteTriadCount = completeTriadCount;
            rep.AbiAlignedCount = abiAlignedCount;
            rep.AbiDriftedCount = abiDriftedCount;
            rep.ReadyDoctrineCount = readyDoctrineCount;
            rep.AvgReadinessScore = rep.Rows.Count == 0 ? 0 : RoundIntAwayMind((double)sumReadiness / rep.Rows.Count);
            rep.ErrorCount = errCount;
            rep.WarningCount = warnCount;
            rep.FleetScore = rep.Rows.Count == 0 ? 0 : Math.Max(0, Math.Min(100, 100 - errCount * 18 - warnCount * 6));
            rep.Grade = MindFleetGrade(rep.FleetScore);
            rep.Summary = $"Mind Fleet Grade {rep.Grade} ({rep.FleetScore}%) · {rep.TotalDoctrines} doctrine(s) · {abiAlignedCount}/{rep.TotalDoctrines} ABI OK · {completeTriadCount}/{rep.TotalDoctrines} full triad · {coveredClassCount}/3 classes · avg {rep.AvgReadinessScore}% · {errCount}e/{warnCount}w";

            var md = new StringBuilder();
            md.Append("## Mind Doctrine Fleet Compatibility & ABI Matrix\n\n");
            md.Append($"- **Score:** Grade {rep.Grade} ({rep.FleetScore}%) — {errCount} error(s), {warnCount} warning(s)\n");
            md.Append($"- **Canonical ABI:** `{CanonicalMindAbi}` ({abiAlignedCount}/{rep.TotalDoctrines} aligned, {abiDriftedCount} drifted)\n");
            md.Append($"- **Triads & Readiness:** {completeTriadCount}/{rep.TotalDoctrines} complete triad(s) · {readyDoctrineCount}/{rep.TotalDoctrines} fleet-ready · avg readiness {rep.AvgReadinessScore}%\n");
            string classSuffix = rep.MissingClasses.Count > 0
                ? $" (missing: Class {string.Join(", Class ", rep.MissingClasses)})"
                : " (Class I, II, III covered)";
            md.Append($"- **Core Class Coverage:** {coveredClassCount}/3{classSuffix}\n\n");
            md.Append("### Core Class Tier Coverage\n\n");
            md.Append("| Class | Ops Cap | Doctrines | Status |\n");
            md.Append("| :---: | :---: | :---: | :---: |");
            for (int i = 0; i < rep.ClassCoverage.Count; i++)
            {
                var cc = rep.ClassCoverage[i];
                md.Append($"\n| Class {cc.CoreClass} | {cc.OpsCap} | {cc.Count} | {(cc.Covered ? "Covered" : "Missing")} |");
            }

            if (rep.Rows.Count > 0)
            {
                md.Append("\n\n### Doctrine Matrix (Weakest First)\n\n");
                md.Append("| Doctrine | Class | Ops | ABI | Triad | Presets | Readiness |\n");
                md.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Rows.Count; i++)
                {
                    var r = rep.Rows[i];
                    md.Append($"\n| `{r.Id}` | {r.DeclaredClass} | {r.OpsCeiling} | {(r.AbiAligned ? "OK" : "Drifted")} | {(r.TriadComplete ? "Full" : "Partial")} | {r.PresetCount} | {r.ReadinessGrade} ({r.ReadinessScore}%) |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                md.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    md.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownMatrix = md.ToString();
            return rep;
        }
    }
}
