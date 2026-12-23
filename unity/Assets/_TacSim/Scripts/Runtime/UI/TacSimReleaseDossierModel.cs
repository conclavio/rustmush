// Pure DOM-free Unified Content Studio Release Dossier
// for Unity Content Studio (parity with web/src/lib/content/release-dossier.ts — Engine #111).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioReleaseDossierFileEntry
    {
        public string Path = string.Empty;
        public int Bytes;
        public string Fnv1a32 = string.Empty;
        public bool IsHistoricalSnapshot;
    }

    public sealed class StudioWorkspaceReleaseDossier
    {
        public string Schema = TacSimReleaseDossierModel.ReleaseDossierSchema;
        public string SuggestedTitle = string.Empty;
        public string SuggestedBranchSlug = string.Empty;
        public string OverallVerdict = "ready";
        public int ReleaseScore = 100;
        public string ReleaseGrade = "A";
        public int StagedFilesCount;
        public int PayloadFilesCount;
        public int HistoricalSnapshotsCount;
        public int TotalBytes;
        public readonly List<string> PublishOrder = new List<string>();
        public readonly List<string> BlockerReasons = new List<string>();
        public readonly List<StudioReleaseDossierFileEntry> Files = new List<StudioReleaseDossierFileEntry>();
        public StudioWorkspaceQualityRollupReport Rollup;
        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceQualityDeltaReport Delta;
        public TacSimStagedCatalogOverlayModel.StudioWorkspaceCrossPackAuditReport CrossPack;
        public StudioPrReleaseImpactReport Impact;
        public string AuditManifestJson = string.Empty;
        public string ReleaseNotesMarkdown = string.Empty;
        public string Summary = string.Empty;
    }

    public static class TacSimReleaseDossierModel
    {
        public const string ReleaseDossierSchema = "tacsim.content_release_dossier.v1";

        private static string GradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string VerdictLabel(string verdict)
        {
            switch (verdict)
            {
                case "ready": return "Ready";
                case "needs_review": return "Needs Review";
                default: return "Blocked";
            }
        }

        public static string ComputeFnv1a32Hex(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
            uint hash = 0x811c9dc5u;
            for (int i = 0; i < bytes.Length; i++)
            {
                hash ^= bytes[i];
                unchecked { hash *= 0x01000193u; }
            }
            return hash.ToString("x8");
        }

        public static StudioWorkspaceReleaseDossier BuildWorkspaceReleaseDossier(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog = null,
            IReadOnlyList<StudioPackSummary> catalogPacks = null,
            IReadOnlyList<string> codeBoundIds = null,
            ContentPrPreflightResponse preflight = null,
            string titleOverride = "",
            string branchSlugOverride = "")
        {
            var sortedStaged = new List<StagedContentFile>();
            if (stagedFiles != null) sortedStaged.AddRange(stagedFiles);
            sortedStaged.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));

            var packs = catalogPacks ?? (catalog != null ? catalog.Packs : null);
            List<string> cbIds = null;
            if (codeBoundIds != null)
            {
                cbIds = new List<string>(codeBoundIds);
            }
            else if (catalog != null && catalog.Npcs != null)
            {
                cbIds = new List<string>();
                for (int i = 0; i < catalog.Npcs.Count; i++)
                    if (catalog.Npcs[i].CodeBound) cbIds.Add(catalog.Npcs[i].EntryId);
            }

            var rollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(sortedStaged, catalog);
            var delta = TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(sortedStaged, catalog);
            var crossPack = TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(sortedStaged, catalog);
            var impact = TacSimPrReadinessModel.AnalyzeReleaseImpact(sortedStaged, packs, cbIds, preflight);
            var suggested = TacSimPrReadinessModel.SuggestPrMetadata(sortedStaged);

            string suggestedTitle = !string.IsNullOrWhiteSpace(titleOverride) ? titleOverride.Trim() : suggested.Title;
            string suggestedBranch = !string.IsNullOrWhiteSpace(branchSlugOverride) ? branchSlugOverride.Trim() : suggested.BranchSlug;

            // Not by the name: a live pack may be called `recipes-v2.json`.
            var keptCopies = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < sortedStaged.Count; i++)
                keptCopies.Add(TacSimContentPrCoordinator.KeptCopyPath(sortedStaged[i]) ?? string.Empty);
            var builtWire = TacSimContentPrCoordinator.BuildStagedPrFiles(sortedStaged);
            var wireEntries = new List<StudioReleaseDossierFileEntry>(builtWire.Count);
            for (int i = 0; i < builtWire.Count; i++)
            {
                string wp = builtWire[i].path;
                string wc = builtWire[i].content ?? string.Empty;
                wireEntries.Add(new StudioReleaseDossierFileEntry
                {
                    Path = wp,
                    Bytes = Encoding.UTF8.GetByteCount(wc),
                    Fnv1a32 = ComputeFnv1a32Hex(wc),
                    IsHistoricalSnapshot = keptCopies.Contains(wp),
                });
            }
            wireEntries.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));

            var dossier = new StudioWorkspaceReleaseDossier
            {
                Schema = ReleaseDossierSchema,
                SuggestedTitle = suggestedTitle,
                SuggestedBranchSlug = suggestedBranch,
                StagedFilesCount = sortedStaged.Count,
                PayloadFilesCount = wireEntries.Count,
                Rollup = rollup,
                Delta = delta,
                CrossPack = crossPack,
                Impact = impact,
            };
            dossier.PublishOrder.AddRange(impact.Readiness.PublishOrder);

            for (int i = 0; i < wireEntries.Count; i++)
            {
                var we = wireEntries[i];
                if (we.IsHistoricalSnapshot) dossier.HistoricalSnapshotsCount++;
                dossier.TotalBytes += we.Bytes;
                dossier.Files.Add(we);
            }

            if (sortedStaged.Count == 0)
                dossier.BlockerReasons.Add("No staged workspace files to release.");
            for (int i = 0; i < impact.Readiness.Gates.Count; i++)
            {
                var g = impact.Readiness.Gates[i];
                if (string.Equals(g.Status, "block", StringComparison.Ordinal))
                    dossier.BlockerReasons.Add($"PR Gate [{g.Label}]: {g.Detail}");
            }
            if (rollup.TotalErrors > 0)
                dossier.BlockerReasons.Add($"31-Domain Quality Gate: {rollup.TotalErrors} error(s) across {rollup.BlockedFiles} file(s).");
            if (crossPack.BrokenLinksCount > 0)
                dossier.BlockerReasons.Add($"Cross-Pack Consistency: {crossPack.BrokenLinksCount} broken reference(s) detected.");
            dossier.BlockerReasons.Sort(StringComparer.Ordinal);

            dossier.OverallVerdict = dossier.BlockerReasons.Count > 0
                ? "blocked"
                : (string.Equals(impact.Readiness.Verdict, "needs_review", StringComparison.Ordinal) ||
                   delta.HasRegressions ||
                   rollup.TotalWarnings > 0
                    ? "needs_review"
                    : "ready");

            int weighted = (int)Math.Round(
                impact.Readiness.Score * 0.35 + rollup.OverallScore * 0.4 + crossPack.ConsistencyScore * 0.25,
                MidpointRounding.AwayFromZero);
            int clamped = Math.Max(0, Math.Min(100, weighted));
            dossier.ReleaseScore = dossier.OverallVerdict == "blocked" ? Math.Min(clamped, 74) : clamped;
            dossier.ReleaseGrade = GradeForScore(dossier.ReleaseScore);

            // Build deterministic Audit Manifest JSON
            var pubArr = JsonNode.NewArray();
            for (int i = 0; i < dossier.PublishOrder.Count; i++)
                pubArr.Add(JsonNode.FromString(dossier.PublishOrder[i]));
            var blkArr = JsonNode.NewArray();
            for (int i = 0; i < dossier.BlockerReasons.Count; i++)
                blkArr.Add(JsonNode.FromString(dossier.BlockerReasons[i]));
            var filesArr = JsonNode.NewArray();
            for (int i = 0; i < dossier.Files.Count; i++)
            {
                var fe = JsonNode.NewObject();
                fe["path"] = JsonNode.FromString(dossier.Files[i].Path);
                fe["bytes"] = JsonNode.FromLong(dossier.Files[i].Bytes);
                fe["fnv1a32"] = JsonNode.FromString(dossier.Files[i].Fnv1a32);
                fe["isHistoricalSnapshot"] = JsonNode.FromBool(dossier.Files[i].IsHistoricalSnapshot);
                filesArr.Add(fe);
            }
            var qObj = JsonNode.NewObject();
            qObj["grade"] = JsonNode.FromString(rollup.OverallGrade);
            qObj["score"] = JsonNode.FromLong(rollup.OverallScore);
            qObj["auditedFiles"] = JsonNode.FromLong(rollup.AuditedFiles);
            qObj["totalErrors"] = JsonNode.FromLong(rollup.TotalErrors);
            qObj["totalWarnings"] = JsonNode.FromLong(rollup.TotalWarnings);

            var dObj = JsonNode.NewObject();
            dObj["improvedCount"] = JsonNode.FromLong(delta.ImprovedCount);
            dObj["regressedCount"] = JsonNode.FromLong(delta.RegressedCount);
            dObj["netScoreDelta"] = JsonNode.FromLong(delta.NetScoreDelta);

            var cObj = JsonNode.NewObject();
            cObj["grade"] = JsonNode.FromString(crossPack.Grade);
            cObj["score"] = JsonNode.FromLong(crossPack.ConsistencyScore);
            cObj["totalLinksChecked"] = JsonNode.FromLong(crossPack.TotalLinksChecked);
            cObj["brokenLinksCount"] = JsonNode.FromLong(crossPack.BrokenLinksCount);

            var man = JsonNode.NewObject();
            man["schema"] = JsonNode.FromString(ReleaseDossierSchema);
            man["title"] = JsonNode.FromString(suggestedTitle);
            man["branchSlug"] = JsonNode.FromString(suggestedBranch);
            man["verdict"] = JsonNode.FromString(dossier.OverallVerdict);
            man["score"] = JsonNode.FromLong(dossier.ReleaseScore);
            man["grade"] = JsonNode.FromString(dossier.ReleaseGrade);
            man["stagedFilesCount"] = JsonNode.FromLong(dossier.StagedFilesCount);
            man["payloadFilesCount"] = JsonNode.FromLong(dossier.PayloadFilesCount);
            man["historicalSnapshotsCount"] = JsonNode.FromLong(dossier.HistoricalSnapshotsCount);
            man["totalBytes"] = JsonNode.FromLong(dossier.TotalBytes);
            man["publishOrder"] = pubArr;
            man["blockerReasons"] = blkArr;
            man["quality"] = qObj;
            man["delta"] = dObj;
            man["crossPack"] = cObj;
            man["files"] = filesArr;
            dossier.AuditManifestJson = man.ToPrettyJson() + "\n";

            string qualityMd = TacSimWorkspaceQualityRollupModel.BuildPrQualitySectionMarkdown(rollup, delta);
            string structuredBody = TacSimPrReadinessModel.ComposeStructuredPrBody(sortedStaged, impact.Readiness, impact, qualityMd);

            var md = new StringBuilder();
            md.Append($"# Content Studio Release Dossier — {suggestedTitle}\n\n");
            md.Append($"- **Release Verdict:** {VerdictLabel(dossier.OverallVerdict)} · **Grade {dossier.ReleaseGrade} ({dossier.ReleaseScore}%)**\n");
            md.Append($"- **Branch Slug:** `{suggestedBranch}`\n");
            md.Append($"- **Payload:** {dossier.PayloadFilesCount} file(s) ({dossier.HistoricalSnapshotsCount} historical snapshot(s)) · {dossier.TotalBytes} bytes\n");
            md.Append($"- **Cross-Pack Consistency:** Grade {crossPack.Grade} ({crossPack.ConsistencyScore}% · {crossPack.TotalLinksChecked} link(s) checked · {crossPack.BrokenLinksCount} broken)\n");
            if (dossier.BlockerReasons.Count > 0)
            {
                md.Append("\n### Blockers\n");
                for (int i = 0; i < dossier.BlockerReasons.Count; i++)
                    md.Append($"- {dossier.BlockerReasons[i]}\n");
            }
            if (dossier.Files.Count > 0)
            {
                md.Append("\n### Payload Checksums (FNV-1a 32-bit)\n\n");
                md.Append("| Source Path | Bytes | Snapshot | FNV-1a 32 |\n");
                md.Append("| :--- | ---: | :---: | :---: |\n");
                for (int i = 0; i < dossier.Files.Count; i++)
                {
                    var fe = dossier.Files[i];
                    md.Append($"| `{fe.Path}` | {fe.Bytes} | {(fe.IsHistoricalSnapshot ? "yes" : "no")} | `{fe.Fnv1a32}` |\n");
                }
            }
            if (!string.IsNullOrWhiteSpace(structuredBody))
            {
                md.Append("\n").Append(structuredBody.Trim()).Append("\n");
            }
            dossier.ReleaseNotesMarkdown = md.ToString();
            dossier.Summary = $"Release Dossier Grade {dossier.ReleaseGrade} {dossier.ReleaseScore}% ({VerdictLabel(dossier.OverallVerdict)} · {dossier.PayloadFilesCount} payload file(s) · {dossier.TotalBytes} B · {dossier.BlockerReasons.Count} blocker(s))";
            return dossier;
        }

        private static string NormalizeVerdict(string raw)
        {
            if (raw == "ready" || raw == "needs_review" || raw == "blocked") return raw;
            return "blocked";
        }

        private static string NormalizeGrade(string raw, int fallbackScore)
        {
            if (raw == "A" || raw == "B" || raw == "C" || raw == "D" || raw == "F") return raw;
            return GradeForScore(fallbackScore);
        }

        private static int VerdictRank(string verdict)
        {
            if (verdict == "ready") return 2;
            if (verdict == "needs_review") return 1;
            return 0;
        }

        private static string FmtSigned(int val)
        {
            return val > 0 ? $"+{val}" : val.ToString();
        }

        private static string RevisionVerdictLabel(string rv)
        {
            switch (rv)
            {
                case "improved": return "Improved";
                case "regressed": return "Regressed";
                default: return "Neutral";
            }
        }

        public static StudioReleaseDossierSnapshot ToSnapshot(StudioWorkspaceReleaseDossier dossier)
        {
            var snap = new StudioReleaseDossierSnapshot();
            if (dossier == null) return snap;
            snap.Schema = dossier.Schema ?? ReleaseDossierSchema;
            snap.Title = dossier.SuggestedTitle ?? string.Empty;
            snap.BranchSlug = dossier.SuggestedBranchSlug ?? string.Empty;
            snap.Verdict = NormalizeVerdict(dossier.OverallVerdict);
            snap.Score = dossier.ReleaseScore;
            snap.Grade = NormalizeGrade(dossier.ReleaseGrade, dossier.ReleaseScore);
            snap.StagedFilesCount = dossier.StagedFilesCount;
            snap.PayloadFilesCount = dossier.PayloadFilesCount;
            snap.HistoricalSnapshotsCount = dossier.HistoricalSnapshotsCount;
            snap.TotalBytes = dossier.TotalBytes;
            snap.BlockerReasons.AddRange(dossier.BlockerReasons);
            snap.QualityErrors = dossier.Rollup != null ? dossier.Rollup.TotalErrors : 0;
            snap.QualityWarnings = dossier.Rollup != null ? dossier.Rollup.TotalWarnings : 0;
            snap.BrokenLinksCount = dossier.CrossPack != null ? dossier.CrossPack.BrokenLinksCount : 0;
            for (int i = 0; i < dossier.Files.Count; i++)
            {
                var f = dossier.Files[i];
                snap.Files.Add(new StudioReleaseDossierFileEntry
                {
                    Path = f.Path,
                    Bytes = f.Bytes,
                    Fnv1a32 = f.Fnv1a32,
                    IsHistoricalSnapshot = f.IsHistoricalSnapshot,
                });
            }
            return snap;
        }

        public static StudioReleaseDossierSnapshot ParseReleaseDossierManifest(string manifestJson)
        {
            if (string.IsNullOrWhiteSpace(manifestJson)) return null;
            JsonNode raw;
            try
            {
                raw = JsonNode.Parse(manifestJson);
            }
            catch
            {
                return null;
            }
            if (raw == null || !raw.IsObject) return null;
            string schema = raw.Str("schema", string.Empty).Trim();
            if (string.IsNullOrEmpty(schema)) return null;

            int score = raw.Int("score", 0);
            var snap = new StudioReleaseDossierSnapshot
            {
                Schema = schema,
                Title = raw.Str("title", string.Empty),
                BranchSlug = raw.Str("branchSlug", string.Empty),
                Verdict = NormalizeVerdict(raw.Str("verdict", "blocked")),
                Score = score,
                Grade = NormalizeGrade(raw.Str("grade", string.Empty), score),
                StagedFilesCount = raw.Int("stagedFilesCount", 0),
                QualityErrors = raw["quality"].IsObject ? raw["quality"].Int("totalErrors", 0) : 0,
                QualityWarnings = raw["quality"].IsObject ? raw["quality"].Int("totalWarnings", 0) : 0,
                BrokenLinksCount = raw["crossPack"].IsObject ? raw["crossPack"].Int("brokenLinksCount", 0) : 0,
            };

            var blkArr = raw["blockerReasons"].AsArray();
            if (blkArr != null)
            {
                for (int i = 0; i < blkArr.Count; i++)
                {
                    string bs = blkArr[i].AsString(null);
                    if (bs != null) snap.BlockerReasons.Add(bs);
                }
                snap.BlockerReasons.Sort(StringComparer.Ordinal);
            }

            int histCount = 0;
            int sumBytes = 0;
            var filesArr = raw["files"].AsArray();
            if (filesArr != null)
            {
                for (int i = 0; i < filesArr.Count; i++)
                {
                    var fn = filesArr[i];
                    if (!fn.IsObject) continue;
                    string path = fn.Str("path", string.Empty);
                    if (string.IsNullOrEmpty(path)) continue;
                    int bytes = fn.Int("bytes", 0);
                    bool isHist = fn.Bool("isHistoricalSnapshot", false);
                    if (isHist) histCount++;
                    sumBytes += bytes;
                    snap.Files.Add(new StudioReleaseDossierFileEntry
                    {
                        Path = path,
                        Bytes = bytes,
                        Fnv1a32 = fn.Str("fnv1a32", string.Empty),
                        IsHistoricalSnapshot = isHist,
                    });
                }
                snap.Files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            }

            snap.PayloadFilesCount = raw.ContainsKey("payloadFilesCount") ? raw.Int("payloadFilesCount", snap.Files.Count) : snap.Files.Count;
            snap.HistoricalSnapshotsCount = raw.ContainsKey("historicalSnapshotsCount") ? raw.Int("historicalSnapshotsCount", histCount) : histCount;
            snap.TotalBytes = raw.ContainsKey("totalBytes") ? raw.Int("totalBytes", sumBytes) : sumBytes;
            return snap;
        }

        public static StudioReleaseDossierDiffReport CompareReleaseDossiers(
            StudioWorkspaceReleaseDossier baseline,
            StudioWorkspaceReleaseDossier candidate)
        {
            return CompareReleaseDossiers(ToSnapshot(baseline), ToSnapshot(candidate));
        }

        public static StudioReleaseDossierDiffReport CompareReleaseDossiers(
            StudioReleaseDossierSnapshot baseline,
            StudioReleaseDossierSnapshot candidate)
        {
            var bSnap = baseline ?? new StudioReleaseDossierSnapshot();
            var cSnap = candidate ?? new StudioReleaseDossierSnapshot();

            string vBefore = NormalizeVerdict(bSnap.Verdict);
            string vAfter = NormalizeVerdict(cSnap.Verdict);
            int rBefore = VerdictRank(vBefore);
            int rAfter = VerdictRank(vAfter);
            string transition = rAfter > rBefore ? "promoted" : rAfter < rBefore ? "regressed" : "unchanged";

            string gBefore = NormalizeGrade(bSnap.Grade, bSnap.Score);
            string gAfter = NormalizeGrade(cSnap.Grade, cSnap.Score);

            var rep = new StudioReleaseDossierDiffReport
            {
                BaselineTitle = bSnap.Title ?? string.Empty,
                CandidateTitle = cSnap.Title ?? string.Empty,
                VerdictBefore = vBefore,
                VerdictAfter = vAfter,
                VerdictTransition = transition,
                ScoreBefore = bSnap.Score,
                ScoreAfter = cSnap.Score,
                ScoreDelta = cSnap.Score - bSnap.Score,
                GradeBefore = gBefore,
                GradeAfter = gAfter,
                BytesBefore = bSnap.TotalBytes,
                BytesAfter = cSnap.TotalBytes,
                BytesDelta = cSnap.TotalBytes - bSnap.TotalBytes,
                QualityErrorsDelta = cSnap.QualityErrors - bSnap.QualityErrors,
                QualityWarningsDelta = cSnap.QualityWarnings - bSnap.QualityWarnings,
                BrokenLinksDelta = cSnap.BrokenLinksCount - bSnap.BrokenLinksCount,
            };

            var baseBlk = new HashSet<string>(bSnap.BlockerReasons, StringComparer.Ordinal);
            var candBlk = new HashSet<string>(cSnap.BlockerReasons, StringComparer.Ordinal);
            foreach (var b in baseBlk)
            {
                if (candBlk.Contains(b)) rep.PersistingBlockers.Add(b);
                else rep.ResolvedBlockers.Add(b);
            }
            foreach (var b in candBlk)
            {
                if (!baseBlk.Contains(b)) rep.IntroducedBlockers.Add(b);
            }
            rep.ResolvedBlockers.Sort(StringComparer.Ordinal);
            rep.IntroducedBlockers.Sort(StringComparer.Ordinal);
            rep.PersistingBlockers.Sort(StringComparer.Ordinal);

            var baseFiles = new Dictionary<string, StudioReleaseDossierFileEntry>(StringComparer.Ordinal);
            for (int i = 0; i < bSnap.Files.Count; i++) baseFiles[bSnap.Files[i].Path] = bSnap.Files[i];
            var candFiles = new Dictionary<string, StudioReleaseDossierFileEntry>(StringComparer.Ordinal);
            for (int i = 0; i < cSnap.Files.Count; i++) candFiles[cSnap.Files[i].Path] = cSnap.Files[i];

            var pathSet = new HashSet<string>(baseFiles.Keys, StringComparer.Ordinal);
            foreach (var k in candFiles.Keys) pathSet.Add(k);
            var allPaths = new List<string>(pathSet);
            allPaths.Sort(StringComparer.Ordinal);

            for (int i = 0; i < allPaths.Count; i++)
            {
                string p = allPaths[i];
                bool hasB = baseFiles.TryGetValue(p, out var bf);
                bool hasC = candFiles.TryGetValue(p, out var cf);
                if (!hasB && hasC)
                {
                    rep.AddedFilesCount++;
                    rep.FileChanges.Add(new StudioReleaseDossierFileDelta
                    {
                        Path = p,
                        Status = "added",
                        BytesBefore = 0,
                        BytesAfter = cf.Bytes,
                        BytesDelta = cf.Bytes,
                        Fnv1a32Before = string.Empty,
                        Fnv1a32After = cf.Fnv1a32,
                        IsHistoricalSnapshot = cf.IsHistoricalSnapshot,
                    });
                }
                else if (hasB && !hasC)
                {
                    rep.RemovedFilesCount++;
                    rep.FileChanges.Add(new StudioReleaseDossierFileDelta
                    {
                        Path = p,
                        Status = "removed",
                        BytesBefore = bf.Bytes,
                        BytesAfter = 0,
                        BytesDelta = -bf.Bytes,
                        Fnv1a32Before = bf.Fnv1a32,
                        Fnv1a32After = string.Empty,
                        IsHistoricalSnapshot = bf.IsHistoricalSnapshot,
                    });
                }
                else if (hasB && hasC)
                {
                    if (!string.Equals(bf.Fnv1a32, cf.Fnv1a32, StringComparison.Ordinal) || bf.Bytes != cf.Bytes)
                    {
                        rep.ModifiedFilesCount++;
                        rep.FileChanges.Add(new StudioReleaseDossierFileDelta
                        {
                            Path = p,
                            Status = "modified",
                            BytesBefore = bf.Bytes,
                            BytesAfter = cf.Bytes,
                            BytesDelta = cf.Bytes - bf.Bytes,
                            Fnv1a32Before = bf.Fnv1a32,
                            Fnv1a32After = cf.Fnv1a32,
                            IsHistoricalSnapshot = cf.IsHistoricalSnapshot,
                        });
                    }
                    else
                    {
                        rep.UnchangedFilesCount++;
                    }
                }
            }

            rep.HasChanges =
                rep.FileChanges.Count > 0 ||
                rep.VerdictTransition != "unchanged" ||
                rep.ScoreDelta != 0 ||
                rep.ResolvedBlockers.Count > 0 ||
                rep.IntroducedBlockers.Count > 0 ||
                rep.QualityErrorsDelta != 0 ||
                rep.QualityWarningsDelta != 0 ||
                rep.BrokenLinksDelta != 0;

            if (rep.VerdictTransition == "regressed" ||
                rep.IntroducedBlockers.Count > 0 ||
                rep.ScoreDelta < 0 ||
                rep.BrokenLinksDelta > 0 ||
                rep.QualityErrorsDelta > 0)
            {
                rep.RevisionVerdict = "regressed";
            }
            else if (rep.VerdictTransition == "promoted" ||
                rep.ResolvedBlockers.Count > 0 ||
                rep.ScoreDelta > 0 ||
                rep.BrokenLinksDelta < 0 ||
                rep.QualityErrorsDelta < 0 ||
                rep.QualityWarningsDelta < 0)
            {
                rep.RevisionVerdict = "improved";
            }
            else
            {
                rep.RevisionVerdict = "neutral";
            }

            string revLabel = RevisionVerdictLabel(rep.RevisionVerdict);
            rep.Summary = $"Dossier Diff ({revLabel}): Grade {rep.GradeBefore} ({rep.ScoreBefore}%) -> {rep.GradeAfter} ({rep.ScoreAfter}%, {FmtSigned(rep.ScoreDelta)}) · +{rep.AddedFilesCount} / ~{rep.ModifiedFilesCount} / -{rep.RemovedFilesCount} file(s) · Blockers -{rep.ResolvedBlockers.Count} / +{rep.IntroducedBlockers.Count}";

            var sb = new StringBuilder();
            sb.Append($"### Release Dossier Revision Diff ({revLabel})\n\n");
            sb.Append($"- **Verdict:** {VerdictLabel(rep.VerdictBefore)} -> {VerdictLabel(rep.VerdictAfter)} ({rep.VerdictTransition})\n");
            sb.Append($"- **Score:** Grade {rep.GradeBefore} ({rep.ScoreBefore}%) -> Grade {rep.GradeAfter} ({rep.ScoreAfter}%, {FmtSigned(rep.ScoreDelta)})\n");
            sb.Append($"- **Payload:** {rep.BytesBefore} B -> {rep.BytesAfter} B ({FmtSigned(rep.BytesDelta)} B) · +{rep.AddedFilesCount} added / ~{rep.ModifiedFilesCount} modified / -{rep.RemovedFilesCount} removed / {rep.UnchangedFilesCount} unchanged\n");
            sb.Append($"- **Quality & Links Delta:** errors {FmtSigned(rep.QualityErrorsDelta)} · warnings {FmtSigned(rep.QualityWarningsDelta)} · broken links {FmtSigned(rep.BrokenLinksDelta)}");
            if (rep.ResolvedBlockers.Count > 0)
            {
                sb.Append("\n\n#### Resolved Blockers");
                for (int i = 0; i < rep.ResolvedBlockers.Count; i++)
                    sb.Append($"\n- [resolved] {rep.ResolvedBlockers[i]}");
            }
            if (rep.IntroducedBlockers.Count > 0)
            {
                sb.Append("\n\n#### Introduced Blockers");
                for (int i = 0; i < rep.IntroducedBlockers.Count; i++)
                    sb.Append($"\n- [new] {rep.IntroducedBlockers[i]}");
            }
            if (rep.FileChanges.Count > 0)
            {
                sb.Append("\n\n#### File Payload Changes\n\n");
                sb.Append("| Status | Source Path | Bytes Delta | Checksum |\n");
                sb.Append("| :---: | :--- | ---: | :---: |");
                for (int i = 0; i < rep.FileChanges.Count; i++)
                {
                    var fc = rep.FileChanges[i];
                    string ck = fc.Status == "added"
                        ? $"`{fc.Fnv1a32After}`"
                        : fc.Status == "removed"
                            ? $"`{fc.Fnv1a32Before}` (removed)"
                            : $"`{fc.Fnv1a32Before}` -> `{fc.Fnv1a32After}`";
                    sb.Append($"\n| {fc.Status} | `{fc.Path}` | {FmtSigned(fc.BytesDelta)} B | {ck} |");
                }
            }
            rep.MarkdownChangelog = sb.ToString();
            return rep;
        }
    }

    public sealed class StudioReleaseDossierSnapshot
    {
        public string Schema = TacSimReleaseDossierModel.ReleaseDossierSchema;
        public string Title = string.Empty;
        public string BranchSlug = string.Empty;
        public string Verdict = "blocked";
        public int Score;
        public string Grade = "F";
        public int StagedFilesCount;
        public int PayloadFilesCount;
        public int HistoricalSnapshotsCount;
        public int TotalBytes;
        public readonly List<string> BlockerReasons = new List<string>();
        public int QualityErrors;
        public int QualityWarnings;
        public int BrokenLinksCount;
        public readonly List<StudioReleaseDossierFileEntry> Files = new List<StudioReleaseDossierFileEntry>();
    }

    public sealed class StudioReleaseDossierFileDelta
    {
        public string Path = string.Empty;
        public string Status = "modified"; // "added" | "modified" | "removed"
        public int BytesBefore;
        public int BytesAfter;
        public int BytesDelta;
        public string Fnv1a32Before = string.Empty;
        public string Fnv1a32After = string.Empty;
        public bool IsHistoricalSnapshot;
    }

    public sealed class StudioReleaseDossierDiffReport
    {
        public string BaselineTitle = string.Empty;
        public string CandidateTitle = string.Empty;
        public string VerdictBefore = "blocked";
        public string VerdictAfter = "blocked";
        public string VerdictTransition = "unchanged";
        public int ScoreBefore;
        public int ScoreAfter;
        public int ScoreDelta;
        public string GradeBefore = "F";
        public string GradeAfter = "F";
        public int BytesBefore;
        public int BytesAfter;
        public int BytesDelta;
        public int QualityErrorsDelta;
        public int QualityWarningsDelta;
        public int BrokenLinksDelta;
        public int AddedFilesCount;
        public int ModifiedFilesCount;
        public int RemovedFilesCount;
        public int UnchangedFilesCount;
        public readonly List<StudioReleaseDossierFileDelta> FileChanges = new List<StudioReleaseDossierFileDelta>();
        public readonly List<string> ResolvedBlockers = new List<string>();
        public readonly List<string> IntroducedBlockers = new List<string>();
        public readonly List<string> PersistingBlockers = new List<string>();
        public bool HasChanges;
        public string RevisionVerdict = "neutral"; // "improved" | "neutral" | "regressed"
        public string Summary = string.Empty;
        public string MarkdownChangelog = string.Empty;
    }
}
