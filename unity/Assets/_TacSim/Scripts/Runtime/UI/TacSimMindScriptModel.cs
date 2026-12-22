using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class StudioCoreClassFit
    {
        public string CoreClass = "I";
        public string Label = string.Empty;
        public int OpsCeiling;
        public double TickIntervalS;
        public int MemoryKeyLimit;
        public int LineToLimit;
        public double UtilizationPct;
        public bool Fits;
    }

    public sealed class StudioMindScriptAnalysis
    {
        public int LineCount;
        public int ByteCount;
        public bool HasThinkFn;
        public int LoopCount;
        public int BranchCount;
        public readonly List<string> Functions = new List<string>();
        public readonly List<string> MemoryKeys = new List<string>();
        public readonly List<string> CardParams = new List<string>();
        public readonly List<string> ForbiddenSymbols = new List<string>();
        public readonly List<string> ApiCalls = new List<string>();
        public readonly List<string> UnknownCalls = new List<string>();
        public readonly List<string> TraceTags = new List<string>();
        public int EstimatedOps;
        public readonly List<StudioCoreClassFit> CoreFits = new List<StudioCoreClassFit>();
        public string RecommendedClass = "I";
        public readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Pure C# parity static analyzer, D-UM-25/30 sandbox guardrail checker, and Class I / II / III
    /// core op-budget estimator for Rhai tactical mind scripts (`minds/*.rhai`, mirrors
    /// `web/src/lib/content/mind-script-editor.ts`).
    /// </summary>
    public static class TacSimMindScriptModel
    {
        public const int MaxSandboxFunctions = 32;
        public const int MaxSandboxMemoryKeyChars = 24;
        public const int MaxSandboxMemoryKeysClassIII = 128;

        // The free-function host API registered in crates/tacsim/src/minds/, each with the number of arguments
        // it takes. The engine looks a function up by its name and its argument count together.
        public static readonly IReadOnlyDictionary<string, int> ApiArity = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["space"] = 1, ["space_contact"] = 2, ["space_mount"] = 2, ["course"] = 2, ["course_of"] = 3,
            ["arm"] = 7, ["disarm"] = 1, ["startup"] = 0, ["lock"] = 1, ["fire"] = 2, ["emcon"] = 1,
            ["hold"] = 0, ["goto"] = 1, ["goto_off"] = 0, ["helm"] = 1, ["speed"] = 1, ["slots"] = 0,
            ["t_ms"] = 0, ["lands_ms"] = 0, ["decide_ms"] = 0, ["repath_ms"] = 0, ["cell_cm"] = 0,
            ["leash_cells"] = 0, ["station_cells"] = 0, ["screen_half_arc_mdeg"] = 0, ["stand_ticks"] = 0,
            ["exposure_front"] = 0, ["exposure_flank"] = 0, ["exposure_rear"] = 0, ["arrive_cells"] = 0,
            ["blocked"] = 0, ["cover"] = 0, ["ranges"] = 3, ["health_permille"] = 1, ["is_dry"] = 1,
            ["holds_a_hostile"] = 1, ["fight_limit_cm"] = 1, ["contact"] = 2, ["best_hostile"] = 9,
            ["line_to"] = 2, ["terrain_at"] = 1, ["spot_cell"] = 1, ["entry_cell"] = 1,
            ["entry_interior_cell"] = 1, ["far_entry_cell"] = 1, ["stand_off_cell"] = 3,
            ["patrol_step"] = 5, ["hold_arrived"] = 1, ["hold_contains"] = 2, ["hold_advance_arrived"] = 2,
            ["fall_back_to_waypoint"] = 4, ["would_overheat"] = 2, ["sin_m"] = 1, ["cos_m"] = 1,
            ["bearing_to"] = 2, ["range_to"] = 2, ["arc"] = 2, ["stand_off_want"] = 3, ["rand"] = 1,
            ["clamp"] = 3, ["isqrt"] = 1, ["trace"] = 1,
        };

        private static readonly HashSet<string> RhaiBuiltinsAndKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abs", "min", "max", "to_int", "to_float", "to_string", "type_of", "len",
            "print", "debug", "is_def_fn", "is_def_var", "exit", "take",
            "if", "while", "for", "switch", "return", "throw", "in", "let", "const", "fn", "private", "try", "catch"
        };

        private static readonly string[] ForbiddenCalls =
        {
            "eval", "sleep", "parse_json", "Fn", "call", "curry"
        };

        private static readonly HashSet<string> CardMapMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "get", "len", "keys", "values", "contains", "is_empty", "clear"
        };

        private static string StripComments(string normalizedSource, out string codeNoStrings, out bool hasUnclosedBlockComment)
        {
            var sb = new StringBuilder(normalizedSource.Length);
            var sbNoStr = new StringBuilder(normalizedSource.Length);
            bool inString = false;
            bool escaped = false;
            bool inLineComment = false;
            bool inBlockComment = false;
            int len = normalizedSource.Length;

            for (int i = 0; i < len; i++)
            {
                char ch = normalizedSource[i];
                char next = i + 1 < len ? normalizedSource[i + 1] : '\0';

                if (inLineComment)
                {
                    if (ch == '\n')
                    {
                        inLineComment = false;
                        sb.Append('\n');
                        sbNoStr.Append('\n');
                    }
                    continue;
                }

                if (inBlockComment)
                {
                    if (ch == '*' && next == '/')
                    {
                        inBlockComment = false;
                        sb.Append(' ');
                        sbNoStr.Append(' ');
                        i++;
                    }
                    else if (ch == '\n')
                    {
                        sb.Append('\n');
                        sbNoStr.Append('\n');
                    }
                    continue;
                }

                if (inString)
                {
                    sb.Append(ch);
                    if (escaped)
                    {
                        escaped = false;
                        sbNoStr.Append(ch == '\n' ? '\n' : ' ');
                    }
                    else if (ch == '\\')
                    {
                        escaped = true;
                        sbNoStr.Append(' ');
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                        sbNoStr.Append('"');
                    }
                    else
                    {
                        sbNoStr.Append(ch == '\n' ? '\n' : ' ');
                    }
                    continue;
                }

                if (ch == '"')
                {
                    inString = true;
                    sb.Append(ch);
                    sbNoStr.Append(ch);
                }
                else if (ch == '/' && next == '/')
                {
                    inLineComment = true;
                    i++;
                }
                else if (ch == '/' && next == '*')
                {
                    inBlockComment = true;
                    sb.Append(' ');
                    sbNoStr.Append(' ');
                    i++;
                }
                else
                {
                    sb.Append(ch);
                    sbNoStr.Append(ch);
                }
            }

            hasUnclosedBlockComment = inBlockComment;
            codeNoStrings = sbNoStr.ToString();
            return sb.ToString();
        }

        // The number of arguments of the call whose `(` is at `open`, or -1 when it never closes.
        private static int CountCallArguments(string code, int open)
        {
            int depth = 0, commas = 0;
            bool empty = true;
            for (int i = open; i < code.Length; i++)
            {
                char ch = code[i];
                if (ch == '(' || ch == '[' || ch == '{')
                {
                    if (depth > 0) empty = false;
                    depth++;
                }
                else if (ch == ')' || ch == ']' || ch == '}')
                {
                    depth--;
                    if (depth == 0) return empty ? 0 : commas + 1;
                }
                else if (ch == ',' && depth == 1) commas++;
                else if (!char.IsWhiteSpace(ch)) empty = false;
            }
            return -1;
        }

        public static StudioMindScriptAnalysis Analyze(string source)
        {
            string text = source ?? string.Empty;
            string normalized = text.Replace("\r\n", "\n");
            string[] lines = normalized.Split('\n');
            string codeOnly = StripComments(normalized, out string codeNoStrings, out bool hasUnclosedBlockComment);
            string[] strippedLines = codeOnly.Split('\n');
            int codeLines = 0;
            for (int i = 0; i < strippedLines.Length; i++)
            {
                if (strippedLines[i].Trim().Length > 0) codeLines++;
            }

            var analysis = new StudioMindScriptAnalysis
            {
                LineCount = lines.Length,
                ByteCount = Encoding.UTF8.GetByteCount(text),
                LoopCount = Regex.Matches(codeNoStrings, @"\b(for|while|loop)\b").Count,
                BranchCount = Regex.Matches(codeNoStrings, @"\b(if|else\s+if|switch)\b").Count,
            };

            var fnMatches = Regex.Matches(codeNoStrings, @"\bfn\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(");
            for (int i = 0; i < fnMatches.Count; i++)
            {
                string fn = fnMatches[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(fn) && !analysis.Functions.Contains(fn))
                    analysis.Functions.Add(fn);
            }
            analysis.HasThinkFn = analysis.Functions.Contains("think");

            var memMatches = Regex.Matches(codeNoStrings, @"\bthis\.([A-Za-z_][A-Za-z0-9_]*)\s*(?:=(?!=)|\+=|-=|\*=|/=)");
            for (int i = 0; i < memMatches.Count; i++)
            {
                string key = memMatches[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(key) && !analysis.MemoryKeys.Contains(key))
                    analysis.MemoryKeys.Add(key);
            }
            var memBracketMatches = Regex.Matches(codeOnly, @"\bthis\s*\[\s*""([^""]+)""\s*\]\s*(?:=(?!=)|\+=|-=|\*=|/=)");
            for (int i = 0; i < memBracketMatches.Count; i++)
            {
                string key = memBracketMatches[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(key) && !analysis.MemoryKeys.Contains(key))
                    analysis.MemoryKeys.Add(key);
            }

            var cardGetMatches = Regex.Matches(codeOnly, @"\b(?:card|c)\.get\s*\(\s*""([^""]+)""\s*\)");
            for (int i = 0; i < cardGetMatches.Count; i++)
            {
                string key = cardGetMatches[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(key) && !analysis.CardParams.Contains(key))
                    analysis.CardParams.Add(key);
            }
            var cardBracketMatches = Regex.Matches(codeOnly, @"\b(?:card|c)\s*\[\s*""([^""]+)""\s*\]");
            for (int i = 0; i < cardBracketMatches.Count; i++)
            {
                string key = cardBracketMatches[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(key) && !analysis.CardParams.Contains(key))
                    analysis.CardParams.Add(key);
            }
            var cardDotMatches = Regex.Matches(codeNoStrings, @"\bcard\.([A-Za-z_][A-Za-z0-9_]*)\b(?!\s*\()");
            for (int i = 0; i < cardDotMatches.Count; i++)
            {
                string key = cardDotMatches[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(key) && !CardMapMethods.Contains(key) && !analysis.CardParams.Contains(key))
                    analysis.CardParams.Add(key);
            }

            for (int i = 0; i < ForbiddenCalls.Length; i++)
            {
                if (Regex.IsMatch(codeNoStrings, @"\b" + ForbiddenCalls[i] + @"\s*\("))
                    analysis.ForbiddenSymbols.Add(ForbiddenCalls[i]);
            }
            if (Regex.IsMatch(codeNoStrings, @"^\s*import\b", RegexOptions.Multiline) && !analysis.ForbiddenSymbols.Contains("import"))
                analysis.ForbiddenSymbols.Add("import");
            if (Regex.IsMatch(codeNoStrings, @"^\s*export\b", RegexOptions.Multiline) && !analysis.ForbiddenSymbols.Contains("export"))
                analysis.ForbiddenSymbols.Add("export");

            foreach (string api in ApiArity.Keys)
            {
                if (Regex.IsMatch(codeNoStrings, @"\b" + api + @"\s*\("))
                    analysis.ApiCalls.Add(api);
            }

            var localFnSet = new HashSet<string>(analysis.Functions, StringComparer.Ordinal);
            var forbiddenSet = new HashSet<string>(ForbiddenCalls, StringComparer.Ordinal);
            var callMatches = Regex.Matches(codeNoStrings, @"\b([A-Za-z_][A-Za-z0-9_]*)\s*\(");
            for (int i = 0; i < callMatches.Count; i++)
            {
                var cm = callMatches[i];
                string name = cm.Groups[1].Value;
                int p = cm.Index - 1;
                while (p >= 0 && char.IsWhiteSpace(codeNoStrings[p])) p--;
                char prevChar = p >= 0 ? codeNoStrings[p] : '\0';
                bool isMethodOrModule = prevChar == '.' || prevChar == ':';
                bool isFnDecl = !isMethodOrModule && p >= 1 &&
                    codeNoStrings[p - 1] == 'f' && codeNoStrings[p] == 'n' &&
                    (p - 2 < 0 || !(char.IsLetterOrDigit(codeNoStrings[p - 2]) || codeNoStrings[p - 2] == '_'));
                if (!isMethodOrModule && !isFnDecl && !localFnSet.Contains(name) && ApiArity.TryGetValue(name, out int takes))
                {
                    int given = CountCallArguments(codeNoStrings, cm.Index + cm.Length - 1);
                    string callLabel = $"{name} with {given} argument(s), it takes {takes}";
                    if (given >= 0 && given != takes && !analysis.UnknownCalls.Contains(callLabel))
                        analysis.UnknownCalls.Add(callLabel);
                }
                if (!string.IsNullOrEmpty(name) &&
                    !isMethodOrModule &&
                    !isFnDecl &&
                    !localFnSet.Contains(name) &&
                    !ApiArity.ContainsKey(name) &&
                    !RhaiBuiltinsAndKeywords.Contains(name) &&
                    !forbiddenSet.Contains(name) &&
                    !analysis.UnknownCalls.Contains(name))
                {
                    analysis.UnknownCalls.Add(name);
                }
            }

            var traceMatches = Regex.Matches(codeOnly, @"\btrace\s*\(\s*""([^""]+)""\s*\)");
            for (int i = 0; i < traceMatches.Count; i++)
            {
                string tag = traceMatches[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(tag) && !analysis.TraceTags.Contains(tag))
                    analysis.TraceTags.Add(tag);
            }

            double baseOps = codeLines * 8.0 + analysis.BranchCount * 12.0 + analysis.ApiCalls.Count * 25.0;
            double loopWeight = analysis.LoopCount == 0 ? 1.0 : 1.0 + analysis.LoopCount * 0.85;
            analysis.EstimatedOps = (int)Math.Round(baseOps * loopWeight, MidpointRounding.AwayFromZero);

            (string cls, string lbl, int cap, double tick, int memCap, int lineCap)[] tiers =
            {
                ("I", "Class I (Doctrine)", 1500, 1.0, 32, 2),
                ("II", "Class II (Line)", 3000, 0.5, 64, 4),
                ("III", "Class III (Command)", 4500, 0.25, 128, 6),
            };
            analysis.RecommendedClass = "exceeds";
            for (int i = 0; i < tiers.Length; i++)
            {
                var t = tiers[i];
                double util = Math.Round((analysis.EstimatedOps / (double)t.cap) * 100.0, 1, MidpointRounding.AwayFromZero);
                bool fits = analysis.EstimatedOps <= t.cap && analysis.MemoryKeys.Count <= t.memCap;
                analysis.CoreFits.Add(new StudioCoreClassFit
                {
                    CoreClass = t.cls,
                    Label = t.lbl,
                    OpsCeiling = t.cap,
                    TickIntervalS = t.tick,
                    MemoryKeyLimit = t.memCap,
                    LineToLimit = t.lineCap,
                    UtilizationPct = util,
                    Fits = fits,
                });
                if (fits && analysis.RecommendedClass == "exceeds")
                    analysis.RecommendedClass = t.cls;
            }

            if (hasUnclosedBlockComment)
                analysis.Warnings.Add("Unclosed /* block comment detected; script will fail compilation.");
            if (!analysis.HasThinkFn)
                analysis.Warnings.Add("Missing required `fn think(v, c)` entry point.");
            if (Regex.IsMatch(codeNoStrings, @"\bloop\s*\{"))
                analysis.Warnings.Add("Unbounded `loop {}` detected; prefer bounded `for` iteration over contacts/weapons.");
            if (analysis.ForbiddenSymbols.Count > 0)
                analysis.Warnings.Add($"Sandbox-disabled symbol(s) detected ({string.Join(", ", analysis.ForbiddenSymbols)}); script will fail seal or fault at runtime.");
            if (analysis.UnknownCalls.Count > 0)
                analysis.Warnings.Add($"Unknown host function call(s) not registered in runtime ({string.Join(", ", analysis.UnknownCalls)}).");
            if (analysis.Functions.Count > MaxSandboxFunctions)
                analysis.Warnings.Add($"Script defines {analysis.Functions.Count} functions, exceeding the D-UM-25 sandbox limit ({MaxSandboxFunctions}).");
            var longKeys = new List<string>();
            for (int i = 0; i < analysis.MemoryKeys.Count; i++)
            {
                if (analysis.MemoryKeys[i].Length > MaxSandboxMemoryKeyChars)
                    longKeys.Add(analysis.MemoryKeys[i]);
            }
            if (longKeys.Count > 0)
                analysis.Warnings.Add($"Memory key(s) exceed {MaxSandboxMemoryKeyChars} chars (D-UM-30): {string.Join(", ", longKeys)}.");
            if (analysis.MemoryKeys.Count > MaxSandboxMemoryKeysClassIII)
                analysis.Warnings.Add($"Script writes {analysis.MemoryKeys.Count} memory keys, exceeding Class III cap ({MaxSandboxMemoryKeysClassIII}).");
            if (analysis.EstimatedOps > 4500)
                analysis.Warnings.Add($"Estimated {analysis.EstimatedOps} ops/think exceeds Class III ceiling (4,500 ops).");
            if (analysis.ApiCalls.Count == 0 && codeLines > 0)
                analysis.Warnings.Add("No tactical host calls (`lock`, `fire`, `hold`, `trace`, etc.) detected.");

            return analysis;
        }

        public static string BuildStarterTemplate(string kind)
        {
            if (string.Equals(kind, "flanker", StringComparison.OrdinalIgnoreCase))
            {
                return string.Join("\n", new[]
                {
                    "// Ground flanker & screen skirmisher doctrine (Class I), on the stock card",
                    "fn think(v, card) {",
                    "    if v.power != \"online\" {",
                    "        if v.power == \"off\" { startup(); }",
                    "        return;",
                    "    }",
                    "    let health = health_permille(v);",
                    "    if health < card.withdraw_permille {",
                    "        let home = entry_cell(v);",
                    "        if home != () { goto(home); }",
                    "        trace(\"flanker_fall_back\");",
                    "        return;",
                    "    }",
                    "    let range = ranges(v, card.band_permille, true);",
                    "    let foe = best_hostile(v, card.weight_range, card.weight_facet, card.weight_health, health, (), range.release_cm, (), ());",
                    "    if foe == () {",
                    "        hold();",
                    "        return;",
                    "    }",
                    "    if v.lock != foe { lock(foe); }",
                    "    let goal = stand_off_cell(v, foe, range.stand_cm);",
                    "    if goal != () { goto(goal); }",
                    "    let guns = 0;",
                    "    for weapon in v.weapons {",
                    "        if guns < slots() && weapon.rounds > 0 {",
                    "            arm(weapon.id, foe, max(card.min_odds_permille, v.odds_floor_permille), 15, 0, 0, range.release_cm / 100);",
                    "            guns += 1;",
                    "        }",
                    "    }",
                    "    trace(\"flanker_engage\");",
                    "}",
                });
            }
            if (string.Equals(kind, "heavy_anchor", StringComparison.OrdinalIgnoreCase))
            {
                return string.Join("\n", new[]
                {
                    "// Armored objective hold anchor doctrine (Class I), on the stock card",
                    "fn think(v, card) {",
                    "    if v.power != \"online\" {",
                    "        if v.power == \"off\" { startup(); }",
                    "        return;",
                    "    }",
                    "    if v.objective != () && !hold_arrived(v) {",
                    "        goto(v.objective.cell);",
                    "        trace(\"anchor_advance\");",
                    "    } else {",
                    "        hold();",
                    "    }",
                    "    let range = ranges(v, card.band_permille, true);",
                    "    let foe = best_hostile(v, card.weight_range, card.weight_facet, card.weight_health, health_permille(v), (), range.engage_cm, (), ());",
                    "    if foe == () { return; }",
                    "    if v.lock != foe { lock(foe); }",
                    "    let guns = 0;",
                    "    for weapon in v.weapons {",
                    "        if guns < slots() && weapon.rounds > 0 {",
                    "            arm(weapon.id, foe, max(card.min_odds_permille, v.odds_floor_permille), 15, 0, 0, range.engage_cm / 100);",
                    "            guns += 1;",
                    "        }",
                    "    }",
                    "    trace(\"anchor_fire\");",
                    "}",
                });
            }
            if (string.Equals(kind, "brawler_kiter", StringComparison.OrdinalIgnoreCase))
            {
                return string.Join("\n", new[]
                {
                    "// Standoff kiter with ammo and heat discipline doctrine (Class I), on the stock card",
                    "fn think(v, card) {",
                    "    if v.power != \"online\" {",
                    "        if v.power == \"off\" { startup(); }",
                    "        return;",
                    "    }",
                    "    if v.weapons.len() > 0 && is_dry(v) {",
                    "        let home = entry_cell(v);",
                    "        if home != () { goto(home); }",
                    "        trace(\"kiter_winchester\");",
                    "        return;",
                    "    }",
                    "    let range = ranges(v, card.band_permille, true);",
                    "    let foe = best_hostile(v, card.weight_range, card.weight_facet, card.weight_health, health_permille(v), (), range.release_cm, (), ());",
                    "    if foe == () {",
                    "        hold();",
                    "        return;",
                    "    }",
                    "    if v.lock != foe { lock(foe); }",
                    "    let goal = stand_off_cell(v, foe, range.engage_cm);",
                    "    if goal != () { goto(goal); }",
                    "    let guns = 0;",
                    "    for weapon in v.weapons {",
                    "        if guns < slots() && weapon.rounds > 0 && !would_overheat(v, weapon.id) {",
                    "            arm(weapon.id, foe, max(card.min_odds_permille, v.odds_floor_permille), 15, 0, 0, range.release_cm / 100);",
                    "            guns += 1;",
                    "        }",
                    "    }",
                    "    trace(\"kiter_salvo\");",
                    "}",
                });
            }
            if (string.Equals(kind, "miner", StringComparison.OrdinalIgnoreCase))
            {
                return "// Automated surface/belt mining doctrine (Class I)\nfn think(v, c) {\n    for row in v.contacts {\n        if row.relation == \"hostile\" && row.range_m < 2500 {\n            hold();\n            trace(\"miner_threat_evade\");\n            return;\n        }\n    }\n    trace(\"miner_cycle_clear\");\n}";
            }
            if (string.Equals(kind, "escort", StringComparison.OrdinalIgnoreCase))
            {
                return "// Convoy escort point-defense doctrine (Class I)\nfn think(v, c) {\n    let foe = ();\n    for row in v.contacts {\n        if row.relation == \"hostile\" && row.reads_dead != true {\n            foe = row.id;\n            break;\n        }\n    }\n    if foe != () {\n        lock(foe);\n        for w in v.weapons {\n            let m = space_mount(v, w.id);\n            if m != () && m.state == \"ready\" && m.mode == \"offence\" {\n                fire(w.id, 1);\n            }\n        }\n        trace(\"escort_engage\");\n    }\n}";
            }
            return "// Patrol picket interception doctrine (Class I)\nfn think(v, c) {\n    for row in v.contacts {\n        if row.relation == \"hostile\" && row.reads_dead != true {\n            emcon(true);\n            lock(row.id);\n            trace(\"picket_lock_hostile\");\n            return;\n        }\n    }\n    hold();\n}";
        }

        public sealed class StudioMindCallGraphFinding
        {
            public bool IsError;
            public string Code = string.Empty;
            public string Symbol = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioMindCallGraphAuditReport
        {
            public readonly List<string> DefinedFunctions = new List<string>();
            public readonly List<string> ReachableFunctions = new List<string>();
            public readonly List<string> DeadFunctions = new List<string>();
            public int CallEdgeCount;
            public int MaxCallDepth;
            public bool HasRecursion;
            public readonly List<string> WrittenMemoryKeys = new List<string>();
            public readonly List<string> ReadMemoryKeys = new List<string>();
            public readonly List<string> WriteOnlyMemoryKeys = new List<string>();
            public readonly List<string> UninitializedMemoryReads = new List<string>();
            public int CyclomaticComplexity = 1;
            public int LineToCallCount;
            public int QualityScore = 100;
            public string QualityGrade = "A";
            public readonly List<StudioMindCallGraphFinding> Findings = new List<StudioMindCallGraphFinding>();
        }

        private sealed class ParsedFnSpan
        {
            public string Name;
            public int DeclStart;
            public int OpenBraceIdx;
            public int CloseBraceIdx;
            public string BodyMasked;
        }

        private static string MaskCommentsAndStrings(string normalized)
        {
            int len = normalized.Length;
            var chars = new char[len];
            bool inString = false, escaped = false, inLine = false, inBlock = false;
            for (int i = 0; i < len; i++)
            {
                char ch = normalized[i];
                char next = i + 1 < len ? normalized[i + 1] : '\0';
                if (inLine)
                {
                    if (ch == '\n') { inLine = false; chars[i] = '\n'; }
                    else chars[i] = ' ';
                    continue;
                }
                if (inBlock)
                {
                    if (ch == '*' && next == '/') { inBlock = false; chars[i] = ' '; chars[i + 1] = ' '; i++; }
                    else chars[i] = ch == '\n' ? '\n' : ' ';
                    continue;
                }
                if (inString)
                {
                    if (escaped) { escaped = false; chars[i] = ch == '\n' ? '\n' : ' '; }
                    else if (ch == '\\') { escaped = true; chars[i] = ' '; }
                    else if (ch == '"') { inString = false; chars[i] = '"'; }
                    else chars[i] = ch == '\n' ? '\n' : ' ';
                    continue;
                }
                if (ch == '"') { inString = true; chars[i] = '"'; }
                else if (ch == '/' && next == '/') { inLine = true; chars[i] = ' '; chars[i + 1] = ' '; i++; }
                else if (ch == '/' && next == '*') { inBlock = true; chars[i] = ' '; chars[i + 1] = ' '; i++; }
                else chars[i] = ch;
            }
            return new string(chars);
        }

        private static List<ParsedFnSpan> ParseFnSpans(string normalized, string masked)
        {
            var spans = new List<ParsedFnSpan>();
            var fnHdrRe = new Regex(@"\b(?:private\s+)?fn\s+([A-Za-z_][A-Za-z0-9_]*)\s*\([^)]*\)\s*\{");
            int searchPos = 0;
            while (searchPos < masked.Length)
            {
                var m = fnHdrRe.Match(masked, searchPos);
                if (!m.Success) break;
                string name = m.Groups[1].Value;
                int declStart = m.Index;
                while (declStart > 0 && (normalized[declStart - 1] == ' ' || normalized[declStart - 1] == '\t'))
                    declStart--;
                int openBrace = m.Index + m.Length - 1;
                int depth = 0, closeBrace = -1;
                for (int i = openBrace; i < masked.Length; i++)
                {
                    if (masked[i] == '{') depth++;
                    else if (masked[i] == '}')
                    {
                        depth--;
                        if (depth == 0) { closeBrace = i; break; }
                    }
                }
                if (!string.IsNullOrEmpty(name) && closeBrace > openBrace)
                {
                    spans.Add(new ParsedFnSpan
                    {
                        Name = name,
                        DeclStart = declStart,
                        OpenBraceIdx = openBrace,
                        CloseBraceIdx = closeBrace,
                        BodyMasked = masked.Substring(openBrace + 1, closeBrace - openBrace - 1),
                    });
                    searchPos = closeBrace + 1;
                }
                else
                {
                    searchPos = m.Index + m.Length;
                }
            }
            return spans;
        }

        private static List<string> ExtractLocalCallees(string bodyMasked, HashSet<string> definedSet)
        {
            var callees = new List<string>();
            var matches = Regex.Matches(bodyMasked, @"\b([A-Za-z_][A-Za-z0-9_]*)\s*\(");
            for (int i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                string name = m.Groups[1].Value;
                if (!definedSet.Contains(name)) continue;
                int p = m.Index - 1;
                while (p >= 0 && char.IsWhiteSpace(bodyMasked[p])) p--;
                char prevChar = p >= 0 ? bodyMasked[p] : '\0';
                bool valid = true;
                if (prevChar == ':')
                {
                    valid = false;
                }
                else if (prevChar == '.')
                {
                    int q = p - 1;
                    while (q >= 0 && char.IsWhiteSpace(bodyMasked[q])) q--;
                    valid = q >= 3 &&
                        bodyMasked.Substring(q - 3, 4) == "this" &&
                        (q - 4 < 0 || !(char.IsLetterOrDigit(bodyMasked[q - 4]) || bodyMasked[q - 4] == '_'));
                }
                else if (p >= 1 && bodyMasked[p - 1] == 'f' && bodyMasked[p] == 'n' &&
                    (p - 2 < 0 || !(char.IsLetterOrDigit(bodyMasked[p - 2]) || bodyMasked[p - 2] == '_')))
                {
                    valid = false;
                }
                if (valid && !callees.Contains(name)) callees.Add(name);
            }
            return callees;
        }

        public static StudioMindCallGraphAuditReport AuditCallGraph(string source)
        {
            source ??= string.Empty;
            string normalized = source.Replace("\r\n", "\n");
            var analysis = Analyze(source);
            string codeOnly = StripComments(normalized, out string codeNoStrings, out _);
            string masked = MaskCommentsAndStrings(normalized);
            var spans = ParseFnSpans(normalized, masked);

            var rep = new StudioMindCallGraphAuditReport();
            for (int i = 0; i < spans.Count; i++)
            {
                if (!rep.DefinedFunctions.Contains(spans[i].Name))
                    rep.DefinedFunctions.Add(spans[i].Name);
            }
            var definedSet = new HashSet<string>(rep.DefinedFunctions, StringComparer.Ordinal);
            var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < rep.DefinedFunctions.Count; i++)
                adj[rep.DefinedFunctions[i]] = new List<string>();

            for (int i = 0; i < spans.Count; i++)
            {
                var list = adj[spans[i].Name];
                var callees = ExtractLocalCallees(spans[i].BodyMasked, definedSet);
                for (int j = 0; j < callees.Count; j++)
                    if (!list.Contains(callees[j])) list.Add(callees[j]);
            }

            foreach (var kv in adj) rep.CallEdgeCount += kv.Value.Count;

            if (definedSet.Contains("think"))
            {
                var visited = new HashSet<string>(StringComparer.Ordinal) { "think" };
                var queue = new Queue<string>();
                queue.Enqueue("think");
                while (queue.Count > 0)
                {
                    string cur = queue.Dequeue();
                    rep.ReachableFunctions.Add(cur);
                    var nexts = adj[cur];
                    for (int i = 0; i < nexts.Count; i++)
                    {
                        if (visited.Add(nexts[i])) queue.Enqueue(nexts[i]);
                    }
                }
            }
            var reachSet = new HashSet<string>(rep.ReachableFunctions, StringComparer.Ordinal);
            for (int i = 0; i < rep.DefinedFunctions.Count; i++)
            {
                if (!reachSet.Contains(rep.DefinedFunctions[i]))
                    rep.DeadFunctions.Add(rep.DefinedFunctions[i]);
            }

            var color = new Dictionary<string, int>(StringComparer.Ordinal);
            void DfsCycle(string u)
            {
                color[u] = 1;
                var nexts = adj[u];
                for (int i = 0; i < nexts.Count; i++)
                {
                    string v = nexts[i];
                    color.TryGetValue(v, out int c);
                    if (c == 1) rep.HasRecursion = true;
                    else if (c == 0) DfsCycle(v);
                }
                color[u] = 2;
            }
            for (int i = 0; i < rep.DefinedFunctions.Count; i++)
            {
                string fn = rep.DefinedFunctions[i];
                color.TryGetValue(fn, out int c);
                if (c == 0) DfsCycle(fn);
            }

            if (definedSet.Contains("think"))
            {
                var inPath = new HashSet<string>(StringComparer.Ordinal) { "think" };
                void DfsDepth(string u, int d)
                {
                    if (d > rep.MaxCallDepth) rep.MaxCallDepth = d;
                    var nexts = adj[u];
                    for (int i = 0; i < nexts.Count; i++)
                    {
                        string v = nexts[i];
                        if (inPath.Add(v))
                        {
                            DfsDepth(v, d + 1);
                            inPath.Remove(v);
                        }
                    }
                }
                DfsDepth("think", 0);
            }

            rep.WrittenMemoryKeys.AddRange(analysis.MemoryKeys);
            var readDot = Regex.Matches(codeNoStrings, @"\bthis\.([A-Za-z_][A-Za-z0-9_]*)\b(?!\s*(?:\(|=(?!=)|\+=|-=|\*=|\/=))");
            for (int i = 0; i < readDot.Count; i++)
            {
                string k = readDot[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(k) && !rep.ReadMemoryKeys.Contains(k))
                    rep.ReadMemoryKeys.Add(k);
            }
            var readBracket = Regex.Matches(codeOnly, @"\bthis\s*\[\s*""([^""]+)""\s*\](?!\s*(?:=(?!=)|\+=|-=|\*=|\/=))");
            for (int i = 0; i < readBracket.Count; i++)
            {
                string k = readBracket[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(k) && !rep.ReadMemoryKeys.Contains(k))
                    rep.ReadMemoryKeys.Add(k);
            }

            var readSet = new HashSet<string>(rep.ReadMemoryKeys, StringComparer.Ordinal);
            var writtenSet = new HashSet<string>(rep.WrittenMemoryKeys, StringComparer.Ordinal);
            for (int i = 0; i < rep.WrittenMemoryKeys.Count; i++)
                if (!readSet.Contains(rep.WrittenMemoryKeys[i])) rep.WriteOnlyMemoryKeys.Add(rep.WrittenMemoryKeys[i]);
            for (int i = 0; i < rep.ReadMemoryKeys.Count; i++)
                if (!writtenSet.Contains(rep.ReadMemoryKeys[i])) rep.UninitializedMemoryReads.Add(rep.ReadMemoryKeys[i]);

            rep.CyclomaticComplexity = 1 + analysis.BranchCount + analysis.LoopCount;
            rep.LineToCallCount = Regex.Matches(masked, @"\bline_to\s*\(").Count;

            for (int i = 0; i < rep.DeadFunctions.Count; i++)
                rep.Findings.Add(new StudioMindCallGraphFinding { IsError = false, Code = "DEAD_FUNCTION", Symbol = rep.DeadFunctions[i], Message = $"Helper function `{rep.DeadFunctions[i]}()` is never reached from `think()`." });
            for (int i = 0; i < rep.WriteOnlyMemoryKeys.Count; i++)
                rep.Findings.Add(new StudioMindCallGraphFinding { IsError = false, Code = "WRITE_ONLY_MEMORY_KEY", Symbol = rep.WriteOnlyMemoryKeys[i], Message = $"Memory key `this.{rep.WriteOnlyMemoryKeys[i]}` is written but never read." });
            for (int i = 0; i < rep.UninitializedMemoryReads.Count; i++)
                rep.Findings.Add(new StudioMindCallGraphFinding { IsError = false, Code = "UNINITIALIZED_MEMORY_READ", Symbol = rep.UninitializedMemoryReads[i], Message = $"Memory key `this.{rep.UninitializedMemoryReads[i]}` is read without an explicit write initializer." });
            if (rep.HasRecursion)
                rep.Findings.Add(new StudioMindCallGraphFinding { IsError = true, Code = "RECURSIVE_CALL_CYCLE", Symbol = "think", Message = "Recursive function call cycle detected; sandbox stack/op budgets may fault." });
            if (rep.CyclomaticComplexity > 15)
                rep.Findings.Add(new StudioMindCallGraphFinding { IsError = false, Code = "HIGH_CYCLOMATIC_COMPLEXITY", Symbol = "think", Message = $"Cyclomatic complexity ({rep.CyclomaticComplexity}) exceeds recommended 15 threshold." });

            int score = 100
                - (!analysis.HasThinkFn ? 35 : 0)
                - Math.Min(30, rep.DeadFunctions.Count * 10)
                - Math.Min(20, rep.WriteOnlyMemoryKeys.Count * 6)
                - Math.Min(20, rep.UninitializedMemoryReads.Count * 8)
                - (rep.HasRecursion ? 15 : 0)
                - (rep.CyclomaticComplexity > 15 ? 10 : 0)
                - (analysis.ForbiddenSymbols.Count > 0 ? 25 : 0)
                - (analysis.UnknownCalls.Count > 0 ? 15 : 0);
            rep.QualityScore = Math.Max(0, score);
            rep.QualityGrade = rep.QualityScore >= 90 ? "A" : rep.QualityScore >= 75 ? "B" : rep.QualityScore >= 55 ? "C" : "D";
            return rep;
        }

        public static string PruneDeadFunctions(string source, out List<string> prunedFunctions, out int bytesSaved)
        {
            prunedFunctions = new List<string>();
            bytesSaved = 0;
            source ??= string.Empty;
            var rep = AuditCallGraph(source);
            if (rep.DeadFunctions.Count == 0 || !rep.ReachableFunctions.Contains("think"))
                return source;

            string normalized = source.Replace("\r\n", "\n");
            string masked = MaskCommentsAndStrings(normalized);
            var spans = ParseFnSpans(normalized, masked);
            var deadSet = new HashSet<string>(rep.DeadFunctions, StringComparer.Ordinal);
            var toRemove = new List<ParsedFnSpan>();
            for (int i = 0; i < spans.Count; i++)
                if (deadSet.Contains(spans[i].Name)) toRemove.Add(spans[i]);
            if (toRemove.Count == 0) return source;
            toRemove.Sort((a, b) => b.DeclStart.CompareTo(a.DeclStart));

            string next = normalized;
            for (int i = 0; i < toRemove.Count; i++)
            {
                var sp = toRemove[i];
                int end = sp.CloseBraceIdx + 1;
                while (end < next.Length && (next[end] == ' ' || next[end] == '\t')) end++;
                if (end < next.Length && next[end] == '\n') end++;
                next = next.Substring(0, sp.DeclStart) + next.Substring(end);
            }
            next = Regex.Replace(next, @"\n{3,}", "\n\n").TrimStart('\n');

            int beforeBytes = System.Text.Encoding.UTF8.GetByteCount(source);
            int afterBytes = System.Text.Encoding.UTF8.GetByteCount(next);
            prunedFunctions.AddRange(rep.DeadFunctions);
            bytesSaved = Math.Max(0, beforeBytes - afterBytes);
            return next;
        }
    }
}
