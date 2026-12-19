// Unity Content Studio Mind Envelope UI Schema, Preset Validator & House Doctrine
// Manifest Analyzer — parity with web/src/lib/content/mind-envelope-studio.ts (PR 38).
using System;
using System.Collections.Generic;
using System.Globalization;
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

    public sealed class StudioMindEnvelopeReport
    {
        public string DeclaredClass = "II";
        public string MindAbi = string.Empty;
        public int SectionCount;
        public List<StudioEnvelopeField> Fields = new List<StudioEnvelopeField>();
        public List<string> PresetNames = new List<string>();
        public Dictionary<string, Dictionary<string, JsonNode>> Presets = new Dictionary<string, Dictionary<string, JsonNode>>();
        public List<StudioEnvelopeFinding> Findings = new List<StudioEnvelopeFinding>();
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
        public List<string> Warnings = new List<string>();
    }

    public static class TacSimMindEnvelopeModel
    {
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

            var fieldMap = new Dictionary<string, StudioEnvelopeField>(StringComparer.Ordinal);
            var schema = doc["schema"];
            var sections = schema.IsObject ? schema["sections"].AsArray() : null;
            if (sections != null)
            {
                report.SectionCount = sections.Count;
                for (int s = 0; s < sections.Count; s++)
                {
                    var sec = sections[s];
                    if (!sec.IsObject) continue;
                    string secId = sec.Str("id", $"sec_{s}");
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
                            double dv = IsNumeric(field.DefaultValue) ? field.DefaultValue.AsDouble() : field.Min;
                            if (dv < field.Min || dv > field.Max)
                                AddFinding(report, "error", "DEFAULT_OUT_OF_RANGE", string.Empty, fid, $"Slider '{fid}' default {dv} outside [{field.Min}, {field.Max}].");
                        }
                        else if (kind == "choice")
                        {
                            string ds = field.DefaultValue != null ? field.DefaultValue.AsString() : string.Empty;
                            if (field.Choices.Count == 0)
                                AddFinding(report, "error", "CHOICE_EMPTY", string.Empty, fid, $"Choice '{fid}' has no options.");
                            else if (!field.Choices.Contains(ds))
                                AddFinding(report, "error", "CHOICE_DEFAULT_INVALID", string.Empty, fid, $"Choice '{fid}' default '{ds}' not in choices.");
                        }

                        report.Fields.Add(field);
                        fieldMap[fid] = field;
                    }
                }
            }

            var presetsObj = doc["presets"].AsObject();
            var profilesObj = doc["profiles"].AsObject();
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
                            var defNode = w["default"];
                            double dv = IsNumeric(defNode) ? defNode.AsDouble() : min;
                            if (!IsNumeric(defNode) || dv < min || dv > max)
                            {
                                double clamped = Math.Max(min, Math.Min(max, dv));
                                double snapped = min + Math.Round((clamped - min) / step) * step;
                                snapped = Math.Max(min, Math.Min(max, snapped));
                                w["default"] = FromNumber(snapped);
                                fixedCount++;
                            }
                        }
                        else if (kind == "choice")
                        {
                            var choices = new List<string>();
                            if (w["choices"].IsArray)
                            {
                                var arr = w["choices"].AsArray();
                                for (int c = 0; c < arr.Count; c++)
                                {
                                    string opt = arr[c].AsString();
                                    if (!string.IsNullOrEmpty(opt)) choices.Add(opt);
                                }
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

            fixedCount += RepairBucket(next["presets"], fieldMap);
            fixedCount += RepairBucket(next["profiles"], fieldMap);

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
            return next;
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

            if (rep.IsHouseOrAcceptance && !rep.Functions.Contains("think"))
            {
                if (!next["functions"].IsArray) next["functions"] = JsonNode.NewArray();
                next["functions"].AsArray().Add(JsonNode.FromString("think"));
                fixedCount++;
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

            return next;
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
            if (doc["memory_keys"].IsArray) rep.MemoryKeyCount = doc["memory_keys"].Count;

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

            return rep;
        }

        public static string FormatValue(StudioEnvelopeField field, JsonNode val)
        {
            if (val == null || val.IsNull) return "-";
            if (field.Kind == "toggle") return val.AsBool() ? "On" : "Off";
            if (field.Kind == "choice") return val.AsString();
            double num = val.AsDouble();
            double scaled = field.Scale > 1.0 ? Math.Round(num / field.Scale, 2) : num;
            string s = scaled.ToString("0.##", CultureInfo.InvariantCulture);
            return string.IsNullOrEmpty(field.Unit) ? s : $"{s} {field.Unit}";
        }

        private static int RepairBucket(JsonNode bucketNode, Dictionary<string, StudioEnvelopeField> fieldMap)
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
                            clamped = spec.Min + Math.Round((clamped - spec.Min) / spec.Step) * spec.Step;
                        clamped = Math.Max(spec.Min, Math.Min(spec.Max, clamped));
                        if (!IsNumeric(val) || Math.Abs(val.AsDouble() - clamped) > 1e-6)
                        {
                            pMap[key] = Math.Abs(clamped - Math.Round(clamped)) < 1e-6
                                ? JsonNode.FromLong((long)Math.Round(clamped))
                                : JsonNode.FromDouble(clamped);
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
            }
            return fixes;
        }

        private static JsonNode FromNumber(double v) =>
            Math.Abs(v - Math.Round(v)) < 1e-6
                ? JsonNode.FromLong((long)Math.Round(v))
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
    }
}
