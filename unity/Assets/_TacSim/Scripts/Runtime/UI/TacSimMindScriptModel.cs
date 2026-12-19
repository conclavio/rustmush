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

        // Exact free-function host API registered in crates/tacsim/src/minds/mod.rs:1309-1377.
        public static readonly string[] KnownApis =
        {
            "space", "space_contact", "space_mount", "course", "course_of",
            "arm", "disarm", "startup", "lock", "fire", "emcon", "hold",
            "goto", "goto_off", "helm", "speed", "slots",
            "t_ms", "lands_ms", "decide_ms", "repath_ms", "cell_cm",
            "leash_cells", "station_cells", "screen_half_arc_mdeg", "stand_ticks",
            "exposure_front", "exposure_flank", "exposure_rear", "arrive_cells",
            "blocked", "cover",
            "ranges", "health_permille", "is_dry", "holds_a_hostile", "fight_limit_cm",
            "contact", "best_hostile", "line_to", "terrain_at", "spot_cell",
            "entry_cell", "entry_interior_cell", "far_entry_cell", "stand_off_cell",
            "patrol_step", "hold_arrived", "hold_contains", "hold_advance_arrived",
            "fall_back_to_waypoint", "would_overheat",
            "sin_m", "cos_m", "bearing_to", "range_to", "arc", "stand_off_want",
            "rand", "clamp", "isqrt",
            "trace"
        };

        private static readonly HashSet<string> KnownApiSet = new HashSet<string>(KnownApis, StringComparer.Ordinal);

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

            for (int i = 0; i < KnownApis.Length; i++)
            {
                if (Regex.IsMatch(codeNoStrings, @"\b" + KnownApis[i] + @"\s*\("))
                    analysis.ApiCalls.Add(KnownApis[i]);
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
                if (!string.IsNullOrEmpty(name) &&
                    !isMethodOrModule &&
                    !isFnDecl &&
                    !localFnSet.Contains(name) &&
                    !KnownApiSet.Contains(name) &&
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
                    "// Ground flanker & screen skirmisher doctrine (Class I)",
                    "fn think(v, c) {",
                    "    let stand_off = c.get(\"stand_off_m\");",
                    "    let retreat_hp = c.get(\"retreat_hp\");",
                    "    if health_permille(v) < retreat_hp {",
                    "        this.phase = \"retreat\";",
                    "        fall_back_to_waypoint();",
                    "        trace(\"flanker_fall_back\");",
                    "        return;",
                    "    }",
                    "    let foe = best_hostile(v);",
                    "    if foe != () {",
                    "        this.phase = \"flank\";",
                    "        lock(foe.id);",
                    "        let goal = stand_off_cell(v, foe.id, stand_off);",
                    "        if goal != () { goto(goal); }",
                    "        if !would_overheat(v) { fire(0, 1); }",
                    "        trace(\"flanker_engage\");",
                    "        return;",
                    "    }",
                    "    this.phase = \"screen\";",
                    "    hold();",
                    "}",
                });
            }
            if (string.Equals(kind, "heavy_anchor", StringComparison.OrdinalIgnoreCase))
            {
                return string.Join("\n", new[]
                {
                    "// Armored objective hold anchor doctrine (Class I)",
                    "fn think(v, c) {",
                    "    let hold_rad = c.get(\"hold_radius\");",
                    "    let engage_m = c.get(\"engage_m\");",
                    "    let spot = spot_cell(0);",
                    "    if spot != () && !hold_contains(v, spot, hold_rad) {",
                    "        this.anchored = false;",
                    "        goto(spot);",
                    "        trace(\"anchor_advance\");",
                    "    } else {",
                    "        this.anchored = true;",
                    "        hold();",
                    "    }",
                    "    let foe = best_hostile(v);",
                    "    if foe != () && range_to(v, foe.id) <= engage_m {",
                    "        lock(foe.id);",
                    "        if !would_overheat(v) { fire(0, 1); }",
                    "        trace(\"anchor_fire\");",
                    "    }",
                    "}",
                });
            }
            if (string.Equals(kind, "brawler_kiter", StringComparison.OrdinalIgnoreCase))
            {
                return string.Join("\n", new[]
                {
                    "// Standoff kiter with ammo & emission control doctrine (Class I)",
                    "fn think(v, c) {",
                    "    let stand_off = c.get(\"stand_off_m\");",
                    "    let burst_cap = c.get(\"burst_cap\");",
                    "    if is_dry(v) {",
                    "        this.salvos = 0;",
                    "        fall_back_to_waypoint();",
                    "        trace(\"kiter_winchester\");",
                    "        return;",
                    "    }",
                    "    let foe = best_hostile(v);",
                    "    if foe != () {",
                    "        emcon(true);",
                    "        lock(foe.id);",
                    "        let goal = stand_off_cell(v, foe.id, stand_off);",
                    "        if goal != () { goto(goal); }",
                    "        if range_to(v, foe.id) <= stand_off + 200 {",
                    "            this.salvos = burst_cap;",
                    "            fire(0, burst_cap);",
                    "            trace(\"kiter_salvo\");",
                    "        }",
                    "        return;",
                    "    }",
                    "    emcon(false);",
                    "    hold();",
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
    }
}
