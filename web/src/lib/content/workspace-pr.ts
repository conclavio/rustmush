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
  /** Each with the baseline it was edited from, so the server can refuse a stale one. */
  files: PreflightPrFile[];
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
  /** Why the pushed branch has no pull request yet. */
  pr_error?: string | null;
  /** What is left to do by hand; empty once the pull request is open. */
  next_command: string;
  /** Where a file differs from what was sent, or is written whole. */
  notes?: string[];
}

/** Say what a real submission did, and what it did not get done. */
export function describePrResult(res: SubmitContentPrResponse): string {
  if (res.pr_url) return `Opened PR on ${res.branch}: ${res.pr_url}`;
  const files = `${res.files_changed.length} file(s)`;
  return res.pushed
    ? `Pushed ${files} to branch ${res.branch}, but no pull request was opened: ${res.pr_error ?? "the server gave no reason"}`
    : `Committed ${files} to branch ${res.branch} (${res.commit_sha?.slice(0, 8)}).`;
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
  /** Hashes of other texts that the base branch may hold. */
  accepted_sha256?: string[];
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
  /** What the base branch holds of a drifted file. */
  base_content?: string;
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

/**
 * Compact JSON with sorted keys, written by hand because a JavaScript object always lists keys that
 * look like numbers first, whatever order they were set in.
 */
function stableStringify(val: JsonValue): string {
  if (Array.isArray(val)) return `[${val.map(stableStringify).join(",")}]`;
  if (val && typeof val === "object") {
    const obj = val as Record<string, JsonValue>;
    return `{${Object.keys(obj)
      .filter((k) => obj[k] !== undefined)
      .sort()
      .map((k) => `${JSON.stringify(k)}:${stableStringify(obj[k]!)}`)
      .join(",")}}`;
  }
  return JSON.stringify(val);
}

/**
 * Serialize a staged baseline document into the exact byte form hashed for
 * `/api/content-studio/preflight` `baseline_sha256` verification:
 * compact key-sorted JSON (which the server's `client_canonical_json` writes too) for
 * `.json` files and raw LF-normalized text for `.rhai` scripts.
 */
export function formatBaselineForHash(repoPath: string, doc: JsonValue): string {
  if (repoPath.trim().toLowerCase().endsWith(".rhai")) {
    return formatStagedFileContent(repoPath, doc);
  }
  return stableStringify(doc);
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

/**
 * The version that names a kept `-vN` copy of `baselineDoc`, or null when no copy is to be kept. It is
 * the copy's own version: the running world may have latched a later one that was never merged.
 */
export function historicalVersionOf(
  baselineDoc: JsonValue | null,
  latchedVersion: number | null,
): number | null {
  if (!baselineDoc || latchedVersion === null) return null;
  const own = manifestOf(baselineDoc)?.version;
  return typeof own === "number" ? own : latchedVersion;
}

/** The kept `-vN` copy that goes out beside `f`, or null when the author did not ask for one. */
export function historicalPrFile(f: StagedWorkspaceFile): { path: string; content: string } | null {
  const version = f.preserveHistorical ? historicalVersionOf(f.baselineDoc, f.latchedVersion) : null;
  if (version === null || !f.baselineDoc) return null;
  const snapPath = historicalSnapshotPath(f.repoPath, version);
  return { path: fullRepoPath(snapPath), content: formatStagedFileContent(snapPath, f.baselineDoc) };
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
    const historical = historicalPrFile(f);
    if (historical) out.push(historical);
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
    const historical = historicalPrFile(f);
    if (historical) out.push(historical);
  }
  return out;
}

/**
 * Build the payload list of `/api/content-studio/preflight` and `/api/content-studio/pr`, using
 * `baseline_sha256` instead of duplicating full baseline file contents over the 4 MiB wire budget (B-113).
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
    const historical = historicalPrFile(f);
    if (historical) out.push(historical);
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
  /** Counts the edits of each pack, and outlives its staged entry so that no count repeats. */
  #revisions = new Map<string, number>();

  /** Raw JSON that does not parse yet, by pack. It is in no staged document, but it is the author's. */
  #rawDrafts = new Map<string, string>();

  /** The edit count of a pack. A request notes it, and `markChecked` compares it with the reply. */
  revisionOf(id: string): number {
    return this.#revisions.get(id) ?? 0;
  }

  #touch(id: string): void {
    this.#revisions.set(id, this.revisionOf(id) + 1);
  }

  rawDraftOf(id: string): string | undefined {
    return this.#rawDrafts.get(id);
  }

  /**
   * Keep raw JSON that does not parse yet, or drop it with `null`. It counts as an edit and takes the
   * signature away, so that nothing signs or sends the pack as if the text were in it.
   */
  setRawDraft(id: string, text: string | null): void {
    if (text === null) {
      this.#rawDrafts.delete(id);
      return;
    }
    this.#rawDrafts.set(id, text);
    this.#touch(id);
    const entry = this.#files.get(id);
    if (entry) {
      entry.checked = false;
      entry.digest = null;
    }
  }

  /** Whether there is nothing in here that a reload would lose. */
  get isEmpty(): boolean {
    return this.#files.size === 0 && this.#rawDrafts.size === 0;
  }

  stageEdit(
    id: string,
    repoPath: string,
    baselineDoc: JsonValue | null,
    currentDoc: JsonValue,
    latchedVersion: number | null = null,
  ): void {
    const existing = this.#files.get(id);
    this.#touch(id);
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

  /**
   * Take the server's answer to a check or a publish. `sentRevision` is `revisionOf(id)` from when
   * the request left: if the author has edited the pack since, the answer is about older text, so it
   * is dropped and the pack stays unsigned. Returns whether the answer was taken.
   */
  markChecked(
    id: string,
    repoPath: string,
    signedDoc: JsonValue | null,
    digest: string | null,
    refusals: string[],
    cascadePacks: JsonValue[],
    sentRevision?: number,
  ): boolean {
    if (sentRevision !== undefined && sentRevision !== this.revisionOf(id)) return false;
    const existing = this.#files.get(id);
    if (existing) {
      if (signedDoc !== null) {
        existing.currentDoc = cloneJson(signedDoc);
      }
      existing.checked = refusals.length === 0;
      existing.digest = digest;
      existing.refusals = [...refusals];
      if (serverPathApplies(existing, repoPath)) existing.repoPath = repoPath;
    }
    const cascade = parseCascadeEntries(cascadePacks);
    // Every pack whose version this answer raises: the checked one and each pack in its cascade.
    const raisedIds = new Set([id, ...cascade.map((dep) => dep.id)]);
    for (const dep of cascade) {
      const prev = this.#files.get(dep.id);
      if (!prev) {
        this.#files.set(dep.id, {
          id: dep.id,
          repoPath: dep.repoPath,
          baselineDoc: dep.baseline,
          currentDoc: cloneJson(dep.pack),
          checked: true,
          digest: dep.digest,
          refusals: [],
          cascade: true,
          latchedVersion: null,
          preserveHistorical: false,
        });
        continue;
      }
      // B-69: the server builds a cascade from the shipped text, which knows neither the author's
      // edits nor the pins that an earlier cascade raised, so only the new pins are taken over.
      this.#files.set(dep.id, {
        ...prev,
        repoPath: prev.repoPath || dep.repoPath,
        baselineDoc: prev.baselineDoc ?? dep.baseline,
      });
      this.#rewriteDependent(dep.id, mergeCascadeRequiresIntoDraft(prev.currentDoc, dep.pack, raisedIds));
    }
    if (refusals.length === 0) this.#settlePins();
    // A dependent that ends just as the server built it keeps the server's signature.
    for (const dep of cascade) {
      const entry = this.#files.get(dep.id);
      if (entry && !entry.checked && sameApartFromDigest(entry.currentDoc, dep.pack)) {
        entry.currentDoc = cloneJson(dep.pack);
        entry.checked = true;
        entry.digest = dep.digest;
      }
    }
    return true;
  }

  /** Replace a dependent's text and drop its signature, unless nothing but the digest differs. */
  #rewriteDependent(id: string, nextDoc: JsonValue): boolean {
    const entry = this.#files.get(id);
    if (!entry || sameApartFromDigest(entry.currentDoc, nextDoc)) return false;
    this.#touch(id);
    this.#files.set(id, { ...entry, currentDoc: nextDoc, checked: false, digest: null, refusals: [] });
    return true;
  }

  /**
   * Hold every staged pack's pins to the staged versions of the packs it requires. A pack that
   * changes for this gets a version above its baseline's, which its own dependents must then pin,
   * so this runs until nothing changes. Each pack is raised at most once, so it ends.
   */
  #settlePins(): void {
    let changed = true;
    while (changed) {
      changed = false;
      const versions = new Map<string, number>();
      for (const f of this.#files.values()) {
        const manifest = manifestOf(f.currentDoc);
        if (typeof manifest?.version === "number") versions.set(manifestId(manifest, f.id), manifest.version);
      }
      for (const f of [...this.#files.values()]) {
        const nextDoc = cloneJson(f.currentDoc);
        const manifest = manifestOf(nextDoc);
        if (!manifest || !Array.isArray(manifest.requires)) continue;
        const ownId = manifestId(manifest, f.id);
        let drifted = false;
        for (const req of manifest.requires as Array<Record<string, unknown> | null>) {
          const staged = typeof req?.id === "string" && req.id !== ownId ? versions.get(req.id) : undefined;
          if (req && staged !== undefined && req.version !== staged) {
            req.version = staged;
            drifted = true;
          }
        }
        if (!drifted) continue;
        // Another text may be out under the baseline's version, and under the running world's.
        const baseline = manifestOf(f.baselineDoc)?.version;
        const taken = Math.max(typeof baseline === "number" ? baseline : 0, f.latchedVersion ?? 0);
        if (taken > 0 && typeof manifest.version === "number" && manifest.version <= taken) {
          manifest.version = taken + 1;
        }
        manifest.digest = "0".repeat(64);
        if (this.#rewriteDependent(f.id, nextDoc)) changed = true;
      }
    }
  }

  /**
   * Compare the staged file at `path` with `baseText` from now on, which is what the base branch
   * holds, or null when it has no such file. The author's text stays as it is. A pull request that
   * was merged, or another author's, has moved the base branch on from the text the edit started
   * from, and the server can read out only the text that it was built with. Returns the pack's id, or
   * null when no staged file has that path.
   */
  rebase(path: string, baseText: string | null): string | null {
    const entry = this.list().find((f) => fullRepoPath(f.repoPath) === fullRepoPath(path));
    if (!entry) return null;
    if (baseText === null) entry.baselineDoc = null;
    else if (path.toLowerCase().endsWith(".rhai")) {
      entry.baselineDoc = { kind: "mind_script", repo_path: entry.repoPath, source: baseText };
    } else {
      try {
        entry.baselineDoc = JSON.parse(baseText) as JsonValue;
      } catch {
        return null;
      }
    }
    return entry.id;
  }

  /**
   * Take the server's answer to a publish, under the same rule as {@link markChecked}. It gives no
   * signature: a publish names no cascade, so a pack that was not checked must still be. It takes one
   * away when the server raised the version, because the packs that pin this one must then follow.
   */
  markPublished(id: string, publishedDoc: JsonValue, sentRevision: number): boolean {
    if (sentRevision !== this.revisionOf(id)) return false;
    const entry = this.#files.get(id);
    if (entry) {
      if (!sameApartFromDigest(entry.currentDoc, publishedDoc)) {
        entry.checked = false;
        entry.digest = null;
      }
      entry.currentDoc = cloneJson(publishedDoc);
    }
    return true;
  }

  setPreserveHistorical(id: string, preserve: boolean): void {
    const entry = this.#files.get(id);
    if (entry) entry.preserveHistorical = preserve;
  }

  revert(id: string): StagedWorkspaceFile | null {
    const entry = this.#files.get(id) ?? null;
    const hadDraft = this.#rawDrafts.delete(id);
    if (this.#files.delete(id) || hadDraft) this.#touch(id);
    if (entry) this.#releasePins(entry);
    return entry;
  }

  /**
   * A check raises the pins of the packs that require the checked one. When that one leaves, they go
   * back to the repository's version of it, and a pack in which nothing else changed leaves too.
   */
  #releasePins(gone: StagedWorkspaceFile): void {
    const version = manifestOf(gone.baselineDoc)?.version;
    const goneManifest = manifestOf(gone.currentDoc);
    if (typeof version !== "number" || !goneManifest) return;
    const goneId = manifestId(goneManifest, gone.id);
    for (const { id } of this.list()) {
      const f = this.#files.get(id);
      if (!f) continue;
      const nextDoc = cloneJson(f.currentDoc);
      const manifest = manifestOf(nextDoc);
      if (!manifest || !Array.isArray(manifest.requires)) continue;
      let released = false;
      for (const req of manifest.requires as Array<Record<string, unknown> | null>) {
        if (req?.id !== goneId || req.version === version) continue;
        req.version = version;
        released = true;
      }
      if (!released) continue;
      manifest.digest = "0".repeat(64);
      this.#rewriteDependent(id, nextDoc);
      const baselineVersion = manifestOf(f.baselineDoc)?.version;
      if (typeof baselineVersion !== "number" || this.#rawDrafts.has(id)) continue;
      const atBaselineVersion = cloneJson(nextDoc);
      manifestOf(atBaselineVersion)!.version = baselineVersion;
      if (sameApartFromDigest(atBaselineVersion, f.baselineDoc!)) this.revert(id);
    }
  }

  clear(): void {
    for (const id of [...this.#files.keys(), ...this.#rawDrafts.keys()]) this.#touch(id);
    this.#files.clear();
    this.#rawDrafts.clear();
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
        ...(this.#rawDrafts.size > 0 ? { raw_drafts: Object.fromEntries(this.#rawDrafts) } : {}),
      },
      null,
      2,
    )}\n`;
  }

  /**
   * Restore a staged multi-file workspace from a portable JSON snapshot. It takes any number of
   * files, as `exportSnapshotJson` writes them: only a pull request has a limit, and the payload
   * gate holds that one.
   */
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
      this.clear();
      for (const [k, v] of next.entries()) {
        this.#touch(k);
        this.#files.set(k, v);
      }
      const drafts = parsed.raw_drafts;
      if (drafts && typeof drafts === "object" && !Array.isArray(drafts)) {
        for (const [id, text] of Object.entries(drafts)) {
          if (typeof text === "string") this.setRawDraft(id, text);
        }
      }
      return { ok: true, count: this.#files.size };
    } catch (err) {
      return {
        ok: false,
        error: err instanceof Error ? err.message : "Failed to parse workspace snapshot JSON.",
      };
    }
  }

  /**
   * Take in what another window saved over this one's autosave. `lastJson` is the text that this window
   * last wrote or read, so it shows who changed what: a pack that only the other window changed is
   * taken over, and one that only this window changed stays. A pack that both changed stays as it is
   * here, and the other text goes into `aside`. The staged text and the half-typed raw text of a pack
   * count as one: either would undo the other once it is applied. Returns null when `theirsJson`
   * cannot be read.
   */
  mergeSaved(
    lastJson: string | null,
    theirsJson: string,
  ): { taken: string[]; aside: ContentWorkspace } | null {
    const last = new ContentWorkspace();
    const theirs = new ContentWorkspace();
    if (lastJson !== null) last.importSnapshotJson(lastJson);
    if (!theirs.importSnapshotJson(theirsJson).ok) return null;
    const aside = new ContentWorkspace();
    const taken = new Set<string>();
    const fileText = (file: StagedWorkspaceFile): string => stableStringify(file as unknown as JsonValue);
    const packText = (ws: ContentWorkspace, id: string): string => {
      const file = ws.#files.get(id);
      return JSON.stringify([file ? fileText(file) : null, ws.#rawDrafts.get(id) ?? null]);
    };
    const changedHere = new Set(
      [...this.#files.keys(), ...this.#rawDrafts.keys(), ...last.#files.keys(), ...last.#rawDrafts.keys()].filter(
        (id) => packText(this, id) !== packText(last, id),
      ),
    );
    const mergeMap = <T>(pick: (ws: ContentWorkspace) => Map<string, T>, textOf: (v: T) => string): void => {
      const text = (ws: ContentWorkspace, id: string): string | null => {
        const value = pick(ws).get(id);
        return value === undefined ? null : textOf(value);
      };
      for (const id of new Set([...pick(this).keys(), ...pick(theirs).keys(), ...pick(last).keys()])) {
        const [mine, other, before] = [text(this, id), text(theirs, id), text(last, id)];
        if (other === before || other === mine) continue;
        const value = pick(theirs).get(id);
        if (changedHere.has(id)) {
          if (value !== undefined) pick(aside).set(id, value);
          continue;
        }
        if (value === undefined) pick(this).delete(id);
        else pick(this).set(id, value);
        this.#touch(id);
        taken.add(id);
      }
    };
    mergeMap((ws) => ws.#files, fileText);
    mergeMap((ws) => ws.#rawDrafts, (draft) => draft);
    return { taken: [...taken], aside };
  }
}

function cloneJson<T extends JsonValue>(doc: T): T {
  return JSON.parse(JSON.stringify(doc)) as T;
}

function manifestOf(doc: JsonValue | null): Record<string, unknown> | null {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return null;
  const manifest = (doc as Record<string, unknown>).manifest;
  return manifest && typeof manifest === "object" && !Array.isArray(manifest)
    ? (manifest as Record<string, unknown>)
    : null;
}

function manifestId(manifest: Record<string, unknown>, fallback: string): string {
  return typeof manifest.id === "string" && manifest.id ? manifest.id : fallback;
}

/**
 * The text of a pack without what a check writes into it: the digest, the version and the versions it
 * pins. Two texts that differ only there hold the same work of the author.
 */
export function textApartFromSigning(doc: JsonValue): string {
  const copy = cloneJson(doc);
  const manifest = manifestOf(copy);
  if (manifest) {
    delete manifest.digest;
    delete manifest.version;
    for (const req of Array.isArray(manifest.requires) ? manifest.requires : []) {
      if (req && typeof req === "object") delete (req as Record<string, unknown>).version;
    }
  }
  return stableStringify(copy);
}

function sameApartFromDigest(a: JsonValue, b: JsonValue): boolean {
  const plain = (doc: JsonValue): string => {
    const copy = cloneJson(doc);
    const manifest = manifestOf(copy);
    if (manifest) delete manifest.digest;
    return stableStringify(copy);
  };
  return plain(a) === plain(b);
}

/**
 * Whether the server's path for a checked pack replaces the staged one. For a document it has read
 * out, the server knows the file. For a new pack it only guesses from the id, so the guess may
 * correct a file name but not move the pack to another folder.
 */
function serverPathApplies(file: StagedWorkspaceFile, serverPath: string): boolean {
  if (!serverPath.trim()) return false;
  const folder = (p: string): string => fullRepoPath(p).replace(/[^/]*$/, "");
  return file.baselineDoc !== null || folder(file.repoPath) === folder(serverPath);
}

interface CascadeEntry {
  id: string;
  repoPath: string;
  digest: string | null;
  pack: JsonValue;
  baseline: JsonValue | null;
}

function parseCascadeEntries(cascadePacks: JsonValue[]): CascadeEntry[] {
  const out: CascadeEntry[] = [];
  for (const raw of cascadePacks) {
    if (!raw || typeof raw !== "object" || Array.isArray(raw)) continue;
    const dep = raw as Record<string, unknown>;
    if (typeof dep.id !== "string" || !dep.id || typeof dep.repo_path !== "string" || !dep.repo_path || !dep.pack) {
      continue;
    }
    out.push({
      id: dep.id,
      repoPath: dep.repo_path,
      digest: typeof dep.digest === "string" ? dep.digest : null,
      pack: dep.pack as JsonValue,
      baseline:
        dep.baseline && typeof dep.baseline === "object" ? cloneJson(dep.baseline as JsonValue) : null,
    });
  }
  return out;
}

function mergeCascadeRequiresIntoDraft(
  existingDoc: JsonValue,
  cascadeDoc: JsonValue,
  raisedIds: ReadonlySet<string>,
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
      if (raisedIds.has(ro.id)) {
        pinUpdates.set(ro.id, ro.version);
      }
    }
  }
  if (pinUpdates.size > 0) {
    const existingReqs = Array.isArray(mm.requires) ? [...mm.requires] : [];
    // The server knows the shipped pins only. One that is not in the draft was taken out by the author,
    // and a check of the draft adds back those that its entries need.
    let pinned = false;
    const nextReqs = existingReqs.map((r) => {
      if (!r || typeof r !== "object" || Array.isArray(r)) return r;
      const ro = { ...(r as Record<string, unknown>) };
      if (typeof ro.id === "string" && pinUpdates.has(ro.id)) {
        ro.version = pinUpdates.get(ro.id)!;
        pinned = true;
      }
      return ro;
    });
    if (!pinned) return merged;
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

/**
 * JavaScript for the offline apply scripts: `textOf(f)` is what to write for an entry of `FILES`. A file
 * that repeats the values of one in the checkout, as a kept `-vN` copy does, takes its text. The browser
 * reads `10.0` as `10`, and the digest inside the old version is over the `10.0`.
 *
 * It stands inside `node -e "..."`, so it holds no double quote, dollar sign, backtick or `!`. Unity's
 * `TacSimReleaseDossierModel.OfflineTextOfJs` is the same text.
 */
export const OFFLINE_TEXT_OF_JS =
  "const sorted=(k,v)=>v&&typeof v==='object'&&Array.isArray(v)===false?Object.fromEntries(Object.keys(v).sort().map(n=>[n,v[n]])):v,reading=t=>{try{return JSON.stringify(JSON.parse(t),sorted)}catch{return t}},here=new Map(FILES.filter(f=>fs.existsSync(f.path)).map(f=>fs.readFileSync(f.path,'utf8')).map(t=>[reading(t),t])),textOf=f=>here.get(reading(f.content))??f.content;";

/** What an author must know of every offline route: it has no server that edits the text in place. */
export const OFFLINE_WHOLE_FILES_NOTE =
  "It writes each edited file whole, in the studio's layout, so its diff is larger than the edit.";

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
    `node -e "const fs=require('fs'),p=require('path'),FILES=JSON.parse(fs.readFileSync('content-studio-pr-bundle.json','utf8')).files;${OFFLINE_TEXT_OF_JS}for(const f of FILES){fs.mkdirSync(p.dirname(f.path),{recursive:true});fs.writeFileSync(f.path,textOf(f));}"`,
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
): Promise<
  | { ok: true; data: SubmitContentPrResponse }
  | { ok: false; error: string; conflict?: boolean; files?: PreflightFileReport[] }
> {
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
        conflict: res.status === 409,
        files: Array.isArray(body.files) ? (body.files as PreflightFileReport[]) : [],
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

export type PrPayloadFindingCode =
  | "EMPTY_PAYLOAD"
  | "FILE_COUNT_OVER_BUDGET"
  | "TOTAL_BUNDLE_SIZE_OVER_BUDGET"
  | "PATH_TRAVERSAL_OR_UNSAFE"
  | "UNNORMALIZED_PATH"
  | "PATH_OUTSIDE_ALLOWLIST"
  | "UNSUPPORTED_EXTENSION"
  | "DUPLICATE_FILE_PATH"
  | "EMPTY_FILE_CONTENT"
  | "FILE_SIZE_OVER_BUDGET"
  | "INVALID_JSON_SYNTAX"
  | "MISSING_MANIFEST_ID"
  | "UNSIGNED_PLACEHOLDER_DIGEST"
  | "CRLF_LINE_ENDINGS"
  | "MISSING_TRAILING_NEWLINE"
  | "INVALID_BUNDLE_ENVELOPE"
  | "NONSTANDARD_BRANCH_PREFIX";

export interface PrPayloadFinding {
  code: PrPayloadFindingCode;
  severity: "error" | "warn";
  autoFixable: boolean;
  path: string;
  message: string;
}

export interface PrPayloadVerificationOptions {
  allowlist?: ReadonlyArray<string>;
  maxFileBytes?: number;
  maxPrFiles?: number;
  maxTotalBytes?: number;
}

export interface PrPayloadVerificationReport {
  fileCount: number;
  totalBytes: number;
  duplicatePathCount: number;
  errorCount: number;
  warnCount: number;
  autoFixableCount: number;
  score: number;
  grade: "A" | "B" | "C" | "D" | "F";
  readyToSubmit: boolean;
  bundleFingerprintHex: string;
  findings: PrPayloadFinding[];
  summary: string;
}

export interface OfflinePrBundleVerificationResult {
  ok: boolean;
  schema: number;
  branch: string;
  baseBranch: string;
  title: string;
  verification: PrPayloadVerificationReport;
}

export interface PrPayloadSanitizeResult {
  files: Array<{ path: string; content: string }>;
  changed: boolean;
  fixesApplied: number;
  normalizedPaths: number;
  dedupedFiles: number;
  normalizedLineEndings: number;
  addedTrailingNewlines: number;
  beforeReport: PrPayloadVerificationReport;
  afterReport: PrPayloadVerificationReport;
}

const DEFAULT_PR_ALLOWLIST = [
  "crates/tacsim/content/",
  "crates/mush-pixel/looks/",
] as const;

const ZERO_DIGEST_64 = "0".repeat(64);
const UTF8_PR_ENCODER = new TextEncoder();

function utf8BytesPr(text: string): Uint8Array {
  return UTF8_PR_ENCODER.encode(text);
}

function fnv1a32PrHex(text: string): string {
  const bytes = utf8BytesPr(text);
  let hash = 0x811c9dc5;
  for (let i = 0; i < bytes.length; i++) {
    hash ^= bytes[i]!;
    hash = Math.imul(hash, 0x01000193) >>> 0;
  }
  return hash.toString(16).padStart(8, "0");
}

function cmpOrdinalPr(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function gradeFromPrScore(score: number): "A" | "B" | "C" | "D" | "F" {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

function hasUnsafePathTraversal(rawPath: string): boolean {
  if (!rawPath || !rawPath.trim()) return true;
  if (rawPath.includes("\0")) return true;
  const parts = rawPath.replace(/\\/g, "/").split("/");
  for (const part of parts) {
    if (part === ".." || part === ".") return true;
  }
  return false;
}

function normalizeCandidatePrPath(rawPath: string): string {
  return rawPath.trim().replace(/\\/g, "/").replace(/^\/+/, "");
}

function buildPrPayloadReportFromFindings(
  files: ReadonlyArray<{ path: string; content: string }>,
  totalBytes: number,
  duplicatePathCount: number,
  findings: PrPayloadFinding[],
): PrPayloadVerificationReport {
  const fpRows = files
    .map((f) => ({
      path: normalizeCandidatePrPath(f.path),
      fp: fnv1a32PrHex(f.content),
    }))
    .sort((a, b) => cmpOrdinalPr(a.path, b.path) || cmpOrdinalPr(a.fp, b.fp));
  const bundleFingerprintHex =
    fpRows.length === 0
      ? "00000000"
      : fnv1a32PrHex(fpRows.map((r) => `${r.path}=${r.fp}`).join("\n"));

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;
  const score = Math.max(0, Math.min(100, 100 - errorCount * 20 - warnCount * 6));
  const grade = gradeFromPrScore(score);
  const readyToSubmit = errorCount === 0 && files.length > 0;
  const fileCount = files.length;
  const summary = `PR Payload ${grade} (${score}%) · ${fileCount} ${fileCount === 1 ? "file" : "files"} · ${totalBytes} B · ${errorCount}e/${warnCount}w · fp ${bundleFingerprintHex}`;

  return {
    fileCount,
    totalBytes,
    duplicatePathCount,
    errorCount,
    warnCount,
    autoFixableCount,
    score,
    grade,
    readyToSubmit,
    bundleFingerprintHex,
    findings,
    summary,
  };
}

/**
 * Verify a list of source-tree PR file payloads against path-traversal guards,
 * content allowlist prefixes, allowed extensions (`.json`/`.rhai`), duplicate path
 * collisions, file & total byte budgets, JSON syntax, manifest ID/digest hygiene,
 * and LF/trailing-newline formatting.
 */
export function verifyPrFilePayloads(
  files: ReadonlyArray<{ path: string; content: string }>,
  options?: PrPayloadVerificationOptions,
): PrPayloadVerificationReport {
  const allowlist =
    options?.allowlist && options.allowlist.length > 0
      ? options.allowlist.map((p) => p.trim().replace(/\\/g, "/")).filter(Boolean)
      : [...DEFAULT_PR_ALLOWLIST];
  const maxFileBytes =
    options?.maxFileBytes !== undefined && Number.isFinite(options.maxFileBytes) && options.maxFileBytes > 0
      ? Math.trunc(options.maxFileBytes)
      : 1_048_576;
  const maxPrFiles =
    options?.maxPrFiles !== undefined && Number.isFinite(options.maxPrFiles) && options.maxPrFiles > 0
      ? Math.trunc(options.maxPrFiles)
      : 32;
  const maxTotalBytes =
    options?.maxTotalBytes !== undefined && Number.isFinite(options.maxTotalBytes) && options.maxTotalBytes > 0
      ? Math.trunc(options.maxTotalBytes)
      : 4_194_304;

  const findings: PrPayloadFinding[] = [];
  let totalBytes = 0;
  let duplicatePathCount = 0;
  const seenPaths = new Set<string>();

  if (files.length === 0) {
    findings.push({
      code: "EMPTY_PAYLOAD",
      severity: "error",
      autoFixable: false,
      path: "",
      message: "PR payload contains 0 files.",
    });
  } else if (files.length > maxPrFiles) {
    findings.push({
      code: "FILE_COUNT_OVER_BUDGET",
      severity: "error",
      autoFixable: false,
      path: "",
      message: `PR payload has ${files.length} files (limit ${maxPrFiles}).`,
    });
  }

  for (const f of files) {
    const rawPath = f.path ?? "";
    const content = f.content ?? "";
    const byteLen = utf8BytesPr(content).length;
    totalBytes += byteLen;

    const unsafe = hasUnsafePathTraversal(rawPath);
    const normPath = normalizeCandidatePrPath(rawPath);

    if (unsafe) {
      findings.push({
        code: "PATH_TRAVERSAL_OR_UNSAFE",
        severity: "error",
        autoFixable: false,
        path: rawPath,
        message: `Refused unsafe path '${rawPath}' (empty, NUL byte, or traversal segment).`,
      });
    } else {
      if (rawPath !== normPath) {
        findings.push({
          code: "UNNORMALIZED_PATH",
          severity: "warn",
          autoFixable: true,
          path: rawPath,
          message: `Path '${rawPath}' should use forward slashes without leading '/'.`,
        });
      }
      if (!allowlist.some((prefix) => normPath.startsWith(prefix))) {
        findings.push({
          code: "PATH_OUTSIDE_ALLOWLIST",
          severity: "error",
          autoFixable: false,
          path: normPath,
          message: `Path '${normPath}' is outside allowed content roots.`,
        });
      }
      const lower = normPath.toLowerCase();
      if (!lower.endsWith(".json") && !lower.endsWith(".rhai")) {
        findings.push({
          code: "UNSUPPORTED_EXTENSION",
          severity: "error",
          autoFixable: false,
          path: normPath,
          message: `Path '${normPath}' must end with .json or .rhai.`,
        });
      }
      if (seenPaths.has(normPath)) {
        duplicatePathCount += 1;
        findings.push({
          code: "DUPLICATE_FILE_PATH",
          severity: "error",
          autoFixable: true,
          path: normPath,
          message: `Duplicate file entry for '${normPath}' in the same PR payload.`,
        });
      } else {
        seenPaths.add(normPath);
      }
    }

    if (byteLen === 0 || content.trim().length === 0) {
      findings.push({
        code: "EMPTY_FILE_CONTENT",
        severity: "error",
        autoFixable: false,
        path: normPath || rawPath,
        message: `File '${normPath || rawPath}' has empty content.`,
      });
    } else {
      if (byteLen > maxFileBytes) {
        findings.push({
          code: "FILE_SIZE_OVER_BUDGET",
          severity: "error",
          autoFixable: false,
          path: normPath || rawPath,
          message: `File '${normPath || rawPath}' is ${byteLen} bytes (limit ${maxFileBytes} bytes).`,
        });
      }
      if (content.includes("\r")) {
        findings.push({
          code: "CRLF_LINE_ENDINGS",
          severity: "warn",
          autoFixable: true,
          path: normPath || rawPath,
          message: `File '${normPath || rawPath}' contains CR/CRLF line endings (expected LF).`,
        });
      }
      if (!content.endsWith("\n")) {
        findings.push({
          code: "MISSING_TRAILING_NEWLINE",
          severity: "warn",
          autoFixable: true,
          path: normPath || rawPath,
          message: `File '${normPath || rawPath}' is missing a trailing LF newline.`,
        });
      }
      if (normPath.toLowerCase().endsWith(".json")) {
        try {
          const parsed = JSON.parse(content) as unknown;
          if (
            parsed &&
            typeof parsed === "object" &&
            !Array.isArray(parsed) &&
            normPath.startsWith("crates/tacsim/content/")
          ) {
            const root = parsed as Record<string, unknown>;
            if (root.manifest && typeof root.manifest === "object" && !Array.isArray(root.manifest)) {
              const man = root.manifest as Record<string, unknown>;
              if (typeof man.id !== "string" || !man.id.trim()) {
                findings.push({
                  code: "MISSING_MANIFEST_ID",
                  severity: "error",
                  autoFixable: false,
                  path: normPath,
                  message: `Pack '${normPath}' has a manifest without a non-empty string id.`,
                });
              }
              if (man.digest === ZERO_DIGEST_64) {
                findings.push({
                  code: "UNSIGNED_PLACEHOLDER_DIGEST",
                  severity: "warn",
                  autoFixable: false,
                  path: normPath,
                  message: `Pack '${normPath}' still carries an unsigned 64-zero placeholder digest.`,
                });
              }
            }
          }
        } catch {
          findings.push({
            code: "INVALID_JSON_SYNTAX",
            severity: "error",
            autoFixable: false,
            path: normPath,
            message: `File '${normPath}' is not valid JSON.`,
          });
        }
      }
    }
  }

  if (totalBytes > maxTotalBytes) {
    findings.push({
      code: "TOTAL_BUNDLE_SIZE_OVER_BUDGET",
      severity: "error",
      autoFixable: false,
      path: "",
      message: `Combined PR payload is ${totalBytes} bytes (limit ${maxTotalBytes} bytes).`,
    });
  }

  return buildPrPayloadReportFromFindings(files, totalBytes, duplicatePathCount, findings);
}

/**
 * Parse and verify an offline `content-studio-pr-bundle.json` envelope string
 * (schema version, branch prefix hygiene, per-file payload checks, and bundle fingerprint).
 */
export function parseAndVerifyOfflinePrBundle(
  rawBundleJson: string,
  options?: PrPayloadVerificationOptions,
): OfflinePrBundleVerificationResult {
  const invalid = (msg: string): OfflinePrBundleVerificationResult => {
    const findings: PrPayloadFinding[] = [
      {
        code: "INVALID_BUNDLE_ENVELOPE",
        severity: "error",
        autoFixable: false,
        path: "",
        message: msg,
      },
    ];
    return {
      ok: false,
      schema: 0,
      branch: "",
      baseBranch: "",
      title: "",
      verification: buildPrPayloadReportFromFindings([], 0, 0, findings),
    };
  };

  let parsed: unknown;
  try {
    parsed = JSON.parse(rawBundleJson);
  } catch {
    return invalid("Offline PR bundle is not valid JSON.");
  }
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    return invalid("Offline PR bundle root must be a JSON object.");
  }
  const obj = parsed as Record<string, unknown>;
  const schema = typeof obj.schema === "number" && Number.isFinite(obj.schema) ? Math.trunc(obj.schema) : 0;
  if (schema !== 1) {
    return invalid(`Unsupported offline PR bundle schema '${schema}' (expected 1).`);
  }
  if (!Array.isArray(obj.files)) {
    return invalid("Offline PR bundle is missing a 'files' array.");
  }

  const branch = typeof obj.branch === "string" ? obj.branch.trim() : "";
  const baseBranch = typeof obj.base_branch === "string" ? obj.base_branch.trim() : "";
  const title = typeof obj.title === "string" ? obj.title.trim() : "";

  const files: Array<{ path: string; content: string }> = [];
  for (const item of obj.files) {
    if (!item || typeof item !== "object" || Array.isArray(item)) {
      return invalid("Offline PR bundle 'files' entries must be { path, content } objects.");
    }
    const rec = item as Record<string, unknown>;
    files.push({
      path: typeof rec.path === "string" ? rec.path : "",
      content: typeof rec.content === "string" ? rec.content : "",
    });
  }

  const baseVer = verifyPrFilePayloads(files, options);
  const findings = [...baseVer.findings];
  if (!branch.startsWith("content-studio/")) {
    findings.push({
      code: "NONSTANDARD_BRANCH_PREFIX",
      severity: "warn",
      autoFixable: false,
      path: "",
      message: `Bundle branch '${branch || "(empty)"}' should use the 'content-studio/' prefix.`,
    });
  }

  const verification = buildPrPayloadReportFromFindings(
    files,
    baseVer.totalBytes,
    baseVer.duplicatePathCount,
    findings,
  );
  return {
    ok: verification.readyToSubmit,
    schema,
    branch,
    baseBranch,
    title,
    verification,
  };
}

/**
 * Strictly idempotent 1-click PR payload sanitizer: normalizes non-traversal path
 * separators/leading slashes, deduplicates duplicate paths (keeping latest), converts
 * CR/CRLF to LF, and ensures trailing LF newlines on non-empty files.
 */
export function sanitizePrFilePayloads(
  files: ReadonlyArray<{ path: string; content: string }>,
  options?: PrPayloadVerificationOptions,
): PrPayloadSanitizeResult {
  const beforeReport = verifyPrFilePayloads(files, options);
  let normalizedPaths = 0;
  let dedupedFiles = 0;
  let normalizedLineEndings = 0;
  let addedTrailingNewlines = 0;

  const staged: Array<{ path: string; content: string }> = [];
  const indexByNorm = new Map<string, number>();

  for (const f of files) {
    const rawPath = f.path ?? "";
    let nextPath = rawPath;
    const unsafe = hasUnsafePathTraversal(rawPath);
    if (!unsafe) {
      const norm = normalizeCandidatePrPath(rawPath);
      if (norm !== rawPath) {
        normalizedPaths += 1;
        nextPath = norm;
      }
    }

    let nextContent = f.content ?? "";
    if (nextContent.includes("\r")) {
      nextContent = nextContent.replace(/\r\n/g, "\n").replace(/\r/g, "\n");
      normalizedLineEndings += 1;
    }
    if (nextContent.length > 0 && nextContent.trim().length > 0 && !nextContent.endsWith("\n")) {
      nextContent = `${nextContent}\n`;
      addedTrailingNewlines += 1;
    }

    if (!unsafe) {
      const existingIdx = indexByNorm.get(nextPath);
      if (existingIdx !== undefined) {
        staged[existingIdx] = { path: nextPath, content: nextContent };
        dedupedFiles += 1;
        continue;
      }
      indexByNorm.set(nextPath, staged.length);
    }
    staged.push({ path: nextPath, content: nextContent });
  }

  const fixesApplied =
    normalizedPaths + dedupedFiles + normalizedLineEndings + addedTrailingNewlines;
  const afterReport = verifyPrFilePayloads(staged, options);
  return {
    files: staged,
    changed: fixesApplied > 0,
    fixesApplied,
    normalizedPaths,
    dedupedFiles,
    normalizedLineEndings,
    addedTrailingNewlines,
    beforeReport,
    afterReport,
  };
}
