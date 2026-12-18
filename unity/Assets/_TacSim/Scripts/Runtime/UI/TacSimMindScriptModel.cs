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
        public readonly List<string> ApiCalls = new List<string>();
        public readonly List<string> TraceTags = new List<string>();
        public int EstimatedOps;
        public readonly List<StudioCoreClassFit> CoreFits = new List<StudioCoreClassFit>();
        public string RecommendedClass = "I";
        public readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Pure C# parity static analyzer and Class I / II / III core op-budget estimator for
    /// Rhai tactical mind scripts (`minds/*.rhai`, mirrors `web/src/lib/content/mind-script-editor.ts`).
    /// </summary>
    public static class TacSimMindScriptModel
    {
        private static readonly string[] KnownApis =
        {
            "space_contact", "space_mount", "lock", "fire", "emcon", "hold",
            "trace", "move_to", "stop", "scan", "mine", "dock", "undock", "say", "hail"
        };

        public static StudioMindScriptAnalysis Analyze(string source)
        {
            string text = source ?? string.Empty;
            string normalized = text.Replace("\r\n", "\n");
            string[] lines = normalized.Split('\n');
            int codeLines = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.Length > 0 && !t.StartsWith("//", StringComparison.Ordinal))
                    codeLines++;
            }

            var analysis = new StudioMindScriptAnalysis
            {
                LineCount = lines.Length,
                ByteCount = Encoding.UTF8.GetByteCount(text),
                HasThinkFn = Regex.IsMatch(text, @"\bfn\s+think\s*\("),
                LoopCount = Regex.Matches(text, @"\b(for|while|loop)\b").Count,
                BranchCount = Regex.Matches(text, @"\b(if|else\s+if|switch)\b").Count,
            };

            for (int i = 0; i < KnownApis.Length; i++)
            {
                if (Regex.IsMatch(text, @"\b" + KnownApis[i] + @"\s*\("))
                    analysis.ApiCalls.Add(KnownApis[i]);
            }

            var traceMatches = Regex.Matches(text, @"\btrace\s*\(\s*""([^""]+)""\s*\)");
            for (int i = 0; i < traceMatches.Count; i++)
            {
                string tag = traceMatches[i].Groups[1].Value;
                if (!string.IsNullOrEmpty(tag) && !analysis.TraceTags.Contains(tag))
                    analysis.TraceTags.Add(tag);
            }

            double baseOps = codeLines * 8.0 + analysis.BranchCount * 12.0 + analysis.ApiCalls.Count * 25.0;
            double loopWeight = analysis.LoopCount == 0 ? 1.0 : 1.0 + analysis.LoopCount * 0.85;
            analysis.EstimatedOps = (int)Math.Round(baseOps * loopWeight);

            (string cls, string lbl, int cap, double tick)[] tiers =
            {
                ("I", "Class I (Doctrine)", 1500, 1.0),
                ("II", "Class II (Line)", 3000, 0.5),
                ("III", "Class III (Command)", 4500, 0.25),
            };
            analysis.RecommendedClass = "exceeds";
            for (int i = 0; i < tiers.Length; i++)
            {
                var t = tiers[i];
                double util = Math.Round((analysis.EstimatedOps / (double)t.cap) * 100.0, 1);
                bool fits = analysis.EstimatedOps <= t.cap;
                analysis.CoreFits.Add(new StudioCoreClassFit
                {
                    CoreClass = t.cls,
                    Label = t.lbl,
                    OpsCeiling = t.cap,
                    TickIntervalS = t.tick,
                    UtilizationPct = util,
                    Fits = fits,
                });
                if (fits && analysis.RecommendedClass == "exceeds")
                    analysis.RecommendedClass = t.cls;
            }

            if (!analysis.HasThinkFn)
                analysis.Warnings.Add("Missing required `fn think(v, c)` entry point.");
            if (Regex.IsMatch(text, @"\bloop\s*\{"))
                analysis.Warnings.Add("Unbounded `loop {}` detected; prefer bounded `for` loops.");
            if (analysis.EstimatedOps > 4500)
                analysis.Warnings.Add($"Estimated {analysis.EstimatedOps} ops/think exceeds Class III ceiling (4,500 ops).");

            return analysis;
        }

        public static string BuildStarterTemplate(string kind)
        {
            if (string.Equals(kind, "miner", StringComparison.OrdinalIgnoreCase))
            {
                return "// Automated mining doctrine (Class I)\nfn think(v, c) {\n    for row in v.contacts {\n        if row.relation == \"hostile\" && row.range_m < 2500 {\n            hold();\n            trace(\"miner_threat_evade\");\n            return;\n        }\n    }\n    trace(\"miner_cycle_clear\");\n}";
            }
            if (string.Equals(kind, "escort", StringComparison.OrdinalIgnoreCase))
            {
                return "// Convoy escort doctrine (Class I)\nfn think(v, c) {\n    for row in v.contacts {\n        if row.relation == \"hostile\" && row.reads_dead != true {\n            lock(row.id);\n            fire(\"laser\", 1);\n            trace(\"escort_engage\");\n            return;\n        }\n    }\n}";
            }
            return "// Patrol picket doctrine (Class I)\nfn think(v, c) {\n    for row in v.contacts {\n        if row.relation == \"hostile\" && row.reads_dead != true {\n            emcon(true);\n            lock(row.id);\n            trace(\"picket_lock_hostile\");\n            return;\n        }\n    }\n    hold();\n}";
        }
    }
}
