using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioProseLintFinding
    {
        public bool IsError;
        public string RoomId = string.Empty;
        public string RoomName = string.Empty;
        public int DeckIndex;
        public string Field = "desc";
        public string MatchedTerm = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioStationProseLintReport
    {
        public int RoomsChecked;
        public int DetailsChecked;
        public int ProseScore = 100;
        public readonly List<StudioProseLintFinding> Findings = new List<StudioProseLintFinding>();
    }

    public sealed class StudioRegionBiomeSummary
    {
        public string Name = string.Empty;
        public string Kind = "surface";
        public string Body = string.Empty;
        public double WidthM;
        public double HeightM;
        public double DatumM;
        public int GroundResolutionCm = 1000;
        public string Surface = "regolith";
        public int ReliefCm;
        public int ReliefPeriodCm = 1000;
        public int Seed = 1;
        public string ThemeName = "TacSim 2350";
        public string PovRules = string.Empty;
        public readonly List<string> BannedTerms = new List<string>();
    }

    /// <summary>
    /// Pure C# parity Station Theme Prose Linter &amp; Region Biome/Theme analyzer
    /// (mirrors `web/src/lib/content/station-prose-linter.ts`).
    /// </summary>
    public static class TacSimStationProseLinterModel
    {
        public static readonly string[] DefaultBannedTerms =
        {
            "warp", "hyperspace", "FTL", "teleport", "alien",
            "android", "gravity plating", "you see", "you feel", "you hear",
        };

        public static List<string> FindBannedTermsInText(string text, IReadOnlyList<string> bannedTerms = null)
        {
            var hits = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return hits;
            var terms = bannedTerms ?? DefaultBannedTerms;
            string lower = text.ToLowerInvariant();
            for (int i = 0; i < terms.Count; i++)
            {
                string raw = terms[i];
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string term = raw.Trim().ToLowerInvariant();
                if (ContainsWholePhrase(lower, term))
                    hits.Add(raw);
            }
            return hits;
        }

        public static StudioStationProseLintReport LintStationProse(
            StationBlueprint blueprint,
            IReadOnlyList<string> bannedTerms = null)
        {
            var report = new StudioStationProseLintReport();
            if (blueprint == null) return report;
            report.RoomsChecked = blueprint.Rooms.Count;

            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                var rm = blueprint.Rooms[i];
                string desc = (rm.Desc ?? string.Empty).Trim();
                string shortDesc = (rm.ShortDesc ?? string.Empty).Trim();

                if (desc.Length == 0)
                {
                    report.Findings.Add(new StudioProseLintFinding
                    {
                        IsError = true,
                        RoomId = rm.Id,
                        RoomName = rm.Name,
                        DeckIndex = rm.FloorIndex,
                        Field = "desc",
                        Message = $"Room \"{rm.Name}\" has an empty prose description.",
                    });
                }
                else if (desc.Length < 24)
                {
                    report.Findings.Add(new StudioProseLintFinding
                    {
                        IsError = false,
                        RoomId = rm.Id,
                        RoomName = rm.Name,
                        DeckIndex = rm.FloorIndex,
                        Field = "desc",
                        Message = $"Room \"{rm.Name}\" description is very short ({desc.Length} chars).",
                    });
                }
                else if (desc.Length > 700)
                {
                    report.Findings.Add(new StudioProseLintFinding
                    {
                        IsError = false,
                        RoomId = rm.Id,
                        RoomName = rm.Name,
                        DeckIndex = rm.FloorIndex,
                        Field = "desc",
                        Message = $"Room \"{rm.Name}\" description is long ({desc.Length} chars).",
                    });
                }

                var descHits = FindBannedTermsInText(desc, bannedTerms);
                for (int h = 0; h < descHits.Count; h++)
                {
                    report.Findings.Add(new StudioProseLintFinding
                    {
                        IsError = true,
                        RoomId = rm.Id,
                        RoomName = rm.Name,
                        DeckIndex = rm.FloorIndex,
                        Field = "desc",
                        MatchedTerm = descHits[h],
                        Message = $"Room \"{rm.Name}\" desc uses banned term \"{descHits[h]}\".",
                    });
                }

                var shortHits = FindBannedTermsInText(shortDesc, bannedTerms);
                for (int h = 0; h < shortHits.Count; h++)
                {
                    report.Findings.Add(new StudioProseLintFinding
                    {
                        IsError = true,
                        RoomId = rm.Id,
                        RoomName = rm.Name,
                        DeckIndex = rm.FloorIndex,
                        Field = "short_desc",
                        MatchedTerm = shortHits[h],
                        Message = $"Room \"{rm.Name}\" short_desc uses banned term \"{shortHits[h]}\".",
                    });
                }

                foreach (var kv in rm.Details)
                {
                    report.DetailsChecked++;
                    var detHits = FindBannedTermsInText(kv.Value, bannedTerms);
                    for (int h = 0; h < detHits.Count; h++)
                    {
                        report.Findings.Add(new StudioProseLintFinding
                        {
                            IsError = true,
                            RoomId = rm.Id,
                            RoomName = rm.Name,
                            DeckIndex = rm.FloorIndex,
                            Field = "detail",
                            MatchedTerm = detHits[h],
                            Message = $"Room \"{rm.Name}\" detail \"{kv.Key}\" uses banned term \"{detHits[h]}\".",
                        });
                    }
                }
            }

            int penalty = 0;
            for (int i = 0; i < report.Findings.Count; i++)
                penalty += report.Findings[i].IsError ? 14 : 6;
            report.ProseScore = Math.Max(0, Math.Min(100, 100 - penalty));
            return report;
        }

        public static StudioRegionBiomeSummary AnalyzeRegionBiome(JsonNode def)
        {
            var res = new StudioRegionBiomeSummary();
            if (def == null || !def.IsObject) return res;
            res.Name = def.Str("name", "Region");
            res.Kind = def.Str("kind", "surface");
            res.Body = def.Str("body", string.Empty);
            res.DatumM = def.Double("datum_m", 0.0);
            res.GroundResolutionCm = def.Int("ground_resolution_cm", 1000);

            var ext = def["extent"].AsArray();
            if (ext != null && ext.Count >= 2)
            {
                var p0 = ext[0].AsArray();
                var p1 = ext[1].AsArray();
                if (p0 != null && p0.Count >= 2 && p1 != null && p1.Count >= 2)
                {
                    res.WidthM = Math.Abs(p1[0].AsDouble(0) - p0[0].AsDouble(0));
                    res.HeightM = Math.Abs(p1[1].AsDouble(0) - p0[1].AsDouble(0));
                }
            }

            var bg = def["background"];
            if (bg.IsObject)
            {
                res.Surface = bg.Str("surface", "regolith");
                res.ReliefCm = bg.Int("relief_cm", 0);
                res.ReliefPeriodCm = bg.Int("relief_period_cm", 1000);
                res.Seed = bg.Int("seed", 1);
            }

            var theme = def["theme"];
            if (theme.IsObject)
            {
                res.ThemeName = theme.Str("name", "TacSim 2350");
                res.PovRules = theme.Str("pov_rules", string.Empty);
                ContentStudioCatalog.ReadStringList(theme["banned"], res.BannedTerms);
            }
            if (res.BannedTerms.Count == 0)
                res.BannedTerms.AddRange(DefaultBannedTerms);
            return res;
        }

        private static bool ContainsWholePhrase(string lowerText, string lowerTerm)
        {
            int idx = 0;
            while ((idx = lowerText.IndexOf(lowerTerm, idx, StringComparison.Ordinal)) >= 0)
            {
                bool leftOk = idx == 0 || !IsWordChar(lowerText[idx - 1]);
                int end = idx + lowerTerm.Length;
                bool rightOk = end >= lowerText.Length || !IsWordChar(lowerText[end]);
                if (leftOk && rightOk) return true;
                idx += lowerTerm.Length;
            }
            return false;
        }

        private static bool IsWordChar(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
        }
    }
}
