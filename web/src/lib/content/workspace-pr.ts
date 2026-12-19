// Multi-file Content Studio Workspace Change Set, Unified Line Diff engine,
// same-origin `/api/content-studio/*` PR client, and offline PR bundle export
// (Content Studio PR 4).
import type { JsonValue } from "../proto";
import { historicalSnapshotPath, newPackRegistrationSnippet } from "./store";

export interface StagedWorkspaceFile {
  id: string;
  repoPath: string;
  baselineDoc: JsonValue | null;
  currentDoc: JsonValue;
  checked: boolean;
  digest: string | null;
  refusals: string[];
  cascade: boolean;
  latchedVersion: number | null;
  preserveHistorical: boolean;
}

export interface DiffLine {
  kind: "context" | "add" | "del" | "meta";
  text: string;
}

export type StagedStatusFilter = "all" | "unsigned" | "refused" | "new" | "cascade";

export function filterStagedFiles(
  files: ReadonlyArray<StagedWorkspaceFile>,
  query: string,
  statusFilter: StagedStatusFilter,
): StagedWorkspaceFile[] {
  const q = query.trim().toLowerCase();
  return files.filter((f) => {
    if (statusFilter === "unsigned" && f.checked && f.refusals.length === 0) return false;
    if (statusFilter === "refused" && f.refusals.length === 0) return false;
    if (statusFilter === "new" && f.baselineDoc !== null) return false;
    if (statusFilter === "cascade" && !f.cascade) return false;
    if (!q) return true;
    return f.id.toLowerCase().includes(q) || fullRepoPath(f.repoPath).toLowerCase().includes(q);
  });
}

export function filterUnifiedDiffLines(
  lines: ReadonlyArray<DiffLine>,
  options: { changesOnly?: boolean; searchQuery?: string } = {},
): DiffLine[] {
  const changesOnly = Boolean(options.changesOnly);
  const needle = (options.searchQuery ?? "").trim().toLowerCase();
  if (!changesOnly && !needle) return [...lines];

  const fileHeaders: DiffLine[] = [];
  const result: DiffLine[] = [];
  let pendingHunkHeader: DiffLine | null = null;
  let hunkLines: DiffLine[] = [];

  const flushHunk = (): void => {
    if (hunkLines.length > 0) {
      if (result.length === 0 && fileHeaders.length > 0) {
        result.push(...fileHeaders);
      }
      if (pendingHunkHeader) result.push(pendingHunkHeader);
      result.push(...hunkLines);
    }
    pendingHunkHeader = null;
    hunkLines = [];
  };

  for (const line of lines) {
    if (line.kind === "meta") {
      if (line.text.startsWith("--- ") || line.text.startsWith("+++ ") || line.text.startsWith("diff ")) {
        if (result.length === 0 && pendingHunkHeader === null && hunkLines.length === 0) {
          fileHeaders.push(line);
        }
      } else if (line.text.startsWith("@@")) {
        flushHunk();
        pendingHunkHeader = line;
      }
      continue;
    }
    if (changesOnly && line.kind === "context") continue;
    if (needle && !line.text.toLowerCase().includes(needle)) continue;
    hunkLines.push(line);
  }
  flushHunk();
  return result;
}

export interface UnifiedDiffSummary {
  path: string;
  added: number;
  removed: number;
  lines: DiffLine[];
}

export interface RepoStatusResponse {
  enabled: boolean;
  base_branch: string;
  head_sha: string | null;
  push_enabled: boolean;
  gh_available: boolean;
  allowlist: string[];
  open_studio_branches: string[];
  max_file_bytes?: number;
  max_pr_files?: number;
}

export interface SubmitContentPrRequest {
  branch_slug: string;
  title: string;
  body: string;
  base_branch?: string;
  dry_run: boolean;
  files: Array<{ path: string; content: string }>;
}

