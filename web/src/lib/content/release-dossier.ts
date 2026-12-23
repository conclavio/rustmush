// Unified Content Studio Release Dossier
// (Content Studio PR 229 — Engine #111).
// Synthesizes 31-Domain Quality Rollup, Baseline-vs-Staged Quality Delta, Cross-Pack
// Reference Consistency, PR Readiness & Dependency DAG Publish Order, and UTF-8 FNV-1a
// file checksums into a single machine-readable JSON Audit Manifest and Reviewer Release
// Notes Markdown.
import type { CatalogData, PackSummary } from "./store";
import {
  buildStagedPrFiles,
  historicalPrFile,
  type PreflightContentPrResponse,
  type StagedWorkspaceFile,
} from "./workspace-pr";
import {
  analyzePrReleaseImpact,
  composeStructuredPrBody,
  suggestPrMetadata,
  type PrReleaseImpactReport,
} from "./pr-readiness";
import {
  analyzeWorkspaceQualityDelta,
  analyzeWorkspaceQualityRollup,
  buildPrQualitySectionMarkdown,
  type WorkspaceQualityDeltaReport,
  type WorkspaceQualityGrade,
  type WorkspaceQualityRollupReport,
} from "./workspace-quality-rollup";
import {
  auditWorkspaceCrossPackRefs,
  type WorkspaceCrossPackAuditReport,
} from "./staged-catalog-overlay";

export const RELEASE_DOSSIER_SCHEMA = "tacsim.content_release_dossier.v1";

export type ReleaseDossierVerdict = "ready" | "needs_review" | "blocked";

export interface ReleaseDossierFileEntry {
  path: string;
  bytes: number;
  fnv1a32: string;
  isHistoricalSnapshot: boolean;
}

export interface WorkspaceReleaseDossier {
  schema: string;
  suggestedTitle: string;
  suggestedBranchSlug: string;
  overallVerdict: ReleaseDossierVerdict;
  releaseScore: number;
  releaseGrade: WorkspaceQualityGrade;
  stagedFilesCount: number;
  payloadFilesCount: number;
  historicalSnapshotsCount: number;
  totalBytes: number;
  publishOrder: string[];
  blockerReasons: string[];
  files: ReleaseDossierFileEntry[];
  rollup: WorkspaceQualityRollupReport;
  delta: WorkspaceQualityDeltaReport;
  crossPack: WorkspaceCrossPackAuditReport;
  impact: PrReleaseImpactReport;
  auditManifestJson: string;
  releaseNotesMarkdown: string;
  summary: string;
}

const UTF8_ENC = new TextEncoder();

