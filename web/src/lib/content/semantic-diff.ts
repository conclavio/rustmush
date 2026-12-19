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
 * edits are present).
 */
export function computeSemanticDiff(
  beforeDoc: JsonValue | null,
  afterDoc: JsonValue | null,
  maxChanges = 80,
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
      const afterStr = formatCompact(after);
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
      const beforeStr = formatCompact(before);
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
      const b = formatCompact(before);
      const a = formatCompact(after);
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
          const a = formatCompact(after[i]);
          push({
            path: itemPath,
            kind: "added",
            before: "",
            after: a,
            numericDelta: null,
            summary: `Added ${itemPath}: ${a}`,
          });
        } else if (i >= after.length) {
          const b = formatCompact(before[i]);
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
          const a = formatCompact(after[k]);
          push({
            path: nextPath,
            kind: "added",
            before: "",
            after: a,
            numericDelta: null,
            summary: `Added ${nextPath}: ${a}`,
          });
        } else if (!(k in after)) {
          const b = formatCompact(before[k]);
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
    const b = formatCompact(before);
    const a = formatCompact(after);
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