export interface SubmitContentPrResponse {
  ok: boolean;
  dry_run: boolean;
  branch: string;
  base_branch: string;
  base_sha: string;
  commit_sha: string | null;
  files_changed: string[];
  diff: string;
  diff_truncated: boolean;
  pushed: boolean;
  pr_url: string | null;
  next_command: string;
}

export type PreflightFileStatus =
  | "clean"
  | "new_file"
  | "unchanged"
  | "upstream_drift"
  | "invalid";

export interface PreflightPrFile {
  path: string;
  baseline_content?: string;
  baseline_sha256?: string;
  content: string;
}

export interface PreflightContentPrRequest {
  base_branch?: string;
  files: PreflightPrFile[];
}

export interface PreflightFileReport {
  path: string;
  status: PreflightFileStatus;
  upstream_exists: boolean;
  detail: string;
}

export interface StudioBranchSummary {
  branch: string;
  short_sha: string;
  subject: string;
  ahead_of_base: number;
}

export interface PreflightContentPrResponse {
  ok: boolean;
  base_branch: string;
  base_sha: string;
  has_conflicts: boolean;
  has_errors: boolean;
  files: PreflightFileReport[];
  studio_branches: StudioBranchSummary[];
}

export function fullRepoPath(repoPath: string): string {
  const trimmed = repoPath.trim().replace(/\\/g, "/").replace(/^\/+/, "");
  if (
    trimmed.startsWith("crates/tacsim/content/") ||
    trimmed.startsWith("crates/mush-pixel/looks/")
  ) {
    return trimmed;
  }
  return `crates/tacsim/content/${trimmed}`;
}

export function formatCanonicalJson(doc: JsonValue): string {
  return `${JSON.stringify(doc, null, 2)}\n`;
}

function sortJsonKeysDeep(val: JsonValue): JsonValue {
  if (Array.isArray(val)) {
    return val.map((item) => sortJsonKeysDeep(item));
  }
  if (val && typeof val === "object") {
    const out: Record<string, JsonValue> = {};
    for (const k of Object.keys(val).sort()) {
      out[k] = sortJsonKeysDeep((val as Record<string, JsonValue>)[k]!);
    }
    return out;
  }
  return val;
}

/**
 * Serialize a staged baseline document into the exact byte form hashed for
 * `/api/content-studio/preflight` `baseline_sha256` verification:
 * compact key-sorted JSON (matching Rust `serde_json::to_string`) for `.json`
 * files and raw LF-normalized text for `.rhai` scripts.
 */
export function formatBaselineForHash(repoPath: string, doc: JsonValue): string {
  if (repoPath.trim().toLowerCase().endsWith(".rhai")) {
    return formatStagedFileContent(repoPath, doc);
  }
  return JSON.stringify(sortJsonKeysDeep(doc));
}

export async function computeSha256Hex(text: string): Promise<string | null> {
  const subtle = globalThis.crypto?.subtle;
  if (!subtle) return null;
  try {
    const encoded = new TextEncoder().encode(text);
    const digest = await subtle.digest("SHA-256", encoded);
    return Array.from(new Uint8Array(digest))
      .map((b) => b.toString(16).padStart(2, "0"))
      .join("");
  } catch {
    return null;
  }
}

/**
 * Serialize a staged Content Studio document to its exact source-tree file content:
 * extracts raw Rhai text (`doc.source`) for `.rhai` mind-script wrappers and canonical
 * indented JSON for all `.json` packs/looks.
 */
export function formatStagedFileContent(repoPath: string, doc: JsonValue): string {
  if (repoPath.trim().toLowerCase().endsWith(".rhai")) {
    let src = "";
    if (typeof doc === "string") {
      src = doc;
    } else if (doc && typeof doc === "object" && !Array.isArray(doc)) {
      const raw = (doc as Record<string, unknown>).source;
      if (typeof raw === "string") src = raw;
    }
    if (src.length > 0) {
      const normalized = src.replace(/\r\n/g, "\n");
      return normalized.endsWith("\n") ? normalized : `${normalized}\n`;
    }
  }
  return formatCanonicalJson(doc);
}

