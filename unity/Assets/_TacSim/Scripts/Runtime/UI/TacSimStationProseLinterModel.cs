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

    public sealed class StudioRegionBiomeFinding
    {
        public bool IsError;
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioRegionBiomeAuditReport
    {
        public int GridCols;
        public int GridRows;
        public double ReliefGradePct;
        public int ErrorCount;
        public int WarningCount;
        public int BiomeScore = 100;
        public readonly List<StudioRegionBiomeFinding> Findings = new List<StudioRegionBiomeFinding>();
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
            "android", "gravity plating", "you see",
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

                int descBytes = System.Text.Encoding.UTF8.GetByteCount(desc);
                int shortBytes = System.Text.Encoding.UTF8.GetByteCount(shortDesc);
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
                else if (descBytes > TacSimStationLayoutModel.MaxAtlasTextBytes)
                {
                    report.Findings.Add(new StudioProseLintFinding
                    {
                        IsError = true,
                        RoomId = rm.Id,
                        RoomName = rm.Name,
                        DeckIndex = rm.FloorIndex,
                        Field = "desc",
                        Message = $"Room \"{rm.Name}\" description exceeds mush-atlas limit ({descBytes}/{TacSimStationLayoutModel.MaxAtlasTextBytes} bytes).",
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
                else if (desc.Length > 1200)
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
                if (shortBytes > TacSimStationLayoutModel.MaxAtlasShortDescBytes)
                {
                    report.Findings.Add(new StudioProseLintFinding
                    {
                        IsError = true,
                        RoomId = rm.Id,
                        RoomName = rm.Name,
                        DeckIndex = rm.FloorIndex,
                        Field = "short_desc",
                        Message = $"Room \"{rm.Name}\" short_desc exceeds mush-atlas limit ({shortBytes}/{TacSimStationLayoutModel.MaxAtlasShortDescBytes} bytes).",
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

        // Canonical mush-atlas TerrainClass background surfaces (`crates/mush-atlas/src/terrain.rs`)
        public static readonly string[] ValidRegionSurfaces =
        {
            "regolith", "rock", "ice", "sand", "ground", "rubble",
            "paved", "grass", "road", "floor", "platform", "water",
            "water_deep", "woods_light", "woods_heavy", "wall", "door", "void",
        };

        private static bool IsValidSurface(string surface)
        {
            for (int i = 0; i < ValidRegionSurfaces.Length; i++)
            {
                if (string.Equals(ValidRegionSurfaces[i], surface, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public static StudioRegionBiomeAuditReport AuditRegionBiome(JsonNode def)
        {
            var rep = new StudioRegionBiomeAuditReport();
            if (def == null || !def.IsObject) return rep;

            double x0 = 0, y0 = 0, x1 = 0, y1 = 0;
            var ext = def["extent"].AsArray();
            bool hasExt = ext != null && ext.Count >= 2;
            if (hasExt)
            {
                var p0 = ext[0].AsArray();
                var p1 = ext[1].AsArray();
                if (p0 != null && p0.Count >= 2 && p1 != null && p1.Count >= 2)
                {
                    x0 = p0[0].AsDouble(0);
                    y0 = p0[1].AsDouble(0);
                    x1 = p1[0].AsDouble(0);
                    y1 = p1[1].AsDouble(0);
                }
                else
                {
                    hasExt = false;
                }
            }
            double dx = x1 - x0;
            double dy = y1 - y0;
            if (!hasExt || dx <= 0 || dy <= 0)
            {
                rep.Findings.Add(new StudioRegionBiomeFinding
                {
                    IsError = true,
                    Code = "INVALID_EXTENT",
                    Message = $"Region extent [{x0},{y0}] -> [{x1},{y1}] must have positive width and height.",
                });
            }

            int resCm = def.Int("ground_resolution_cm", 0);
            if (resCm <= 0)
            {
                rep.Findings.Add(new StudioRegionBiomeFinding
                {
                    IsError = true,
                    Code = "INVALID_RESOLUTION",
                    Message = $"ground_resolution_cm ({resCm}) must be positive (standard: 1000 cm).",
                });
            }

            double widthM = Math.Max(0.0, dx);
            double heightM = Math.Max(0.0, dy);
            rep.GridCols = resCm > 0 ? (int)Math.Round((widthM * 100.0) / resCm, MidpointRounding.AwayFromZero) : 0;
            rep.GridRows = resCm > 0 ? (int)Math.Round((heightM * 100.0) / resCm, MidpointRounding.AwayFromZero) : 0;
            if (resCm > 0 && widthM > 0 && heightM > 0 &&
                (((long)Math.Round(widthM * 100.0, MidpointRounding.AwayFromZero)) % resCm != 0 || ((long)Math.Round(heightM * 100.0, MidpointRounding.AwayFromZero)) % resCm != 0))
            {
                rep.Findings.Add(new StudioRegionBiomeFinding
                {
                    IsError = false,
                    Code = "NON_ALIGNED_GRID",
                    Message = $"Extent {widthM}x{heightM}m does not divide evenly by {resCm} cm resolution.",
                });
            }

            var bg = def["background"];
            string surface = bg.IsObject ? bg.Str("surface", string.Empty).Trim() : string.Empty;
            if (!IsValidSurface(surface))
            {
                rep.Findings.Add(new StudioRegionBiomeFinding
                {
                    IsError = false,
                    Code = "UNKNOWN_SURFACE",
                    Message = $"Surface biome \"{surface}\" is not in standard palette.",
                });
            }

            int reliefCm = bg.IsObject ? bg.Int("relief_cm", 0) : 0;
            int periodCm = bg.IsObject ? bg.Int("relief_period_cm", 1000) : 1000;
            if (reliefCm < 0 || periodCm < 100)
            {
                rep.Findings.Add(new StudioRegionBiomeFinding
                {
                    IsError = true,
                    Code = "INVALID_RELIEF_BOUNDS",
                    Message = $"Relief ({reliefCm} cm) must be >= 0 and period ({periodCm} cm) must be >= 100 cm.",
                });
            }

            rep.ReliefGradePct = (periodCm > 0 && reliefCm > 0)
                ? Math.Round((reliefCm / (periodCm * 0.5)) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 0.0;
            if (rep.ReliefGradePct > 45.0)
            {
                rep.Findings.Add(new StudioRegionBiomeFinding
                {
                    IsError = false,
                    Code = "STEEP_BACKGROUND_RELIEF",
                    Message = $"Background relief slope ({rep.ReliefGradePct:0.#}%) exceeds 45% baseline climb envelope.",
                });
            }

            string body = def.Str("body", string.Empty).Trim();
            if (string.IsNullOrEmpty(body))
            {
                rep.Findings.Add(new StudioRegionBiomeFinding
                {
                    IsError = false,
                    Code = "MISSING_BODY_REF",
                    Message = "Region is missing an orbital body identifier.",
                });
            }

            var theme = def["theme"];
            var banned = new List<string>();
            if (theme.IsObject) ContentStudioCatalog.ReadStringList(theme["banned"], banned);
            bool hasYouSee = false;
            for (int i = 0; i < banned.Count; i++)
            {
                if (string.Equals(banned[i].Trim(), "you see", StringComparison.OrdinalIgnoreCase))
                {
                    hasYouSee = true;
                    break;
                }
            }
            string pov = theme.IsObject ? theme.Str("pov_rules", string.Empty).Trim() : string.Empty;
            if (!hasYouSee || string.IsNullOrEmpty(pov))
            {
                rep.Findings.Add(new StudioRegionBiomeFinding
                {
                    IsError = false,
                    Code = "MISSING_THEME_GUARDRAILS",
                    Message = !hasYouSee
                        ? "Theme banned list should include \"you see\" to enforce 2350 narration."
                        : "Theme pov_rules is empty.",
                });
            }

            int errs = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
                if (rep.Findings[i].IsError) errs++;
            rep.ErrorCount = errs;
            rep.WarningCount = rep.Findings.Count - errs;
            rep.BiomeScore = Math.Max(0, 100 - rep.ErrorCount * 22 - rep.WarningCount * 9);
            return rep;
        }

        public static JsonNode NormalizeRegionBiomeBounds(JsonNode docOrDef, out int fixedCount)
        {
            fixedCount = 0;
            if (docOrDef == null || !docOrDef.IsObject) return docOrDef;
            var next = docOrDef.Clone();
            JsonNode def = next;
            if (next["entries"].IsObject)
            {
                foreach (var kv in next["entries"].AsObject())
                {
                    if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "region" && kv.Value["def"].IsObject)
                    {
                        def = kv.Value["def"];
                        break;
                    }
                }
            }

            int fixes = 0;
            double x0 = 0, y0 = 0, x1 = 400, y1 = 400;
            var ext = def["extent"].AsArray();
            bool extValid = false;
            if (ext != null && ext.Count >= 2)
            {
                var p0 = ext[0].AsArray();
                var p1 = ext[1].AsArray();
                if (p0 != null && p0.Count >= 2 && p1 != null && p1.Count >= 2)
                {
                    x0 = p0[0].AsDouble(0);
                    y0 = p0[1].AsDouble(0);
                    x1 = p1[0].AsDouble(400);
                    y1 = p1[1].AsDouble(400);
                    extValid = x1 > x0 && y1 > y0;
                }
            }
            if (!extValid)
            {
                double loX = Math.Min(x0, x1);
                double hiX = Math.Max(x0, x1);
                double loY = Math.Min(y0, y1);
                double hiY = Math.Max(y0, y1);
                if (hiX <= loX) hiX = loX + 400;
                if (hiY <= loY) hiY = loY + 400;
                x0 = loX; y0 = loY; x1 = hiX; y1 = hiY;
                var newExt = JsonNode.NewArray();
                var a0 = JsonNode.NewArray(); a0.Add(JsonNode.FromDouble(loX)); a0.Add(JsonNode.FromDouble(loY));
                var a1 = JsonNode.NewArray(); a1.Add(JsonNode.FromDouble(hiX)); a1.Add(JsonNode.FromDouble(hiY));
                newExt.Add(a0); newExt.Add(a1);
                def["extent"] = newExt;
                fixes++;
            }

            int resCm = def.Int("ground_resolution_cm", 0);
            if (resCm <= 0)
            {
                resCm = 1000;
                def["ground_resolution_cm"] = JsonNode.FromLong(resCm);
                fixes++;
            }

            // Snap non-aligned grid dimensions up to multiples of ground_resolution_cm
            long widthCm = (long)Math.Round((x1 - x0) * 100.0, MidpointRounding.AwayFromZero);
            long heightCm = (long)Math.Round((y1 - y0) * 100.0, MidpointRounding.AwayFromZero);
            if (resCm > 0 && (widthCm % resCm != 0 || heightCm % resCm != 0))
            {
                double alignedW = Math.Ceiling(widthCm / (double)resCm) * (resCm / 100.0);
                double alignedH = Math.Ceiling(heightCm / (double)resCm) * (resCm / 100.0);
                x1 = x0 + alignedW;
                y1 = y0 + alignedH;
                var alignedExt = JsonNode.NewArray();
                var b0 = JsonNode.NewArray(); b0.Add(JsonNode.FromDouble(x0)); b0.Add(JsonNode.FromDouble(y0));
                var b1 = JsonNode.NewArray(); b1.Add(JsonNode.FromDouble(x1)); b1.Add(JsonNode.FromDouble(y1));
                alignedExt.Add(b0); alignedExt.Add(b1);
                def["extent"] = alignedExt;
                fixes++;
            }

            if (!def["background"].IsObject)
                def["background"] = JsonNode.NewObject();
            var bg = def["background"];
            if (!IsValidSurface(bg.Str("surface", string.Empty).Trim()))
            {
                bg["surface"] = JsonNode.FromString("regolith");
                fixes++;
            }
            int periodCm = bg.Int("relief_period_cm", 1000);
            if (periodCm < 100)
            {
                periodCm = 1000;
                bg["relief_period_cm"] = JsonNode.FromLong(periodCm);
                fixes++;
            }
            int reliefCm = bg.Int("relief_cm", 0);
            if (reliefCm < 0)
            {
                reliefCm = 0;
                bg["relief_cm"] = JsonNode.FromLong(0);
                fixes++;
            }
            int maxRelief = (int)Math.Floor(periodCm * 0.5 * 0.45);
            if (reliefCm > maxRelief)
            {
                bg["relief_cm"] = JsonNode.FromLong(maxRelief);
                fixes++;
            }

            if (!def["theme"].IsObject)
                def["theme"] = JsonNode.NewObject();
            var theme = def["theme"];
            if (string.IsNullOrWhiteSpace(theme.Str("name", string.Empty)))
            {
                theme["name"] = JsonNode.FromString("TacSim 2350");
                fixes++;
            }
            var banned = new List<string>();
            ContentStudioCatalog.ReadStringList(theme["banned"], banned);
            bool hasYouSee = false;
            for (int i = 0; i < banned.Count; i++)
            {
                if (string.Equals(banned[i].Trim(), "you see", StringComparison.OrdinalIgnoreCase))
                {
                    hasYouSee = true;
                    break;
                }
            }
            if (!hasYouSee)
            {
                banned.Add("you see");
                var bArr = JsonNode.NewArray();
                for (int i = 0; i < banned.Count; i++) bArr.Add(JsonNode.FromString(banned[i]));
                theme["banned"] = bArr;
                fixes++;
            }
            if (string.IsNullOrWhiteSpace(theme.Str("pov_rules", string.Empty)))
            {
                theme["pov_rules"] = JsonNode.FromString("Present tense, no second person, no \"you see\"; no named NPCs in a room desc.");
                fixes++;
            }

            fixedCount = fixes;
            return fixes > 0 ? next : docOrDef;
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
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
        }

        private static readonly (string Term, string Replacement)[] BannedReplacements =
        {
            ("gravity plating", "spin-deck flooring"),
            ("you see", "ahead lies"),
            ("hyperspace", "deep-corridor transit"),
            ("teleport", "shuttle transfer"),
            ("android", "automaton"),
            ("alien", "unfamiliar"),
            ("warp", "brachistochrone burn"),
            ("ftl", "high-delta-v"),
        };

        private static string TruncateUtf8Bytes(string text, int maxBytes, out bool truncated)
        {
            truncated = false;
            if (string.IsNullOrEmpty(text)) return string.Empty;
            if (System.Text.Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
            truncated = true;
            var sb = new System.Text.StringBuilder(text.Length);
            int used = 0;
            for (int i = 0; i < text.Length; i++)
            {
                int charLen = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                string seg = text.Substring(i, charLen);
                int b = System.Text.Encoding.UTF8.GetByteCount(seg);
                if (used + b > maxBytes) break;
                sb.Append(seg);
                used += b;
                if (charLen == 2) i++;
            }
            return sb.ToString();
        }

        public static string SanitizeProseText(string text, out int replacements)
        {
            replacements = 0;
            if (string.IsNullOrEmpty(text)) return string.Empty;
            string current = text;
            for (int ti = 0; ti < BannedReplacements.Length; ti++)
            {
                string termKey = BannedReplacements[ti].Term;
                string baseRep = BannedReplacements[ti].Replacement;
                string lower = current.ToLowerInvariant();
                int tLen = termKey.Length;
                int cursor = 0;
                var sb = new System.Text.StringBuilder(current.Length + 16);
                bool changed = false;
                while (cursor < current.Length)
                {
                    int idx = lower.IndexOf(termKey, cursor, StringComparison.Ordinal);
                    if (idx < 0)
                    {
                        sb.Append(current, cursor, current.Length - cursor);
                        break;
                    }
                    bool leftOk = idx == 0 || !IsWordChar(current[idx - 1]);
                    int end = idx + tLen;
                    bool rightOk = end >= current.Length || !IsWordChar(current[end]);
                    if (leftOk && rightOk)
                    {
                        sb.Append(current, cursor, idx - cursor);
                        bool cap = termKey != "ftl" && current[idx] >= 'A' && current[idx] <= 'Z';
                        if (cap)
                        {
                            sb.Append(char.ToUpperInvariant(baseRep[0]));
                            sb.Append(baseRep, 1, baseRep.Length - 1);
                        }
                        else
                        {
                            sb.Append(baseRep);
                        }
                        replacements++;
                        changed = true;
                        cursor = end;
                    }
                    else
                    {
                        sb.Append(current, cursor, idx + 1 - cursor);
                        cursor = idx + 1;
                    }
                }
                if (changed) current = sb.ToString();
            }
            return current;
        }

        public static JsonNode AutoSanitizeStationProse(JsonNode doc, out StudioStationProseSanitizeResult result)
        {
            result = new StudioStationProseSanitizeResult();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return doc;
            var clone = doc.Clone();
            var entriesObj = clone["entries"].AsObject();
            var entryIds = new List<string>(entriesObj.Keys);
            entryIds.Sort(StringComparer.Ordinal);

            for (int ei = 0; ei < entryIds.Count; ei++)
            {
                string id = entryIds[ei];
                var raw = entriesObj[id];
                if (raw == null || !raw.IsObject || !string.Equals(raw.Str("kind", string.Empty), "room", StringComparison.Ordinal) || !raw["def"].IsObject)
                    continue;
                var def = raw["def"];
                string roomName = def.Str("name", id).Trim();
                if (string.IsNullOrEmpty(roomName)) roomName = id;
                bool touched = false;

                // 1. desc
                string origDesc = def.ContainsKey("desc") && def["desc"].Kind == JsonKind.String ? def.Str("desc", string.Empty) : string.Empty;
                string nextDesc = SanitizeProseText(origDesc, out int descRep);
                if (descRep > 0)
                {
                    result.TermsReplaced += descRep;
                    touched = true;
                }
                string trimmedDesc = nextDesc.Trim();
                if (trimmedDesc.Length == 0)
                {
                    nextDesc = $"{roomName} occupies a pressurized bay along the station deck, fitted with deck plates and service conduits.";
                    result.StubsFilled++;
                    touched = true;
                }
                else if (trimmedDesc.Length < 24)
                {
                    nextDesc = $"{trimmedDesc} Deck plates and service conduits line the pressurized bay.";
                    result.ShortExpanded++;
                    touched = true;
                }
                nextDesc = TruncateUtf8Bytes(nextDesc, TacSimStationLayoutModel.MaxAtlasTextBytes, out bool descTrunc);
                if (descTrunc)
                {
                    result.TruncatedCount++;
                    touched = true;
                }
                if (!string.Equals(origDesc, nextDesc, StringComparison.Ordinal) || !def.ContainsKey("desc"))
                {
                    def["desc"] = JsonNode.FromString(nextDesc);
                    touched = true;
                }

                // 2. short_desc
                if (def.ContainsKey("short_desc") && def["short_desc"].Kind == JsonKind.String)
                {
                    string origShort = def.Str("short_desc", string.Empty);
                    string nextShort = SanitizeProseText(origShort, out int shortRep);
                    if (shortRep > 0)
                    {
                        result.TermsReplaced += shortRep;
                        touched = true;
                    }
                    nextShort = TruncateUtf8Bytes(nextShort, TacSimStationLayoutModel.MaxAtlasShortDescBytes, out bool shortTrunc);
                    if (shortTrunc)
                    {
                        result.TruncatedCount++;
                        touched = true;
                    }
                    if (!string.Equals(origShort, nextShort, StringComparison.Ordinal))
                    {
                        def["short_desc"] = JsonNode.FromString(nextShort);
                        touched = true;
                    }
                }

                // 3. details
                if (def["details"].IsObject)
                {
                    var detObj = def["details"].AsObject();
                    var detKeys = new List<string>(detObj.Keys);
                    detKeys.Sort(StringComparer.Ordinal);
                    for (int di = 0; di < detKeys.Count; di++)
                    {
                        string dk = detKeys[di];
                        if (detObj[dk] == null || detObj[dk].Kind != JsonKind.String) continue;
                        string origVal = detObj[dk].AsString(string.Empty);
                        string nextVal = SanitizeProseText(origVal, out int detRep);
                        if (detRep > 0)
                        {
                            def["details"][dk] = JsonNode.FromString(nextVal);
                            result.TermsReplaced += detRep;
                            touched = true;
                        }
                    }
                }

                if (touched) result.RoomsTouched++;
            }

            result.TotalFixes = result.TermsReplaced + result.StubsFilled + result.ShortExpanded + result.TruncatedCount;
            return result.TotalFixes > 0 ? clone : doc;
        }
    }

    public sealed class StudioStationProseSanitizeResult
    {
        public int RoomsTouched;
        public int TermsReplaced;
        public int StubsFilled;
        public int ShortExpanded;
        public int TruncatedCount;
        public int TotalFixes;
    }
}