function cmpOrdinalDossier(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function roundAwayFromZeroDossier(v: number): number {
  return v >= 0 ? Math.floor(v + 0.5) : -Math.floor(-v + 0.5);
}

function gradeForDossierScore(score: number): WorkspaceQualityGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function verdictLabelDossier(verdict: ReleaseDossierVerdict): string {
  switch (verdict) {
    case "ready":
      return "Ready";
    case "needs_review":
      return "Needs Review";
    case "blocked":
      return "Blocked";
  }
}

function sortJsonKeysDeep(val: unknown): unknown {
  if (Array.isArray(val)) return val.map(sortJsonKeysDeep);
  if (val && typeof val === "object") {
    const rec = val as Record<string, unknown>;
    const out: Record<string, unknown> = {};
    for (const k of Object.keys(rec).sort(cmpOrdinalDossier)) {
      out[k] = sortJsonKeysDeep(rec[k]);
    }
    return out;
  }
  return val;
}

function canonicalizeWireContent(filePath: string, content: string): string {
  if (!filePath.toLowerCase().endsWith(".json")) return content;
  try {
    const parsed = JSON.parse(content) as unknown;
    return JSON.stringify(sortJsonKeysDeep(parsed), null, 2) + "\n";
  } catch {
    return content;
  }
}

/** Deterministic UTF-8 FNV-1a 32-bit lowercase hex digest (Web/Unity twin parity). */
export function computeFnv1a32Hex(text: string): string {
  const bytes = UTF8_ENC.encode(text);
  let hash = 0x811c9dc5;
  for (let i = 0; i < bytes.length; i++) {
    hash ^= bytes[i]!;
    hash = Math.imul(hash, 0x01000193) >>> 0;
  }
  return hash.toString(16).padStart(8, "0");
}

/**
 * Build a complete, deterministic Content Studio Release Dossier combining
 * 31-domain Quality Rollup, Baseline-vs-Staged Quality Delta, Cross-Pack
 * Reference Consistency, PR Readiness/Risk Gates, Dependency DAG Publish Order,
 * machine-readable JSON Audit Manifest, and Reviewer Release Notes Markdown (Engine #111).
 */
export function buildWorkspaceReleaseDossier(
  stagedFiles: readonly StagedWorkspaceFile[],
  catalog: CatalogData | null = null,
  opts?: {
    catalogPacks?: ReadonlyArray<Pick<PackSummary, "id" | "version" | "repo_path">>;
    codeBoundIds?: readonly string[];
    preflight?: PreflightContentPrResponse | null;
    title?: string;
    branchSlug?: string;
  },
): WorkspaceReleaseDossier {
  const sortedStaged = [...stagedFiles].sort((a, b) => cmpOrdinalDossier(a.id, b.id));
  const catalogPacks = opts?.catalogPacks ?? catalog?.packs ?? [];
  const codeBoundIds =
    opts?.codeBoundIds ??
    (catalog?.npcs ?? []).filter((n) => n.code_bound).map((n) => n.entry_id);

  const rollup = analyzeWorkspaceQualityRollup(sortedStaged, catalog);
  const delta = analyzeWorkspaceQualityDelta(sortedStaged, catalog);
  const crossPack = auditWorkspaceCrossPackRefs(sortedStaged, catalog);
  const impact = analyzePrReleaseImpact(
    sortedStaged,
    catalogPacks,
    codeBoundIds,
    opts?.preflight ?? null,
  );
  const suggested = suggestPrMetadata(sortedStaged);
  const suggestedTitle = opts?.title?.trim() || suggested.title;
  const suggestedBranchSlug = opts?.branchSlug?.trim() || suggested.branchSlug;

  // Not by the name: a live pack may be called `recipes-v2.json`.
  const keptCopies = new Set(sortedStaged.map((f) => historicalPrFile(f)?.path));
  const files: ReleaseDossierFileEntry[] = buildStagedPrFiles(sortedStaged)
    .map((wf) => {
      const content = canonicalizeWireContent(wf.path, wf.content);
      return {
        path: wf.path,
        bytes: UTF8_ENC.encode(content).length,
        fnv1a32: computeFnv1a32Hex(content),
        isHistoricalSnapshot: keptCopies.has(wf.path),
      };
    })
    .sort((a, b) => cmpOrdinalDossier(a.path, b.path));
  const historicalSnapshotsCount = files.filter((f) => f.isHistoricalSnapshot).length;
  const totalBytes = files.reduce((acc, f) => acc + f.bytes, 0);

  const blockerReasons: string[] = [];
  if (sortedStaged.length === 0) {
    blockerReasons.push("No staged workspace files to release.");
  }
  for (const g of impact.readiness.gates) {
    if (g.status === "block") {
      blockerReasons.push(`PR Gate [${g.label}]: ${g.detail}`);
    }
  }
  if (rollup.totalErrors > 0) {
    blockerReasons.push(
      `31-Domain Quality Gate: ${rollup.totalErrors} error(s) across ${rollup.blockedFiles} file(s).`,
    );
  }
  if (crossPack.brokenLinksCount > 0) {
    blockerReasons.push(
      `Cross-Pack Consistency: ${crossPack.brokenLinksCount} broken reference(s) detected.`,
    );
  }
  blockerReasons.sort(cmpOrdinalDossier);

  const overallVerdict: ReleaseDossierVerdict =
    blockerReasons.length > 0
      ? "blocked"
      : impact.readiness.verdict === "needs_review" ||
          delta.hasRegressions ||
          rollup.totalWarnings > 0
        ? "needs_review"
        : "ready";

  const weighted = roundAwayFromZeroDossier(
    impact.readiness.score * 0.35 + rollup.overallScore * 0.4 + crossPack.consistencyScore * 0.25,
  );
  const clamped = Math.max(0, Math.min(100, weighted));
  const releaseScore = overallVerdict === "blocked" ? Math.min(clamped, 74) : clamped;
  const releaseGrade = gradeForDossierScore(releaseScore);

  const auditManifestObj = {
    schema: RELEASE_DOSSIER_SCHEMA,
    title: suggestedTitle,
    branchSlug: suggestedBranchSlug,
    verdict: overallVerdict,
    score: releaseScore,
    grade: releaseGrade,
    stagedFilesCount: sortedStaged.length,
    payloadFilesCount: files.length,
    historicalSnapshotsCount,
    totalBytes,
    publishOrder: impact.readiness.publishOrder,
    blockerReasons,
    quality: {
      grade: rollup.overallGrade,
      score: rollup.overallScore,
      auditedFiles: rollup.auditedFiles,
      totalErrors: rollup.totalErrors,
      totalWarnings: rollup.totalWarnings,
    },
    delta: {
      improvedCount: delta.improvedCount,
      regressedCount: delta.regressedCount,
      netScoreDelta: delta.netScoreDelta,
    },
    crossPack: {
      grade: crossPack.grade,
      score: crossPack.consistencyScore,
      totalLinksChecked: crossPack.totalLinksChecked,
      brokenLinksCount: crossPack.brokenLinksCount,
    },
    files,
  };
  const auditManifestJson = JSON.stringify(auditManifestObj, null, 2) + "\n";

  const qualityMd = buildPrQualitySectionMarkdown(rollup, delta);
  const structuredBody = composeStructuredPrBody(
    sortedStaged,
    impact.readiness,
    impact,
    qualityMd,
  );

  const mdLines: string[] = [
    `# Content Studio Release Dossier — ${suggestedTitle}`,
    "",
    `- **Release Verdict:** ${verdictLabelDossier(overallVerdict)} · **Grade ${releaseGrade} (${releaseScore}%)**`,
    `- **Branch Slug:** \`${suggestedBranchSlug}\``,
    `- **Payload:** ${files.length} file(s) (${historicalSnapshotsCount} historical snapshot(s)) · ${totalBytes} bytes`,
    `- **Cross-Pack Consistency:** Grade ${crossPack.grade} (${crossPack.consistencyScore}% · ${crossPack.totalLinksChecked} link(s) checked · ${crossPack.brokenLinksCount} broken)`,
  ];
  if (blockerReasons.length > 0) {
    mdLines.push("", "### Blockers");
    for (const b of blockerReasons) mdLines.push(`- ${b}`);
  }
  if (files.length > 0) {
    mdLines.push(
      "",
      "### Payload Checksums (FNV-1a 32-bit)",
      "",
      "| Source Path | Bytes | Snapshot | FNV-1a 32 |",
      "| :--- | ---: | :---: | :---: |",
    );
    for (const f of files) {
      mdLines.push(
        `| \`${f.path}\` | ${f.bytes} | ${f.isHistoricalSnapshot ? "yes" : "no"} | \`${f.fnv1a32}\` |`,
      );
    }
  }
  if (structuredBody.trim()) {
    mdLines.push("", structuredBody.trim());
  }
  const releaseNotesMarkdown = mdLines.join("\n") + "\n";

  const summary = `Release Dossier Grade ${releaseGrade} ${releaseScore}% (${verdictLabelDossier(overallVerdict)} · ${files.length} payload file(s) · ${totalBytes} B · ${blockerReasons.length} blocker(s))`;

  return {
    schema: RELEASE_DOSSIER_SCHEMA,
    suggestedTitle,
    suggestedBranchSlug,
    overallVerdict,
    releaseScore,
    releaseGrade,
    stagedFilesCount: sortedStaged.length,
    payloadFilesCount: files.length,
    historicalSnapshotsCount,
    totalBytes,
    publishOrder: [...impact.readiness.publishOrder],
    blockerReasons,
    files,
    rollup,
    delta,
    crossPack,
    impact,
    auditManifestJson,
    releaseNotesMarkdown,
    summary,
  };
}

export interface ReleaseDossierSnapshot {
  schema: string;
  title: string;
  branchSlug: string;
  verdict: ReleaseDossierVerdict;
  score: number;
  grade: WorkspaceQualityGrade;
  stagedFilesCount: number;
  payloadFilesCount: number;
  historicalSnapshotsCount: number;
  totalBytes: number;
  blockerReasons: string[];
  qualityErrors: number;
  qualityWarnings: number;
  brokenLinksCount: number;
  files: ReleaseDossierFileEntry[];
}

export type ReleaseDossierFileChangeStatus = "added" | "modified" | "removed";
export type ReleaseDossierVerdictTransition = "promoted" | "unchanged" | "regressed";
export type ReleaseDossierRevisionVerdict = "improved" | "neutral" | "regressed";

export interface ReleaseDossierFileDelta {
  path: string;
  status: ReleaseDossierFileChangeStatus;
  bytesBefore: number;
  bytesAfter: number;
  bytesDelta: number;
  fnv1a32Before: string;
  fnv1a32After: string;
  isHistoricalSnapshot: boolean;
}

export interface ReleaseDossierDiffReport {
  baselineTitle: string;
  candidateTitle: string;
  verdictBefore: ReleaseDossierVerdict;
  verdictAfter: ReleaseDossierVerdict;
  verdictTransition: ReleaseDossierVerdictTransition;
  scoreBefore: number;
  scoreAfter: number;
  scoreDelta: number;
  gradeBefore: WorkspaceQualityGrade;
  gradeAfter: WorkspaceQualityGrade;
  bytesBefore: number;
  bytesAfter: number;
  bytesDelta: number;
  qualityErrorsDelta: number;
  qualityWarningsDelta: number;
  brokenLinksDelta: number;
  addedFilesCount: number;
  modifiedFilesCount: number;
  removedFilesCount: number;
  unchangedFilesCount: number;
  fileChanges: ReleaseDossierFileDelta[];
  resolvedBlockers: string[];
  introducedBlockers: string[];
  persistingBlockers: string[];
  hasChanges: boolean;
  revisionVerdict: ReleaseDossierRevisionVerdict;
  summary: string;
  markdownChangelog: string;
}

function normalizeVerdict(raw: unknown): ReleaseDossierVerdict {
  if (raw === "ready" || raw === "needs_review" || raw === "blocked") return raw;
  return "blocked";
}

function normalizeGrade(raw: unknown, fallbackScore: number): WorkspaceQualityGrade {
  if (raw === "A" || raw === "B" || raw === "C" || raw === "D" || raw === "F") return raw;
  return gradeForDossierScore(fallbackScore);
}

function verdictRank(verdict: ReleaseDossierVerdict): number {
  if (verdict === "ready") return 2;
  if (verdict === "needs_review") return 1;
  return 0;
}

function fmtSignedInt(val: number): string {
  return val > 0 ? `+${val}` : `${val}`;
}

function revisionVerdictLabel(rv: ReleaseDossierRevisionVerdict): string {
  switch (rv) {
    case "improved":
      return "Improved";
    case "regressed":
      return "Regressed";
    case "neutral":
      return "Neutral";
  }
}

/** Extract a lightweight, serializable snapshot from a live WorkspaceReleaseDossier. */
export function toReleaseDossierSnapshot(
  dossier: WorkspaceReleaseDossier,
): ReleaseDossierSnapshot {
  return {
    schema: dossier.schema,
    title: dossier.suggestedTitle,
    branchSlug: dossier.suggestedBranchSlug,
    verdict: dossier.overallVerdict,
    score: dossier.releaseScore,
    grade: dossier.releaseGrade,
    stagedFilesCount: dossier.stagedFilesCount,
    payloadFilesCount: dossier.payloadFilesCount,
    historicalSnapshotsCount: dossier.historicalSnapshotsCount,
    totalBytes: dossier.totalBytes,
    blockerReasons: [...dossier.blockerReasons],
    qualityErrors: dossier.rollup.totalErrors,
    qualityWarnings: dossier.rollup.totalWarnings,
    brokenLinksCount: dossier.crossPack.brokenLinksCount,
    files: dossier.files.map((f) => ({ ...f })),
  };
}

/** Parse a previously exported Release Dossier Audit Manifest JSON into a snapshot for diffing. */
export function parseReleaseDossierManifest(
  manifestJson: string,
): ReleaseDossierSnapshot | null {
  if (!manifestJson || !manifestJson.trim()) return null;
  try {
    const raw = JSON.parse(manifestJson) as Record<string, unknown>;
    if (!raw || typeof raw !== "object" || Array.isArray(raw)) return null;
    const schema = typeof raw.schema === "string" ? raw.schema.trim() : "";
    if (!schema) return null;

    const score = typeof raw.score === "number" && Number.isFinite(raw.score) ? Math.round(raw.score) : 0;
    const qualityObj =
      raw.quality && typeof raw.quality === "object" && !Array.isArray(raw.quality)
        ? (raw.quality as Record<string, unknown>)
        : {};
    const crossObj =
      raw.crossPack && typeof raw.crossPack === "object" && !Array.isArray(raw.crossPack)
        ? (raw.crossPack as Record<string, unknown>)
        : {};
    const blockerReasons = Array.isArray(raw.blockerReasons)
      ? raw.blockerReasons.filter((b): b is string => typeof b === "string").sort(cmpOrdinalDossier)
      : [];
    const files: ReleaseDossierFileEntry[] = Array.isArray(raw.files)
      ? raw.files
          .filter((f): f is Record<string, unknown> => Boolean(f && typeof f === "object" && !Array.isArray(f)))
          .map((f) => ({
            path: typeof f.path === "string" ? f.path : "",
            bytes: typeof f.bytes === "number" && Number.isFinite(f.bytes) ? Math.round(f.bytes) : 0,
            fnv1a32: typeof f.fnv1a32 === "string" ? f.fnv1a32 : "",
            isHistoricalSnapshot: Boolean(f.isHistoricalSnapshot),
          }))
          .filter((f) => f.path.length > 0)
          .sort((a, b) => cmpOrdinalDossier(a.path, b.path))
      : [];

    return {
      schema,
      title: typeof raw.title === "string" ? raw.title : "",
      branchSlug: typeof raw.branchSlug === "string" ? raw.branchSlug : "",
      verdict: normalizeVerdict(raw.verdict),
      score,
      grade: normalizeGrade(raw.grade, score),
      stagedFilesCount:
        typeof raw.stagedFilesCount === "number" && Number.isFinite(raw.stagedFilesCount)
          ? Math.round(raw.stagedFilesCount)
          : 0,
      payloadFilesCount:
        typeof raw.payloadFilesCount === "number" && Number.isFinite(raw.payloadFilesCount)
          ? Math.round(raw.payloadFilesCount)
          : files.length,
      historicalSnapshotsCount:
        typeof raw.historicalSnapshotsCount === "number" && Number.isFinite(raw.historicalSnapshotsCount)
          ? Math.round(raw.historicalSnapshotsCount)
          : files.filter((f) => f.isHistoricalSnapshot).length,
      totalBytes:
        typeof raw.totalBytes === "number" && Number.isFinite(raw.totalBytes)
          ? Math.round(raw.totalBytes)
          : files.reduce((acc, f) => acc + f.bytes, 0),
      blockerReasons,
      qualityErrors:
        typeof qualityObj.totalErrors === "number" && Number.isFinite(qualityObj.totalErrors)
          ? Math.round(qualityObj.totalErrors)
          : 0,
      qualityWarnings:
        typeof qualityObj.totalWarnings === "number" && Number.isFinite(qualityObj.totalWarnings)
          ? Math.round(qualityObj.totalWarnings)
          : 0,
      brokenLinksCount:
        typeof crossObj.brokenLinksCount === "number" && Number.isFinite(crossObj.brokenLinksCount)
          ? Math.round(crossObj.brokenLinksCount)
          : 0,
      files,
    };
  } catch {
    return null;
  }
}

function asDossierSnapshot(
  input: WorkspaceReleaseDossier | ReleaseDossierSnapshot,
): ReleaseDossierSnapshot {
  if ("auditManifestJson" in input) return toReleaseDossierSnapshot(input);
  return input;
}

/**
 * Compare a baseline Release Dossier snapshot against a revised candidate dossier
 * to report gate transitions, score/byte deltas, resolved/introduced blockers,
 * checksum-verified file payload changes, and a reviewer changelog Markdown block.
 */
export function compareReleaseDossiers(
  baselineInput: WorkspaceReleaseDossier | ReleaseDossierSnapshot,
  candidateInput: WorkspaceReleaseDossier | ReleaseDossierSnapshot,
): ReleaseDossierDiffReport {
  const baseline = asDossierSnapshot(baselineInput);
  const candidate = asDossierSnapshot(candidateInput);

  const rankBefore = verdictRank(baseline.verdict);
  const rankAfter = verdictRank(candidate.verdict);
  const verdictTransition: ReleaseDossierVerdictTransition =
    rankAfter > rankBefore ? "promoted" : rankAfter < rankBefore ? "regressed" : "unchanged";

  const scoreDelta = candidate.score - baseline.score;
  const bytesDelta = candidate.totalBytes - baseline.totalBytes;
  const qualityErrorsDelta = candidate.qualityErrors - baseline.qualityErrors;
  const qualityWarningsDelta = candidate.qualityWarnings - baseline.qualityWarnings;
  const brokenLinksDelta = candidate.brokenLinksCount - baseline.brokenLinksCount;

  const baseBlockers = new Set(baseline.blockerReasons);
  const candBlockers = new Set(candidate.blockerReasons);
  const resolvedBlockers: string[] = [];
  const introducedBlockers: string[] = [];
  const persistingBlockers: string[] = [];

  for (const b of baseBlockers) {
    if (candBlockers.has(b)) persistingBlockers.push(b);
    else resolvedBlockers.push(b);
  }
  for (const b of candBlockers) {
    if (!baseBlockers.has(b)) introducedBlockers.push(b);
  }
  resolvedBlockers.sort(cmpOrdinalDossier);
  introducedBlockers.sort(cmpOrdinalDossier);
  persistingBlockers.sort(cmpOrdinalDossier);

  const baseFiles = new Map<string, ReleaseDossierFileEntry>();
  for (const f of baseline.files) baseFiles.set(f.path, f);
  const candFiles = new Map<string, ReleaseDossierFileEntry>();
  for (const f of candidate.files) candFiles.set(f.path, f);

  const allPaths = Array.from(new Set([...baseFiles.keys(), ...candFiles.keys()])).sort(
    cmpOrdinalDossier,
  );
  const fileChanges: ReleaseDossierFileDelta[] = [];
  let addedFilesCount = 0;
  let modifiedFilesCount = 0;
  let removedFilesCount = 0;
  let unchangedFilesCount = 0;

  for (const p of allPaths) {
    const bf = baseFiles.get(p);
    const cf = candFiles.get(p);
    if (!bf && cf) {
      addedFilesCount++;
      fileChanges.push({
        path: p,
        status: "added",
        bytesBefore: 0,
        bytesAfter: cf.bytes,
        bytesDelta: cf.bytes,
        fnv1a32Before: "",
        fnv1a32After: cf.fnv1a32,
        isHistoricalSnapshot: cf.isHistoricalSnapshot,
      });
    } else if (bf && !cf) {
      removedFilesCount++;
      fileChanges.push({
        path: p,
        status: "removed",
        bytesBefore: bf.bytes,
        bytesAfter: 0,
        bytesDelta: -bf.bytes,
        fnv1a32Before: bf.fnv1a32,
        fnv1a32After: "",
        isHistoricalSnapshot: bf.isHistoricalSnapshot,
      });
    } else if (bf && cf) {
      if (bf.fnv1a32 !== cf.fnv1a32 || bf.bytes !== cf.bytes) {
        modifiedFilesCount++;
        fileChanges.push({
          path: p,
          status: "modified",
          bytesBefore: bf.bytes,
          bytesAfter: cf.bytes,
          bytesDelta: cf.bytes - bf.bytes,
          fnv1a32Before: bf.fnv1a32,
          fnv1a32After: cf.fnv1a32,
          isHistoricalSnapshot: cf.isHistoricalSnapshot,
        });
      } else {
        unchangedFilesCount++;
      }
    }
  }

  const hasChanges =
    fileChanges.length > 0 ||
    verdictTransition !== "unchanged" ||
    scoreDelta !== 0 ||
    resolvedBlockers.length > 0 ||
    introducedBlockers.length > 0 ||
    qualityErrorsDelta !== 0 ||
    qualityWarningsDelta !== 0 ||
    brokenLinksDelta !== 0;

  let revisionVerdict: ReleaseDossierRevisionVerdict = "neutral";
  if (
    verdictTransition === "regressed" ||
    introducedBlockers.length > 0 ||
    scoreDelta < 0 ||
    brokenLinksDelta > 0 ||
    qualityErrorsDelta > 0
  ) {
    revisionVerdict = "regressed";
  } else if (
    verdictTransition === "promoted" ||
    resolvedBlockers.length > 0 ||
    scoreDelta > 0 ||
    brokenLinksDelta < 0 ||
    qualityErrorsDelta < 0 ||
    qualityWarningsDelta < 0
  ) {
    revisionVerdict = "improved";
  }

  const revLabel = revisionVerdictLabel(revisionVerdict);
  const summary = `Dossier Diff (${revLabel}): Grade ${baseline.grade} (${baseline.score}%) -> ${candidate.grade} (${candidate.score}%, ${fmtSignedInt(scoreDelta)}) · +${addedFilesCount} / ~${modifiedFilesCount} / -${removedFilesCount} file(s) · Blockers -${resolvedBlockers.length} / +${introducedBlockers.length}`;

  const mdLines: string[] = [
    `### Release Dossier Revision Diff (${revLabel})`,
    "",
    `- **Verdict:** ${verdictLabelDossier(baseline.verdict)} -> ${verdictLabelDossier(candidate.verdict)} (${verdictTransition})`,
    `- **Score:** Grade ${baseline.grade} (${baseline.score}%) -> Grade ${candidate.grade} (${candidate.score}%, ${fmtSignedInt(scoreDelta)})`,
    `- **Payload:** ${baseline.totalBytes} B -> ${candidate.totalBytes} B (${fmtSignedInt(bytesDelta)} B) · +${addedFilesCount} added / ~${modifiedFilesCount} modified / -${removedFilesCount} removed / ${unchangedFilesCount} unchanged`,
    `- **Quality & Links Delta:** errors ${fmtSignedInt(qualityErrorsDelta)} · warnings ${fmtSignedInt(qualityWarningsDelta)} · broken links ${fmtSignedInt(brokenLinksDelta)}`,
  ];
  if (resolvedBlockers.length > 0) {
    mdLines.push("", "#### Resolved Blockers");
    for (const b of resolvedBlockers) mdLines.push(`- [resolved] ${b}`);
  }
  if (introducedBlockers.length > 0) {
    mdLines.push("", "#### Introduced Blockers");
    for (const b of introducedBlockers) mdLines.push(`- [new] ${b}`);
  }
  if (fileChanges.length > 0) {
    mdLines.push(
      "",
      "#### File Payload Changes",
      "",
      "| Status | Source Path | Bytes Delta | Checksum |",
      "| :---: | :--- | ---: | :---: |",
    );
    for (const fc of fileChanges) {
      const ck =
        fc.status === "added"
          ? `\`${fc.fnv1a32After}\``
          : fc.status === "removed"
            ? `\`${fc.fnv1a32Before}\` (removed)`
            : `\`${fc.fnv1a32Before}\` -> \`${fc.fnv1a32After}\``;
      mdLines.push(`| ${fc.status} | \`${fc.path}\` | ${fmtSignedInt(fc.bytesDelta)} B | ${ck} |`);
    }
  }

  return {
    baselineTitle: baseline.title,
    candidateTitle: candidate.title,
    verdictBefore: baseline.verdict,
    verdictAfter: candidate.verdict,
    verdictTransition,
    scoreBefore: baseline.score,
    scoreAfter: candidate.score,
    scoreDelta,
    gradeBefore: baseline.grade,
    gradeAfter: candidate.grade,
    bytesBefore: baseline.totalBytes,
    bytesAfter: candidate.totalBytes,
    bytesDelta,
    qualityErrorsDelta,
    qualityWarningsDelta,
    brokenLinksDelta,
    addedFilesCount,
    modifiedFilesCount,
    removedFilesCount,
    unchangedFilesCount,
    fileChanges,
    resolvedBlockers,
    introducedBlockers,
    persistingBlockers,
    hasChanges,
    revisionVerdict,
    summary,
    markdownChangelog: mdLines.join("\n"),
  };
}