/** Build the exact repo file payloads (including optional historical snapshots) for `/api/content-studio/pr` or offline export. */
export function buildStagedPrFiles(
  files: ReadonlyArray<StagedWorkspaceFile>,
): Array<{ path: string; content: string }> {
  const out: Array<{ path: string; content: string }> = [];
  for (const f of files) {
    out.push({
      path: fullRepoPath(f.repoPath),
      content: formatStagedFileContent(f.repoPath, f.currentDoc),
    });
    if (f.preserveHistorical && f.baselineDoc && f.latchedVersion !== null) {
      const snapPath = historicalSnapshotPath(f.repoPath, f.latchedVersion);
      out.push({
        path: fullRepoPath(snapPath),
        content: formatStagedFileContent(snapPath, f.baselineDoc),
      });
    }
  }
  return out;
}

/** Build the `/api/content-studio/preflight` payload list, including any preserved historical `-vN` snapshots. */
export function buildPreflightPrFiles(
  files: ReadonlyArray<StagedWorkspaceFile>,
): PreflightPrFile[] {
  const out: PreflightPrFile[] = [];
  for (const f of files) {
    out.push({
      path: fullRepoPath(f.repoPath),
      baseline_content: f.baselineDoc
        ? formatStagedFileContent(f.repoPath, f.baselineDoc)
        : undefined,
      content: formatStagedFileContent(f.repoPath, f.currentDoc),
    });
    if (f.preserveHistorical && f.baselineDoc && f.latchedVersion !== null) {
      const snapPath = historicalSnapshotPath(f.repoPath, f.latchedVersion);
      out.push({
        path: fullRepoPath(snapPath),
        content: formatStagedFileContent(snapPath, f.baselineDoc),
      });
    }
  }
  return out;
}

/**
 * Build a compact `/api/content-studio/preflight` payload list using `baseline_sha256`
 * instead of duplicating full baseline file contents over the 4 MiB wire budget (B-113).
 * Falls back to `baseline_content` if SubtleCrypto is unavailable.
 */
export async function buildPreflightPrFilesAsync(
  files: ReadonlyArray<StagedWorkspaceFile>,
): Promise<PreflightPrFile[]> {
  const out: PreflightPrFile[] = [];
  for (const f of files) {
    const entry: PreflightPrFile = {
      path: fullRepoPath(f.repoPath),
      content: formatStagedFileContent(f.repoPath, f.currentDoc),
    };
    if (f.baselineDoc !== null) {
      const hashInput = formatBaselineForHash(f.repoPath, f.baselineDoc);
      const sha = await computeSha256Hex(hashInput);
      if (sha) {
        entry.baseline_sha256 = sha;
      } else {
        entry.baseline_content = formatStagedFileContent(f.repoPath, f.baselineDoc);
      }
    }
    out.push(entry);
    if (f.preserveHistorical && f.baselineDoc && f.latchedVersion !== null) {
      const snapPath = historicalSnapshotPath(f.repoPath, f.latchedVersion);
      out.push({
        path: fullRepoPath(snapPath),
        content: formatStagedFileContent(snapPath, f.baselineDoc),
      });
    }
  }
  return out;
}

/**
 * Compute a concise unified line diff between two texts using bounded LCS
 * with automatic fallback for very large files.
 */
