// Semantic JSON Diff engine & Markdown PR Changelog Generator for Content Studio
// Workspace & PR review (Content Studio PR 15).
import type { JsonValue } from "../proto";
import { fullRepoPath, type StagedWorkspaceFile } from "./workspace-pr";

export type SemanticChangeKind = "added" | "removed" | "changed";

export interface SemanticChange {
  path: string;
  kind: SemanticChangeKind;
  before: string;
  after: string;
  numericDelta: number | null;
  summary: string;
}

export interface SemanticDiffReport {
  changes: SemanticChange[];
  truncated: boolean;
  addedCount: number;
  removedCount: number;
  changedCount: number;
}

function isObject(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function formatCompact(v: unknown): string {
  if (v === undefined) return "none";
  if (v === null) return "null";
  if (typeof v === "string") {
    return v.length > 42 ? `"${v.slice(0, 39)}..."` : `"${v}"`;
  }
  if (typeof v === "number" || typeof v === "boolean") return String(v);
  if (Array.isArray(v)) return `[${v.length} items]`;
  if (isObject(v)) {
    const kind = typeof v.kind === "string" ? v.kind : null;
    if (kind) return `{${kind}}`;
    return `{${Object.keys(v).length} keys}`;
  }
  return String(v);
}

/**
 * Recursively diff two JSON documents and return concise, human-readable
 * semantic field changes (ignoring trivial manifest digest churn when other
 * edits are present). `format` prints the values.
 */
export function computeSemanticDiff(
  beforeDoc: JsonValue | null,
  afterDoc: JsonValue | null,
  maxChanges = 80,
  format: (value: unknown) => string = formatCompact,
): SemanticDiffReport {
  const changes: SemanticChange[] = [];
  let truncated = false;

  const push = (c: SemanticChange): void => {
    if (changes.length >= maxChanges) {
      truncated = true;
      return;
    }
    changes.push(c);
  };

  const walk = (before: unknown, after: unknown, path: string): void => {
    if (truncated) return;
    if (before === after) return;

    if (before === undefined || before === null) {
      if (after === undefined || after === null) return;
      const afterStr = format(after);
      push({
        path: path || "$",
        kind: "added",
        before: "",
        after: afterStr,
        numericDelta: null,
        summary: `Added ${path || "document"}: ${afterStr}`,
      });
      return;
    }

    if (after === undefined || after === null) {
      const beforeStr = format(before);
      push({
        path: path || "$",
        kind: "removed",
        before: beforeStr,
        after: "",
        numericDelta: null,
        summary: `Removed ${path || "document"} (was ${beforeStr})`,
      });
      return;
    }

    if (typeof before !== typeof after || Array.isArray(before) !== Array.isArray(after)) {
      const b = format(before);
      const a = format(after);
      push({
        path: path || "$",
        kind: "changed",
        before: b,
        after: a,
        numericDelta: null,
        summary: `Changed ${path}: ${b} -> ${a}`,
      });
      return;
    }

    if (Array.isArray(before) && Array.isArray(after)) {
      const maxLen = Math.max(before.length, after.length);
      for (let i = 0; i < maxLen; i++) {
        if (truncated) return;
        const itemPath = `${path}[${i}]`;
        if (i >= before.length) {
          const a = format(after[i]);
          push({
            path: itemPath,
            kind: "added",
            before: "",
            after: a,
            numericDelta: null,
            summary: `Added ${itemPath}: ${a}`,
          });
        } else if (i >= after.length) {
          const b = format(before[i]);
          push({
            path: itemPath,
            kind: "removed",
            before: b,
            after: "",
            numericDelta: null,
            summary: `Removed ${itemPath} (was ${b})`,
          });
        } else {
          walk(before[i], after[i], itemPath);
        }
      }
      return;
    }

    if (isObject(before) && isObject(after)) {
      const keys = new Set([...Object.keys(before), ...Object.keys(after)]);
      const sorted = [...keys].sort();
      for (const k of sorted) {
        if (truncated) return;
        const nextPath = path ? `${path}.${k}` : k;
        if (!(k in before)) {
          const a = format(after[k]);
          push({
            path: nextPath,
            kind: "added",
            before: "",
            after: a,
            numericDelta: null,
            summary: `Added ${nextPath}: ${a}`,
          });
        } else if (!(k in after)) {
          const b = format(before[k]);
          push({
            path: nextPath,
            kind: "removed",
            before: b,
            after: "",
            numericDelta: null,
            summary: `Removed ${nextPath} (was ${b})`,
          });
        } else {
          walk(before[k], after[k], nextPath);
        }
      }
      return;
    }

    // Primitive value change
    const b = format(before);
    const a = format(after);
    const delta =
      typeof before === "number" &&
      typeof after === "number" &&
      Number.isFinite(before) &&
      Number.isFinite(after)
        ? Math.round((after - before) * 1000) / 1000
        : null;
    const deltaTag =
      delta !== null ? ` (${delta >= 0 ? "+" : ""}${delta})` : "";
    push({
      path: path || "$",
      kind: "changed",
      before: b,
      after: a,
      numericDelta: delta,
      summary: `Changed ${path}: ${b} -> ${a}${deltaTag}`,
    });
  };

  walk(beforeDoc ?? undefined, afterDoc ?? undefined, "");

  let addedCount = 0;
  let removedCount = 0;
  let changedCount = 0;
  for (const c of changes) {
    if (c.kind === "added") addedCount++;
    else if (c.kind === "removed") removedCount++;
    else changedCount++;
  }

  return { changes, truncated, addedCount, removedCount, changedCount };
}

/** Generate a structured Markdown PR body summarizing semantic edits across all staged files. */
export function buildPrMarkdownSummary(files: StagedWorkspaceFile[]): string {
  if (files.length === 0) {
    return "Authored and digest-signed via RustMUSH Content Studio.";
  }
  const lines: string[] = [
    "## Content Studio Change Summary",
    "",
    `Staged ${files.length} content file(s):`,
    "",
  ];
  for (const f of files) {
    const repo = fullRepoPath(f.repoPath);
    const status = f.checked && f.refusals.length === 0 ? "signed" : "draft";
    if (!f.baselineDoc) {
      lines.push(`- **New file** \`${repo}\` (${status})`);
      continue;
    }
    const diff = computeSemanticDiff(f.baselineDoc, f.currentDoc, 12);
    const meaningful = diff.changes.filter((c) => c.path !== "manifest.digest");
    lines.push(
      `- **Updated** \`${repo}\` (${status}, ${meaningful.length} semantic change${meaningful.length === 1 ? "" : "s"}):`,
    );
    for (const ch of meaningful.slice(0, 6)) {
      lines.push(`  - ${ch.summary}`);
    }
    if (meaningful.length > 6 || diff.truncated) {
      lines.push("  - ...(additional changes in diff)");
    }
  }
  return lines.join("\n");
}

export type SemanticHazardCode =
  | "MANIFEST_ID_CHANGED"
  | "VERSION_REGRESSION"
  | "LATCHED_INPLACE_EDIT"
  | "ENTRY_DELETED"
  | "ENTRY_KIND_CHANGED"
  | "HISTORICAL_SNAPSHOT_UNPRESERVED"
  | "REQUIREMENT_REMOVED"
  | "LARGE_NUMERIC_SWING";

export type SemverBumpKind = "none" | "patch" | "minor" | "major";
export type MigrationRiskTier = "low" | "moderate" | "high" | "critical";

export interface SemanticMigrationHazard {
  code: SemanticHazardCode;
  severity: "breaking" | "caution";
  fileId: string;
  repoPath: string;
  path: string;
  message: string;
}

export interface WorkspaceFileChangeClassification {
  fileId: string;
  repoPath: string;
  isNewFile: boolean;
  semverBump: SemverBumpKind;
  addedEntries: string[];
  removedEntries: string[];
  modifiedEntries: string[];
  breakingCount: number;
  cautionCount: number;
  semanticChangeCount: number;
}

export interface WorkspaceBreakingChangeReport {
  fileCount: number;
  newFileCount: number;
  semverBump: SemverBumpKind;
  riskTier: MigrationRiskTier;
  breakingCount: number;
  cautionCount: number;
  totalAddedEntries: number;
  totalRemovedEntries: number;
  totalModifiedEntries: number;
  safetyScore: number;
  grade: "A" | "B" | "C" | "D" | "F";
  safeForFastMerge: boolean;
  files: WorkspaceFileChangeClassification[];
  hazards: SemanticMigrationHazard[];
  reviewerChecklist: string[];
  summary: string;
}

function cmpOrdSem(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function semverRank(b: SemverBumpKind): number {
  if (b === "major") return 3;
  if (b === "minor") return 2;
  if (b === "patch") return 1;
  return 0;
}

function migrationGradeFromScore(score: number): "A" | "B" | "C" | "D" | "F" {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

function extractRequireIds(manifest: Record<string, unknown>): string[] {
  const raw = manifest.requires;
  if (!Array.isArray(raw)) return [];
  const ids: string[] = [];
  for (const item of raw) {
    if (isObject(item) && typeof item.id === "string" && item.id.trim()) {
      const id = item.id.trim();
      if (!ids.includes(id)) ids.push(id);
    }
  }
  return ids.sort(cmpOrdSem);
}

/**
 * Classify staged Content Studio workspace files into SemVer impact (`major`/`minor`/`patch`/`none`),
 * detect breaking migration hazards (deleted entries, kind changes, manifest ID changes,
 * latched in-place edits, version regressions, unpreserved snapshots, dropped requirements,
 * and >=50% numeric balance swings), and generate a tailored PR reviewer checklist.
 */
export function classifyWorkspaceBreakingChanges(
  files: ReadonlyArray<
    Pick<
      StagedWorkspaceFile,
      | "id"
      | "repoPath"
      | "baselineDoc"
      | "currentDoc"
      | "latchedVersion"
      | "preserveHistorical"
    > & { signedDoc?: JsonValue | null }
  >,
): WorkspaceBreakingChangeReport {
  const sortedFiles = [...files].sort((a, b) => cmpOrdSem(a.id, b.id));
  const classifications: WorkspaceFileChangeClassification[] = [];
  const hazards: SemanticMigrationHazard[] = [];

  let newFileCount = 0;
  let totalAddedEntries = 0;
  let totalRemovedEntries = 0;
  let totalModifiedEntries = 0;
  let topSemver: SemverBumpKind = "none";

  for (const f of sortedFiles) {
    const repo = fullRepoPath(f.repoPath);
    const effectiveDoc: JsonValue = f.signedDoc ?? f.currentDoc;
    const baseDoc = f.baselineDoc;
    const addedEntries: string[] = [];
    const removedEntries: string[] = [];
    const modifiedEntries: string[] = [];
    let fileBreaking = 0;
    let fileCaution = 0;

    const pushHazard = (
      code: SemanticHazardCode,
      severity: "breaking" | "caution",
      path: string,
      message: string,
    ): void => {
      if (severity === "breaking") fileBreaking++;
      else fileCaution++;
      hazards.push({ code, severity, fileId: f.id, repoPath: repo, path, message });
    };

    if (!baseDoc) {
      newFileCount++;
      if (isObject(effectiveDoc) && isObject(effectiveDoc.entries)) {
        for (const ek of Object.keys(effectiveDoc.entries).sort(cmpOrdSem)) {
          addedEntries.push(ek);
        }
      }
      totalAddedEntries += addedEntries.length;
      const bump: SemverBumpKind = "minor";
      if (semverRank(bump) > semverRank(topSemver)) topSemver = bump;
      classifications.push({
        fileId: f.id,
        repoPath: repo,
        isNewFile: true,
        semverBump: bump,
        addedEntries,
        removedEntries,
        modifiedEntries,
        breakingCount: 0,
        cautionCount: 0,
        semanticChangeCount: addedEntries.length,
      });
      continue;
    }

    const diff = computeSemanticDiff(baseDoc, effectiveDoc, 200);
    const meaningful = diff.changes.filter((c) => c.path !== "manifest.digest");

    const bRoot = isObject(baseDoc) ? baseDoc : {};
    const aRoot = isObject(effectiveDoc) ? effectiveDoc : {};
    const bMan = isObject(bRoot.manifest) ? bRoot.manifest : {};
    const aMan = isObject(aRoot.manifest) ? aRoot.manifest : {};

    const bId = typeof bMan.id === "string" ? bMan.id.trim() : "";
    const aId = typeof aMan.id === "string" ? aMan.id.trim() : "";
    if (bId && aId && bId !== aId) {
      pushHazard(
        "MANIFEST_ID_CHANGED",
        "breaking",
        "manifest.id",
        `Manifest ID changed from '${bId}' to '${aId}' in '${repo}'.`,
      );
    }

    const bVer = typeof bMan.version === "number" && Number.isFinite(bMan.version) ? Math.round(bMan.version) : 0;
    const aVer = typeof aMan.version === "number" && Number.isFinite(aMan.version) ? Math.round(aMan.version) : 0;
    if (bVer > 0 && aVer > 0 && aVer < bVer) {
      pushHazard(
        "VERSION_REGRESSION",
        "breaking",
        "manifest.version",
        `Manifest version regressed from v${bVer} to v${aVer} in '${repo}'.`,
      );
    }
    if (f.latchedVersion !== null && f.latchedVersion > 0 && meaningful.length > 0) {
      if (aVer <= f.latchedVersion) {
        pushHazard(
          "LATCHED_INPLACE_EDIT",
          "breaking",
          "manifest.version",
          `Latched pack '${f.id}' (v${f.latchedVersion}) edited without bumping manifest.version above v${f.latchedVersion}.`,
        );
      } else if (!f.preserveHistorical) {
        pushHazard(
          "HISTORICAL_SNAPSHOT_UNPRESERVED",
          "caution",
          "manifest.version",
          `Latched pack '${f.id}' bumped to v${aVer} without preserving the historical v${f.latchedVersion} snapshot.`,
        );
      }
    }

    const bReqs = extractRequireIds(bMan);
    const aReqSet = new Set(extractRequireIds(aMan));
    for (const reqId of bReqs) {
      if (!aReqSet.has(reqId)) {
        pushHazard(
          "REQUIREMENT_REMOVED",
          "caution",
          `manifest.requires.${reqId}`,
          `Dropped manifest requirement '${reqId}' from '${repo}'.`,
        );
      }
    }

    const bEntries = isObject(bRoot.entries) ? bRoot.entries : null;
    const aEntries = isObject(aRoot.entries) ? aRoot.entries : null;
    if (bEntries && aEntries) {
      const entryKeys = [...new Set([...Object.keys(bEntries), ...Object.keys(aEntries)])].sort(
        cmpOrdSem,
      );
      for (const ek of entryKeys) {
        const inB = ek in bEntries;
        const inA = ek in aEntries;
        if (!inB && inA) {
          addedEntries.push(ek);
        } else if (inB && !inA) {
          removedEntries.push(ek);
          pushHazard(
            "ENTRY_DELETED",
            "breaking",
            `entries.${ek}`,
            `Deleted entry '${ek}' from '${repo}'.`,
          );
        } else if (inB && inA) {
          const bEnt = isObject(bEntries[ek]) ? bEntries[ek] : {};
          const aEnt = isObject(aEntries[ek]) ? aEntries[ek] : {};
          const bKind = typeof bEnt.kind === "string" ? bEnt.kind.trim() : "";
          const aKind = typeof aEnt.kind === "string" ? aEnt.kind.trim() : "";
          if (bKind && aKind && bKind !== aKind) {
            pushHazard(
              "ENTRY_KIND_CHANGED",
              "breaking",
              `entries.${ek}.kind`,
              `Changed entry '${ek}' kind from '${bKind}' to '${aKind}' in '${repo}'.`,
            );
          }
          const prefix = `entries.${ek}.`;
          const exact = `entries.${ek}`;
          if (meaningful.some((c) => c.path === exact || c.path.startsWith(prefix))) {
            modifiedEntries.push(ek);
          }
        }
      }
    }

    for (const ch of meaningful) {
      if (ch.kind !== "changed" || ch.numericDelta === null || ch.path.startsWith("manifest.")) {
        continue;
      }
      const bNum = Number(ch.before);
      const aNum = Number(ch.after);
      if (Number.isFinite(bNum) && Number.isFinite(aNum) && Math.abs(bNum) >= 1) {
        const rel = Math.abs(aNum - bNum) / Math.abs(bNum);
        if (rel >= 0.5) {
          const pct = Math.round(((aNum - bNum) / Math.abs(bNum)) * 100);
          pushHazard(
            "LARGE_NUMERIC_SWING",
            "caution",
            ch.path,
            `Large numeric swing at '${ch.path}' (${ch.before} -> ${ch.after}, ${pct >= 0 ? "+" : ""}${pct}%).`,
          );
        }
      }
    }

    totalAddedEntries += addedEntries.length;
    totalRemovedEntries += removedEntries.length;
    totalModifiedEntries += modifiedEntries.length;

    const bump: SemverBumpKind =
      fileBreaking > 0
        ? "major"
        : addedEntries.length > 0
          ? "minor"
          : meaningful.length > 0
            ? "patch"
            : "none";
    if (semverRank(bump) > semverRank(topSemver)) topSemver = bump;

    classifications.push({
      fileId: f.id,
      repoPath: repo,
      isNewFile: false,
      semverBump: bump,
      addedEntries,
      removedEntries,
      modifiedEntries,
      breakingCount: fileBreaking,
      cautionCount: fileCaution,
      semanticChangeCount: meaningful.length,
    });
  }

  hazards.sort((a, b) => {
    const sa = a.severity === "breaking" ? 0 : 1;
    const sb = b.severity === "breaking" ? 0 : 1;
    if (sa !== sb) return sa - sb;
    const cc = cmpOrdSem(a.code, b.code);
    if (cc !== 0) return cc;
    const fc = cmpOrdSem(a.fileId, b.fileId);
    if (fc !== 0) return fc;
    return cmpOrdSem(a.path, b.path);
  });

  let breakingCount = 0;
  let cautionCount = 0;
  const seenCodes = new Set<SemanticHazardCode>();
  for (const h of hazards) {
    if (h.severity === "breaking") breakingCount++;
    else cautionCount++;
    seenCodes.add(h.code);
  }

  const penalty = Math.min(100, breakingCount * 24 + cautionCount * 8);
  const safetyScore = Math.max(0, 100 - penalty);
  const grade = migrationGradeFromScore(safetyScore);
  const riskTier: MigrationRiskTier =
    breakingCount >= 2 || safetyScore < 50
      ? "critical"
      : breakingCount >= 1
        ? "high"
        : cautionCount >= 2 || safetyScore < 85
          ? "moderate"
          : "low";

  const reviewerChecklist: string[] = [];
  if (sortedFiles.length > 0) {
    reviewerChecklist.push("Verify digest-signing and schema checks passed for all staged files.");
  }
  if (seenCodes.has("ENTRY_DELETED")) {
    reviewerChecklist.push("Confirm no quests, ports, stations, or Rust bindings reference deleted entries.");
  }
  if (seenCodes.has("ENTRY_KIND_CHANGED")) {
    reviewerChecklist.push("Audit runtime loaders for changed entry kinds.");
  }
  if (seenCodes.has("MANIFEST_ID_CHANGED")) {
    reviewerChecklist.push("Update every downstream manifest.requires referencing the renamed pack id.");
  }
  if (seenCodes.has("VERSION_REGRESSION") || seenCodes.has("LATCHED_INPLACE_EDIT")) {
    reviewerChecklist.push("Bump manifest.version above latched version and preserve historical snapshot.");
  }
  if (seenCodes.has("HISTORICAL_SNAPSHOT_UNPRESERVED")) {
    reviewerChecklist.push("Enable historical snapshot preservation before shipping bumped latched packs.");
  }
  if (seenCodes.has("REQUIREMENT_REMOVED")) {
    reviewerChecklist.push("Confirm removed manifest.requires entries are no longer referenced in pack defs.");
  }
  if (seenCodes.has("LARGE_NUMERIC_SWING")) {
    reviewerChecklist.push("Sanity-check >=50% numeric balance swings for accidental typos.");
  }

  const summary = `Grade ${grade} (${safetyScore}%): SemVer ${topSemver} | Risk ${riskTier} | ${breakingCount} breaking, ${cautionCount} caution across ${sortedFiles.length} file(s)`;

  return {
    fileCount: sortedFiles.length,
    newFileCount,
    semverBump: topSemver,
    riskTier,
    breakingCount,
    cautionCount,
    totalAddedEntries,
    totalRemovedEntries,
    totalModifiedEntries,
    safetyScore,
    grade,
    safeForFastMerge: breakingCount === 0 && cautionCount === 0,
    files: classifications,
    hazards,
    reviewerChecklist,
    summary,
  };
}

/** Format a WorkspaceBreakingChangeReport as a Markdown Migration Risk & Reviewer Checklist block. */
export function formatWorkspaceMigrationMarkdown(report: WorkspaceBreakingChangeReport): string {
  const lines: string[] = [
    "### Migration Risk & SemVer Assessment",
    "",
    `**Summary:** ${report.summary}`,
    "",
    "| File | SemVer | Entries (+/~/-) | Breaking | Caution |",
    "| --- | --- | --- | ---: | ---: |",
  ];
  for (const f of report.files) {
    lines.push(
      `| \`${f.repoPath}\` | ${f.semverBump} | +${f.addedEntries.length}/~${f.modifiedEntries.length}/-${f.removedEntries.length} | ${f.breakingCount} | ${f.cautionCount} |`,
    );
  }
  if (report.hazards.length > 0) {
    lines.push("", "#### Migration Hazards");
    for (const h of report.hazards) {
      lines.push(`- **[${h.severity}] ${h.code}** (\`${h.repoPath}\` :: \`${h.path}\`): ${h.message}`);
    }
  }
  if (report.reviewerChecklist.length > 0) {
    lines.push("", "#### Reviewer Checklist");
    for (const item of report.reviewerChecklist) {
      lines.push(`- [ ] ${item}`);
    }
  }
  return lines.join("\n");
}