export function computeUnifiedDiff(
  beforeText: string,
  afterText: string,
  path: string,
  contextLines = 3,
): UnifiedDiffSummary {
  const a = beforeText.replace(/\r\n/g, "\n").split("\n");
  const b = afterText.replace(/\r\n/g, "\n").split("\n");
  if (a.length > 0 && a[a.length - 1] === "") a.pop();
  if (b.length > 0 && b[b.length - 1] === "") b.pop();

  // Trim identical prefix/suffix first so LCS matrix stays tiny for JSON edits
  let prefix = 0;
  while (prefix < a.length && prefix < b.length && a[prefix] === b[prefix]) {
    prefix++;
  }
  let suffix = 0;
  while (
    suffix < a.length - prefix &&
    suffix < b.length - prefix &&
    a[a.length - 1 - suffix] === b[b.length - 1 - suffix]
  ) {
    suffix++;
  }

  const midA = a.slice(prefix, a.length - suffix);
  const midB = b.slice(prefix, b.length - suffix);
  if (midA.length === 0 && midB.length === 0) {
    return { path, added: 0, removed: 0, lines: [] };
  }

  const rawOps: DiffLine[] = [];
  for (let i = Math.max(0, prefix - contextLines); i < prefix; i++) {
    rawOps.push({ kind: "context", text: ` ${a[i]}` });
  }

  let added = 0;
  let removed = 0;

  // Bounded LCS on changed middle slice (max 400x400 cells ~ 160k ops)
  if (midA.length * midB.length <= 160_000) {
    const n = midA.length;
    const m = midB.length;
    const dp: Int32Array[] = Array.from({ length: n + 1 }, () => new Int32Array(m + 1));
    for (let i = n - 1; i >= 0; i--) {
      const row = dp[i]!;
      const nextRow = dp[i + 1]!;
      for (let j = m - 1; j >= 0; j--) {
        if (midA[i] === midB[j]) {
          row[j] = nextRow[j + 1]! + 1;
        } else {
          row[j] = Math.max(nextRow[j]!, row[j + 1]!);
        }
      }
    }
    let i = 0;
    let j = 0;
    while (i < n && j < m) {
      if (midA[i] === midB[j]) {
        rawOps.push({ kind: "context", text: ` ${midA[i]}` });
        i++;
        j++;
      } else if (dp[i + 1]![j]! >= dp[i]![j + 1]!) {
        rawOps.push({ kind: "del", text: `-${midA[i]}` });
        removed++;
        i++;
      } else {
        rawOps.push({ kind: "add", text: `+${midB[j]}` });
        added++;
        j++;
      }
    }
    while (i < n) {
      rawOps.push({ kind: "del", text: `-${midA[i]}` });
      removed++;
      i++;
    }
    while (j < m) {
      rawOps.push({ kind: "add", text: `+${midB[j]}` });
      added++;
      j++;
    }
  } else {
    for (const line of midA) {
      rawOps.push({ kind: "del", text: `-${line}` });
      removed++;
    }
    for (const line of midB) {
      rawOps.push({ kind: "add", text: `+${line}` });
      added++;
    }
  }

  for (let i = 0; i < Math.min(contextLines, suffix); i++) {
    rawOps.push({ kind: "context", text: ` ${a[a.length - suffix + i]}` });
  }

  const lines: DiffLine[] = [
    { kind: "meta", text: `--- a/${fullRepoPath(path)}` },
    { kind: "meta", text: `+++ b/${fullRepoPath(path)}` },
    {
      kind: "meta",
      text: `@@ -${prefix + 1},${midA.length} +${prefix + 1},${midB.length} @@`,
    },
    ...rawOps,
  ];
  return { path, added, removed, lines };
}

/** Multi-file staged workspace shared across all Content Studio tabs. */
export class ContentWorkspace {
  #files = new Map<string, StagedWorkspaceFile>();

  stageEdit(
    id: string,
    repoPath: string,
    baselineDoc: JsonValue | null,
    currentDoc: JsonValue,
    latchedVersion: number | null = null,
  ): void {
    const existing = this.#files.get(id);
    this.#files.set(id, {
      id,
      repoPath,
      baselineDoc: existing ? existing.baselineDoc : baselineDoc,
      currentDoc: JSON.parse(JSON.stringify(currentDoc)) as JsonValue,
      checked: false,
      digest: null,
      refusals: [],
      cascade: false,
      latchedVersion: existing ? existing.latchedVersion : latchedVersion,
      preserveHistorical: existing?.preserveHistorical ?? false,
    });
  }

  markChecked(
    id: string,
    repoPath: string,
    signedDoc: JsonValue | null,
    digest: string | null,
    refusals: string[],
    cascadePacks: JsonValue[],
  ): void {
    const existing = this.#files.get(id);
    if (existing) {
      if (signedDoc !== null) {
        existing.currentDoc = JSON.parse(JSON.stringify(signedDoc)) as JsonValue;
      }
      existing.checked = refusals.length === 0;
      existing.digest = digest;
      existing.refusals = [...refusals];
    }
    for (const rawDep of cascadePacks) {
      if (!rawDep || typeof rawDep !== "object" || Array.isArray(rawDep)) continue;
      const dep = rawDep as Record<string, unknown>;
      const depId = typeof dep.id === "string" ? dep.id : "";
      const depPath = typeof dep.repo_path === "string" ? dep.repo_path : "";
      const depDigest = typeof dep.digest === "string" ? dep.digest : null;
      const depPack = dep.pack as JsonValue | undefined;
      const depBaseline =
        dep.baseline && typeof dep.baseline === "object"
          ? (JSON.parse(JSON.stringify(dep.baseline)) as JsonValue)
          : null;
      if (!depId || !depPath || !depPack) continue;
      const prev = this.#files.get(depId);
      if (prev && !prev.cascade) {
        // B-69: preserve author's staged edits on dependent pack; only merge the bumped
        // requires pin and version floor from the cascade entry, then mark unsigned so it
        // is re-signed with the author's edits intact.
        const merged = mergeCascadeRequiresIntoDraft(prev.currentDoc, depPack, id);
        this.#files.set(depId, {
          ...prev,
          repoPath: prev.repoPath || depPath,
          baselineDoc: prev.baselineDoc ?? depBaseline,
          currentDoc: merged,
          checked: false,
          digest: null,
          refusals: [],
          cascade: false,
        });
      } else {
        this.#files.set(depId, {
          id: depId,
          repoPath: depPath,
          baselineDoc: prev?.baselineDoc ?? depBaseline,
          currentDoc: JSON.parse(JSON.stringify(depPack)) as JsonValue,
          checked: true,
          digest: depDigest,
          refusals: [],
          cascade: true,
          latchedVersion: prev?.latchedVersion ?? null,
          preserveHistorical: prev?.preserveHistorical ?? false,
        });
      }
    }
  }

  setPreserveHistorical(id: string, preserve: boolean): void {
    const entry = this.#files.get(id);
    if (entry) entry.preserveHistorical = preserve;
  }

  revert(id: string): StagedWorkspaceFile | null {
    const entry = this.#files.get(id) ?? null;
    this.#files.delete(id);
    return entry;
  }

  clear(): void {
    this.#files.clear();
  }

  get(id: string): StagedWorkspaceFile | undefined {
    return this.#files.get(id);
  }

  list(): StagedWorkspaceFile[] {
    return Array.from(this.#files.values()).sort((a, b) => a.repoPath.localeCompare(b.repoPath));
  }

  get count(): number {
    return this.#files.size;
  }

  /** Build the exact repo file payloads for `/api/content-studio/pr` or offline export. */
  buildPrFiles(): Array<{ path: string; content: string }> {
    return buildStagedPrFiles(this.list());
  }

  buildDigestPinSummary(): string {
    const rows = this.list();
    if (rows.length === 0) return "No staged files in workspace.";
    return rows
      .map((f) => {
        const tag = f.refusals.length > 0 ? "REFUSED" : f.checked ? "SIGNED" : "DRAFT";
        const dig = f.digest ? ` sha256:${f.digest.slice(0, 12)}` : "";
        const cas = f.cascade ? " (cascade)" : "";
        return `${f.repoPath} [${tag}]${dig}${cas}`;
      })
      .join("\n");
  }

  get size(): number {
    return this.#files.size;
  }

  /** Export the entire staged multi-file workspace as a portable JSON snapshot. */
  exportSnapshotJson(): string {
    return `${JSON.stringify(
      {
        schema: 1,
        kind: "rustmush_content_workspace_snapshot",
        saved_at: new Date().toISOString(),
        files: this.list(),
      },
      null,
      2,
    )}\n`;
  }

  /** Restore a staged multi-file workspace from a portable JSON snapshot. */
  importSnapshotJson(rawJson: string): { ok: true; count: number } | { ok: false; error: string } {
    try {
      const parsed = JSON.parse(rawJson) as Record<string, unknown>;
      if (
        !parsed ||
        typeof parsed !== "object" ||
        parsed.schema !== 1 ||
        !Array.isArray(parsed.files)
      ) {
        return { ok: false, error: "Invalid workspace snapshot format (expected schema 1 files array)." };
      }
      if (parsed.files.length > 32) {
        return { ok: false, error: "Workspace snapshot exceeds maximum 32 staged files." };
      }
      const next = new Map<string, StagedWorkspaceFile>();
      for (const raw of parsed.files) {
        if (!raw || typeof raw !== "object" || Array.isArray(raw)) continue;
        const f = raw as Record<string, unknown>;
        if (typeof f.id !== "string" || !f.id.trim() || typeof f.repoPath !== "string" || !f.repoPath.trim()) {
          continue;
        }
        const cleanId = f.id.trim();
        const cleanPath = f.repoPath.trim();
        let baselineDoc: JsonValue | null =
          f.baselineDoc !== undefined && f.baselineDoc !== null
            ? (f.baselineDoc as JsonValue)
            : null;
        if (
          baselineDoc === null &&
          typeof f.baselinePrettyJson === "string" &&
          f.baselinePrettyJson.trim().length > 0
        ) {
          try {
            baselineDoc = JSON.parse(f.baselinePrettyJson) as JsonValue;
          } catch {
            baselineDoc = f.baselinePrettyJson;
          }
        }
        next.set(cleanId, {
          id: cleanId,
          repoPath: cleanPath,
          baselineDoc,
          currentDoc: (f.currentDoc as JsonValue) ?? {},
          checked: Boolean(f.checked),
          digest: typeof f.digest === "string" && f.digest.length > 0 ? f.digest : null,
          refusals: Array.isArray(f.refusals)
            ? f.refusals.filter((r): r is string => typeof r === "string")
            : [],
          cascade: Boolean(f.cascade),
          latchedVersion:
            typeof f.latchedVersion === "number" && Number.isFinite(f.latchedVersion)
              ? f.latchedVersion
              : null,
          preserveHistorical: Boolean(f.preserveHistorical),
        });
      }
      this.#files.clear();
      for (const [k, v] of next.entries()) this.#files.set(k, v);
      return { ok: true, count: this.#files.size };
    } catch (err) {
      return {
        ok: false,
        error: err instanceof Error ? err.message : "Failed to parse workspace snapshot JSON.",
      };
    }
  }
}

function mergeCascadeRequiresIntoDraft(
  existingDoc: JsonValue,
  cascadeDoc: JsonValue,
  checkedPackId: string,
): JsonValue {
  const merged = JSON.parse(JSON.stringify(existingDoc)) as JsonValue;
  if (
    !merged ||
    typeof merged !== "object" ||
    Array.isArray(merged) ||
    !cascadeDoc ||
    typeof cascadeDoc !== "object" ||
    Array.isArray(cascadeDoc)
  ) {
    return merged;
  }
  const mergedRoot = merged as Record<string, unknown>;
  const cascadeRoot = cascadeDoc as Record<string, unknown>;
  const mergedManifest = mergedRoot.manifest;
  const cascadeManifest = cascadeRoot.manifest;
  if (
    !mergedManifest ||
    typeof mergedManifest !== "object" ||
    Array.isArray(mergedManifest) ||
    !cascadeManifest ||
    typeof cascadeManifest !== "object" ||
    Array.isArray(cascadeManifest)
  ) {
    return merged;
  }
  const mm = mergedManifest as Record<string, unknown>;
  const cm = cascadeManifest as Record<string, unknown>;
  const cReqs = Array.isArray(cm.requires) ? cm.requires : [];
  const pinUpdates = new Map<string, number>();
  for (const r of cReqs) {
    if (!r || typeof r !== "object" || Array.isArray(r)) continue;
    const ro = r as Record<string, unknown>;
    if (typeof ro.id === "string" && typeof ro.version === "number" && Number.isFinite(ro.version)) {
      if (!checkedPackId || ro.id === checkedPackId) {
        pinUpdates.set(ro.id, ro.version);
      }
    }
  }
  if (pinUpdates.size > 0) {
    const existingReqs = Array.isArray(mm.requires) ? [...mm.requires] : [];
    const seen = new Set<string>();
    const nextReqs = existingReqs.map((r) => {
      if (!r || typeof r !== "object" || Array.isArray(r)) return r;
      const ro = { ...(r as Record<string, unknown>) };
      if (typeof ro.id === "string" && pinUpdates.has(ro.id)) {
        ro.version = pinUpdates.get(ro.id)!;
        seen.add(ro.id);
      }
      return ro;
    });
    for (const [reqId, reqVer] of pinUpdates.entries()) {
      if (!seen.has(reqId)) {
        nextReqs.push({ id: reqId, version: reqVer });
      }
    }
    mm.requires = nextReqs;
  }
  if (typeof cm.version === "number" && Number.isFinite(cm.version)) {
    const curVer = typeof mm.version === "number" && Number.isFinite(mm.version) ? mm.version : 1;
    if (cm.version > curVer) {
      mm.version = cm.version;
    }
  }
  mm.digest = "0".repeat(64);
  return merged;
}

function shellSingleQuote(raw: string): string {
  return `'${raw.replace(/'/g, "'\\''")}'`;
}

export function buildOfflinePrBundle(
  files: Array<{ path: string; content: string }>,
  opts: { branchSlug: string; title: string; body: string; baseBranch: string },
): { bundleJson: string; applyScript: string } {
  const slug =
    opts.branchSlug
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9_-]+/g, "-")
      .replace(/^-+|-+$/g, "") || "content-studio-edit";
  const branch = `content-studio/${slug}`;
  const bundle = {
    schema: 1,
    branch,
    base_branch: opts.baseBranch || "main",
    title: opts.title || "feat(content): Content Studio update",
    body: opts.body || "Authored in RustMUSH Content Studio.",
    files,
  };
  const safeBase = shellSingleQuote(bundle.base_branch);
  const safeBranch = shellSingleQuote(branch);
  const safeTitle = shellSingleQuote(bundle.title.replace(/\r\n|\r|\n/g, " "));
  const safeBody = shellSingleQuote(bundle.body);
  const safePaths = files.map((f) => shellSingleQuote(f.path)).join(" ");
  const applyScript = [
    `# Apply downloaded content-studio-pr-bundle.json and open a GitHub PR`,
    `git checkout -b ${safeBranch} ${safeBase}`,
    `node -e "const fs=require('fs'),p=require('path'),b=JSON.parse(fs.readFileSync('content-studio-pr-bundle.json','utf8'));for(const f of b.files){fs.mkdirSync(p.dirname(f.path),{recursive:true});fs.writeFileSync(f.path,f.content);}"`,
    `git add -- ${safePaths}`,
    `git commit -m ${safeTitle}`,
    `git push -u origin ${safeBranch}`,
    `gh pr create --base ${safeBase} --head ${safeBranch} --title ${safeTitle} --body ${safeBody}`,
  ].join("\n");
  return {
    bundleJson: `${JSON.stringify(bundle, null, 2)}\n`,
    applyScript,
  };
}

export interface NewPackRegistrationEntry {
  id: string;
  repoPath: string;
  snippet: string;
}

/** Collect Rust source registration snippets for brand-new content packs (`baselineDoc === null`). */
export function buildNewPackRegistrationSummary(
  files: readonly StagedWorkspaceFile[],
): NewPackRegistrationEntry[] {
  const out: NewPackRegistrationEntry[] = [];
  for (const f of files) {
    if (f.baselineDoc !== null) continue;
    const norm = fullRepoPath(f.repoPath);
    if (!norm.startsWith("crates/tacsim/content/") || !norm.endsWith(".json")) continue;
    const rel = norm.slice("crates/tacsim/content/".length);
    out.push({
      id: f.id,
      repoPath: rel,
      snippet: newPackRegistrationSnippet(f.id, rel),
    });
  }
  return out;
}

/** Combine unified diffs across all staged files into one copyable patch text. */
export function buildCombinedUnifiedDiff(files: readonly StagedWorkspaceFile[]): string {
  const sections: string[] = [];
  for (const f of files) {
    const before = f.baselineDoc ? formatStagedFileContent(f.repoPath, f.baselineDoc) : "";
    const after = formatStagedFileContent(f.repoPath, f.currentDoc);
    const diff = computeUnifiedDiff(before, after, f.repoPath);
    if (diff.lines.length > 0) {
      sections.push(diff.lines.map((l) => l.text).join("\n"));
    }
  }
  return sections.length > 0 ? `${sections.join("\n\n")}\n` : "";
}

export async function fetchContentRepoStatus(
  bearerToken: string,
  fetchFn: typeof fetch = fetch,
): Promise<{ ok: true; data: RepoStatusResponse } | { ok: false; error: string }> {
  try {
    const headers: Record<string, string> = {};
    if (bearerToken.trim()) headers.Authorization = `Bearer ${bearerToken.trim()}`;
    const res = await fetchFn("/api/content-studio/repo-status", { headers });
    const body = (await res.json().catch(() => ({}))) as Record<string, unknown>;
    if (!res.ok) {
      return {
        ok: false,
        error: typeof body.error === "string" ? body.error : `Request failed (${res.status})`,
      };
    }
    return { ok: true, data: body as unknown as RepoStatusResponse };
  } catch (err) {
    return {
      ok: false,
      error: err instanceof Error ? err.message : "Failed to reach /api/content-studio/repo-status",
    };
  }
}

export async function submitContentPr(
  bearerToken: string,
  payload: SubmitContentPrRequest,
  fetchFn: typeof fetch = fetch,
): Promise<{ ok: true; data: SubmitContentPrResponse } | { ok: false; error: string }> {
  try {
    const headers: Record<string, string> = { "Content-Type": "application/json" };
    if (bearerToken.trim()) headers.Authorization = `Bearer ${bearerToken.trim()}`;
    const res = await fetchFn("/api/content-studio/pr", {
      method: "POST",
      headers,
      body: JSON.stringify(payload),
    });
    const body = (await res.json().catch(() => ({}))) as Record<string, unknown>;
    if (!res.ok) {
      return {
        ok: false,
        error: typeof body.error === "string" ? body.error : `Request failed (${res.status})`,
      };
    }
    return { ok: true, data: body as unknown as SubmitContentPrResponse };
  } catch (err) {
    return {
      ok: false,
      error: err instanceof Error ? err.message : "Failed to reach /api/content-studio/pr",
    };
  }
}

export async function runContentPrPreflight(
  bearerToken: string,
  payload: PreflightContentPrRequest,
  fetchFn: typeof fetch = fetch,
): Promise<{ ok: true; data: PreflightContentPrResponse } | { ok: false; error: string }> {
  try {
    const headers: Record<string, string> = { "Content-Type": "application/json" };
    if (bearerToken.trim()) headers.Authorization = `Bearer ${bearerToken.trim()}`;
    const res = await fetchFn("/api/content-studio/preflight", {
      method: "POST",
      headers,
      body: JSON.stringify(payload),
    });
    const body = (await res.json().catch(() => ({}))) as Record<string, unknown>;
    if (!res.ok) {
      return {
        ok: false,
        error: typeof body.error === "string" ? body.error : `Preflight failed (${res.status})`,
      };
    }
    return { ok: true, data: body as unknown as PreflightContentPrResponse };
  } catch (err) {
    return {
      ok: false,
      error: err instanceof Error ? err.message : "Failed to reach /api/content-studio/preflight",
    };
  }
}
