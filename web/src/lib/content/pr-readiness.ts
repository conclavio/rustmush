// Automated PR Readiness Gate, Schema Risk Classifier & Structured PR Body
// Composer for the Content Studio Source-Tree Workspace (Content Studio PR 40).
import type { PackSummary } from "./store";
import { sha256HexUtf8 } from "./mind-envelope-studio";
import {
  buildPackDependencyDag,
  isStalePin,
  setPinVersion,
  type HeldPackVersion,
  type PackDependencyEdge,
} from "./pack-dependency-dag";
import { computeSemanticDiff } from "./semantic-diff";
import {
  CONTENT_PR_PROGRAM,
  SHIPPED_PINS_PATH,
  buildPreflightPrFiles,
  buildStagedPrFiles,
  formatStagedFileContent,
  fullRepoPath,
  takenVersion,
  versionHolder,
  versionIn,
  writtenBy,
  type PreflightContentPrResponse,
  type StagedWorkspaceFile,
} from "./workspace-pr";

export const MAX_PR_FILE_BYTES = 1024 * 1024; // 1 MiB per staged file
export const MAX_PR_TOTAL_BYTES = 4 * 1024 * 1024; // 4 MiB PR request cap
export const MAX_PR_FILES = 32;

export type PrRiskLevel = "low" | "medium" | "high";
export type ReadinessGateStatus = "pass" | "warn" | "block";
export type PrReadinessVerdict = "ready" | "needs_review" | "blocked";

export interface FileRiskSummary {
  id: string;
  repoPath: string;
  fullPath: string;
  risk: PrRiskLevel;
  reasons: string[];
  addedCount: number;
  changedCount: number;
  removedCount: number;
  bytes: number;
  codeBoundTouched: string[];
  sampleChanges: string[];
}

export interface PrReadinessGate {
  id: string;
  label: string;
  status: ReadinessGateStatus;
  detail: string;
}

export interface PrReadinessReport {
  verdict: PrReadinessVerdict;
  highestRisk: PrRiskLevel;
  score: number;
  blockCount: number;
  warnCount: number;
  totalBytes: number;
  payloadFileCount: number;
  historicalSnapshotCount: number;
  duplicatePaths: string[];
  invalidContentPaths: string[];
  unchangedFileIds: string[];
  publishOrder: string[];
  fileRisks: FileRiskSummary[];
  gates: PrReadinessGate[];
}

export interface SuggestedPrMetadata {
  title: string;
  branchSlug: string;
  families: string[];
}

const PROSE_ONLY_KEYS = new Set([
  "note",
  "desc",
  "short_desc",
  "label",
  "prose",
  "help",
  "persona",
  "background",
  "speech_style",
  "fallback",
  "introduction",
  "completion",
  "instructions",
  "title",
]);

function lastPathSegment(path: string): string {
  const clean = path.replace(/\[\d+\]/g, "");
  const parts = clean.split(".").filter(Boolean);
  return parts[parts.length - 1] ?? "";
}

function classifyRiskRank(r: PrRiskLevel): number {
  return r === "high" ? 3 : r === "medium" ? 2 : 1;
}

const UTF8 = new TextEncoder();

function utf8ByteLength(text: string): number {
  return UTF8.encode(text).length;
}

function validateWireFileContent(path: string, content: string): string | null {
  if (content.includes("\0")) return "contains NUL byte";
  const trimmed = content.trim();
  const lowerPath = path.toLowerCase();
  if (lowerPath.endsWith(".rhai")) {
    if (!trimmed) return "empty Rhai script";
    if (trimmed.startsWith("{")) {
      try {
        const parsed = JSON.parse(trimmed) as unknown;
        if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
          return "contains serialized JSON object instead of raw Rhai";
        }
      } catch {
        // Regular Rhai source that happens to open with `{` block
      }
    }
    return null;
  }
  if (lowerPath.endsWith(".json")) {
    try {
      const parsed = JSON.parse(content) as unknown;
      if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
        return "JSON root must be an object";
      }
      const root = parsed as Record<string, unknown>;
      if ("manifest" in root && root.manifest !== undefined) {
        if (!root.manifest || typeof root.manifest !== "object" || Array.isArray(root.manifest)) {
          return "manifest must be an object with a non-empty string id";
        }
        const manifest = root.manifest as Record<string, unknown>;
        const mid = manifest.id;
        if (typeof mid !== "string" || !mid.trim()) {
          return "manifest.id must be a non-empty string";
        }
        if ("version" in manifest && manifest.version !== undefined) {
          const ver = manifest.version;
          if (typeof ver !== "number" || !Number.isInteger(ver) || ver < 1) {
            return "manifest.version must be a positive integer";
          }
        }
      }
    } catch {
      return "invalid JSON syntax";
    }
  }
  return null;
}

function classifyRepoFamily(repoPath: string): string {
  const norm = repoPath.replace(/\\/g, "/");
  if (norm.includes("world/") || norm.includes("atlas/neighborhood.")) return "station";
  if (norm.includes("cast/") || norm.includes("crew/") || norm.includes("passengers/")) return "cast";
  if (norm.includes("quests/")) return "quest";
  if (norm.includes("units/")) return "unit";
  if (norm.includes("looks/")) return "look";
  if (norm.includes("minds/")) return "mind";
  if (norm.includes("proving/") || norm.includes("field/")) return "encounter";
  if (
    norm.includes("lane/") ||
    norm.includes("atlas/") ||
    norm.includes("relays/") ||
    norm.includes("sky/")
  ) {
    return "corridor";
  }
  if (norm.includes("market/") || norm.includes("industry/")) return "economy";
  if (
    norm.includes("weapons/") ||
    norm.includes("sensors/") ||
    norm.includes("space/") ||
    norm.includes("ammunition/") ||
    norm.includes("plants/") ||
    norm.includes("tools/") ||
    norm.includes("hardware/")
  ) {
    return "component";
  }
  return "content";
}

function cleanFileStem(repoPath: string): string {
  const base = repoPath.replace(/\\/g, "/").split("/").pop() ?? repoPath;
  return base
    .replace(/\.(envelope|manifest)\.json$/i, "")
    .replace(/\.(json|rhai)$/i, "")
    .replace(/^(neighborhood|region)\./i, "");
}

function sanitizeBranchSlug(raw: string): string {
  const cleaned = raw
    .toLowerCase()
    .replace(/[^a-z0-9-]+/g, "-")
    .replace(/-+/g, "-")
    .replace(/^-|-$/g, "")
    .slice(0, 48)
    .replace(/-+$/, "");
  return cleaned || "content-update";
}

/**
 * Evaluate staged workspace files for PR readiness: per-file schema risk,
 * check/sign status, dependency graph integrity, preflight drift, code-bound impact,
 * and true wire payload budget (including preserved historical snapshots, duplicate paths,
 * and content integrity checks matching `crates/mush-content-pr/src/pull_request.rs`).
 */
export function evaluatePrReadiness(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version" | "live_only">> = [],
  codeBoundIds: ReadonlyArray<string> = [],
  preflight: PreflightContentPrResponse | null = null,
): PrReadinessReport {
  const codeBoundSet = new Set(codeBoundIds);
  const preflightByPath = new Map(
    (preflight?.files ?? []).map((f) => [f.path, f]),
  );
  const dag = buildPackDependencyDag(stagedFiles, catalogPacks);
  const wireFiles = buildStagedPrFiles([...stagedFiles]);
  const payloadFileCount = wireFiles.length;
  const historicalSnapshotCount = Math.max(0, payloadFileCount - stagedFiles.length);

  const fileRisks: FileRiskSummary[] = [];
  const unchangedFileIds: string[] = [];
  const allCodeBoundTouched = new Set<string>();
  const heldVersions: string[] = [];
  let emptyDiffCount = 0;

  // Inspect actual wire payload (including historical snapshots) for byte budget, duplicate paths, & format validity.
  // B-113: measure the serialized JSON request body (including escaping overhead) against the 4 MiB server body cap.
  let oversizedFileCount = 0;
  let nearLimitFileCount = 0;
  const seenWirePaths = new Set<string>();
  const duplicatePaths: string[] = [];
  const invalidContentPaths: string[] = [];
  for (const wf of wireFiles) {
    const bLen = utf8ByteLength(wf.content);
    if (bLen > MAX_PR_FILE_BYTES) oversizedFileCount++;
    else if (bLen > MAX_PR_FILE_BYTES * 0.75) nearLimitFileCount++;
    if (seenWirePaths.has(wf.path)) {
      if (!duplicatePaths.includes(wf.path)) duplicatePaths.push(wf.path);
    } else {
      seenWirePaths.add(wf.path);
    }
    const contentErr = validateWireFileContent(wf.path, wf.content);
    if (contentErr) {
      invalidContentPaths.push(`${wf.path} (${contentErr})`);
    }
  }
  const totalBytes =
    wireFiles.length === 0
      ? 0
      : utf8ByteLength(
          JSON.stringify({
            branch_slug: "content-update",
            title: "feat(content): Content Studio update",
            body: "",
            base_branch: "main",
            dry_run: false,
            files: wireFiles,
          }),
        );

  for (const file of stagedFiles) {
    const fullPath = fullRepoPath(file.repoPath);
    const serialized = formatStagedFileContent(file.repoPath, file.currentDoc);
    const fileBytes = utf8ByteLength(serialized);
    const sem = computeSemanticDiff(file.baselineDoc, file.currentDoc, 60);
    const reasons: string[] = [];
    let risk: PrRiskLevel = "low";

    const elevate = (next: PrRiskLevel, reason: string): void => {
      if (classifyRiskRank(next) > classifyRiskRank(risk)) risk = next;
      if (!reasons.includes(reason)) reasons.push(reason);
    };

    if (file.refusals.length > 0) {
      elevate("high", `${file.refusals.length} server check refusal(s)`);
    }

    const pf = preflightByPath.get(fullPath);
    if (pf && (pf.status === "upstream_drift" || pf.status === "invalid")) {
      elevate("high", `Preflight ${pf.status}`);
    }

    if (
      file.repoPath.toLowerCase().endsWith(".rhai") ||
      file.repoPath === "resolution.json" ||
      file.repoPath === "hardware/governed_hardware.json"
    ) {
      elevate("high", "Combat doctrine or core rules table");
    }

    const touchedCodeBound: string[] = [];
    let nonProseMutation = false;

    for (const ch of sem.changes) {
      if (ch.path.startsWith("manifest.requires") || ch.path === "manifest.id") {
        elevate("high", "Manifest dependency or pack identity changed");
      }

      if (ch.kind === "removed") {
        elevate("high", "Removes existing schema keys or entries");
      } else if (ch.kind === "added") {
        elevate("medium", "Adds new entries or fields");
      }

      const leaf = lastPathSegment(ch.path);
      // Every changed pack has a new digest and a higher version.
      if (
        ch.path !== "manifest.digest" &&
        ch.path !== "manifest.version" &&
        !PROSE_ONLY_KEYS.has(leaf)
      ) {
        nonProseMutation = true;
      }

      for (const cbId of codeBoundSet) {
        if (ch.path.includes(cbId)) {
          if (!touchedCodeBound.includes(cbId)) touchedCodeBound.push(cbId);
          allCodeBoundTouched.add(cbId);
        }
      }
    }

    if (sem.truncated) {
      elevate("high", "Large diff truncated beyond 60 semantic changes");
    }

    if (touchedCodeBound.length > 0) {
      elevate("high", `Touches code-bound actor(s): ${touchedCodeBound.join(", ")}`);
    } else if (nonProseMutation && risk === "low") {
      elevate("medium", "Numeric or structural gameplay fields modified");
    }

    const meaningfulChanges = sem.changes.filter(
      (c) => c.path !== "manifest.digest",
    );
    if (meaningfulChanges.length === 0) {
      emptyDiffCount += 1;
      unchangedFileIds.push(file.id);
      if (reasons.length === 0) reasons.push("No semantic delta from baseline");
    } else {
      if (reasons.length === 0) reasons.push("Prose, label, or documentation update");
      const shipped = versionIn(file.repoPath, file.baselineDoc);
      if (shipped !== null && (versionIn(file.repoPath, file.currentDoc) ?? 0) <= shipped) {
        heldVersions.push(`${file.id} ships at version ${shipped}`);
      }
    }

    fileRisks.push({
      id: file.id,
      repoPath: file.repoPath,
      fullPath,
      risk,
      reasons,
      addedCount: sem.addedCount,
      changedCount: sem.changedCount,
      removedCount: sem.removedCount,
      bytes: fileBytes,
      codeBoundTouched: touchedCodeBound,
      sampleChanges: meaningfulChanges.slice(0, 3).map((c) => c.summary),
    });
  }

  const gates: PrReadinessGate[] = [];

  // Gate 1: Check & Digest Signing
  const refusedCount = stagedFiles.filter((f) => f.refusals.length > 0).length;
  const unsignedCount = stagedFiles.filter((f) => !f.checked).length;
  if (stagedFiles.length === 0) {
    gates.push({
      id: "signed",
      label: "Check & Sign",
      status: "warn",
      detail: "No staged files yet.",
    });
  } else if (refusedCount > 0) {
    gates.push({
      id: "signed",
      label: "Check & Sign",
      status: "block",
      detail: `${refusedCount} file(s) failed server schema check.`,
    });
  } else if (unsignedCount > 0) {
    gates.push({
      id: "signed",
      label: "Check & Sign",
      status: "warn",
      detail: `${unsignedCount} file(s) modified but not yet checked/signed.`,
    });
  } else {
    gates.push({
      id: "signed",
      label: "Check & Sign",
      status: "pass",
      detail: `All ${stagedFiles.length} file(s) checked and digest-signed.`,
    });
  }

  // Gate 2: Dependency Graph & Requires Pins. A pack loads only with the exact versions that it pins.
  // Of a pack that is not staged the catalog knows what the server was built with. A pin that is older
  // than that is wrong. Whether the base branch has a newer one, or a pack that only the running world
  // has, is for the preflight to say.
  const stagedNodeIds = new Set(dag.nodes.filter((n) => n.staged).map((n) => n.id));
  const liveOnlyIds = new Set(catalogPacks.filter((p) => p.live_only).map((p) => p.id));
  const drift = dag.edges.filter((e) => e.status === "version_drift");
  const pinText = (e: PackDependencyEdge): string => `${e.fromPackId} pins ${e.toPackId}@${e.requiredVersion}`;
  const stagedDrift = drift
    .filter((e) => stagedNodeIds.has(e.toPackId))
    .map((e) => `${pinText(e)}, staged is ${e.actualVersion}`)
    .join("; ");
  const unstagedDrift = drift
    .filter((e) => !stagedNodeIds.has(e.toPackId))
    .map((e) => `${pinText(e)}, the repository has ${e.actualVersion}`)
    .join("; ");
  const notInBuild = dag.edges
    .filter((e) => e.status === "ok" && !stagedNodeIds.has(e.toPackId))
    .filter((e) => e.requiredVersion !== e.actualVersion || liveOnlyIds.has(e.toPackId))
    .map(pinText)
    .join("; ");
  if (dag.cyclePackIds.length > 0) {
    gates.push({
      id: "dag",
      label: "Dependencies",
      status: "block",
      detail: `Circular manifest dependency detected (${dag.cyclePackIds.join(", ")}).`,
    });
  } else if (stagedDrift) {
    gates.push({
      id: "dag",
      label: "Dependencies",
      status: "block",
      detail: `A pin does not match the staged version: ${stagedDrift}. Run Check & Sign All.`,
    });
  } else if (unstagedDrift) {
    gates.push({
      id: "dag",
      label: "Dependencies",
      status: "block",
      detail: `A pin is out of date: ${unstagedDrift}. Sync the pins.`,
    });
  } else if (notInBuild && !preflight?.ok) {
    gates.push({
      id: "dag",
      label: "Dependencies",
      status: "warn",
      detail: `This server's build does not have a pinned version: ${notInBuild}. The preflight says whether the base branch has it.`,
    });
  } else if (dag.missingCount > 0) {
    gates.push({
      id: "dag",
      label: "Dependencies",
      status: "warn",
      detail: `${dag.missingCount} missing dependency ref(s).`,
    });
  } else {
    gates.push({
      id: "dag",
      label: "Dependencies",
      status: "pass",
      detail: `Acyclic publish order (${dag.publishOrder.length} staged pack(s)).`,
    });
  }

  // A manifest was checked against what the server held then, and its script or envelope may have
  // changed here since.
  const staleManifestPins = findStaleManifestPins(stagedFiles);
  gates.push({
    id: "doctrine",
    label: "Doctrine Digests",
    status: staleManifestPins.length > 0 ? "block" : "pass",
    detail:
      staleManifestPins.length > 0
        ? `${staleManifestPins.join("; ")}. Correct the digest, publish the changed file, and check the manifest again.`
        : "Every staged manifest holds the digests of the files staged with it.",
  });

  // `content-pr` refuses content that moves without its version (Q-53-25).
  gates.push({
    id: "version",
    label: "Versions",
    status: heldVersions.length > 0 ? "block" : "pass",
    detail:
      heldVersions.length > 0
        ? `A changed text needs a higher version: ${heldVersions.join("; ")}. Prepare PR raises it.`
        : "Every changed file has a version above the one that ships.",
  });

  // Gate 3: Source-Tree Preflight Drift
  if (!preflight) {
    gates.push({
      id: "preflight",
      label: "Source Drift",
      status: "warn",
      detail: "Preflight drift check not yet run against target base branch.",
    });
  } else if (preflight.has_conflicts || preflight.has_errors) {
    gates.push({
      id: "preflight",
      label: "Source Drift",
      status: "block",
      detail: `Upstream drift or error detected against ${preflight.base_branch} @ ${preflight.base_sha}.`,
    });
  } else if (preflight.base_stale) {
    gates.push({
      id: "preflight",
      label: "Source Drift",
      status: "warn",
      detail: `Clean against ${preflight.base_branch} @ ${preflight.base_sha}. ${preflight.base_stale}`,
    });
  } else {
    gates.push({
      id: "preflight",
      label: "Source Drift",
      status: "pass",
      detail: `Clean against ${preflight.base_branch} @ ${preflight.base_sha}.`,
    });
  }

  // Gate 4: Code-Bound Impact
  if (allCodeBoundTouched.size > 0) {
    gates.push({
      id: "code_bound",
      label: "Code-Bound",
      status: "warn",
      detail: `Modifies ${allCodeBoundTouched.size} code-bound actor(s): ${Array.from(allCodeBoundTouched).join(", ")}.`,
    });
  } else {
    gates.push({
      id: "code_bound",
      label: "Code-Bound",
      status: "pass",
      detail: "No code-bound actors or signatories altered.",
    });
  }

  // Gate 5: Semantic Diff Non-Empty
  if (stagedFiles.length > 0 && emptyDiffCount > 0) {
    gates.push({
      id: "diffs",
      label: "Clean Diffs",
      status: "warn",
      detail: `${emptyDiffCount} staged file(s) have no semantic changes vs baseline.`,
    });
  } else {
    gates.push({
      id: "diffs",
      label: "Clean Diffs",
      status: "pass",
      detail: "Every staged file carries meaningful semantic edits.",
    });
  }

  // Gate 6: Payload Size Budget & Wire Integrity (matches crates/mush-content-pr/src/pull_request.rs)
  const totalKib = (totalBytes / 1024).toFixed(1);
  const snapshotSuffix =
    historicalSnapshotCount > 0 ? ` incl. ${historicalSnapshotCount} historical snapshot(s)` : "";
  if (duplicatePaths.length > 0) {
    gates.push({
      id: "payload",
      label: "Payload Budget",
      status: "block",
      detail: `Duplicate output repo path(s) detected: ${duplicatePaths.join(", ")}.`,
    });
  } else if (invalidContentPaths.length > 0) {
    gates.push({
      id: "payload",
      label: "Payload Budget",
      status: "block",
      detail: `Invalid staged payload content: ${invalidContentPaths[0]}.`,
    });
  } else if (
    payloadFileCount > MAX_PR_FILES ||
    oversizedFileCount > 0 ||
    totalBytes > MAX_PR_TOTAL_BYTES
  ) {
    gates.push({
      id: "payload",
      label: "Payload Budget",
      status: "block",
      detail: `${totalKib} KiB across ${payloadFileCount} file(s)${snapshotSuffix} exceeds coordinator limits (${MAX_PR_FILES} files, 1 MiB/file, 4 MiB total).`,
    });
  } else if (nearLimitFileCount > 0 || totalBytes > MAX_PR_TOTAL_BYTES * 0.75) {
    gates.push({
      id: "payload",
      label: "Payload Budget",
      status: "warn",
      detail: `${totalKib} KiB across ${payloadFileCount} file(s)${snapshotSuffix} is above 75% of the coordinator size cap.`,
    });
  } else {
    gates.push({
      id: "payload",
      label: "Payload Budget",
      status: "pass",
      detail: `${totalKib} KiB across ${payloadFileCount} file(s)${snapshotSuffix} (within 1 MiB/file, 4 MiB PR cap).`,
    });
  }

  const blockCount = gates.filter((g) => g.status === "block").length;
  const warnCount = gates.filter((g) => g.status === "warn").length;
  const verdict: PrReadinessVerdict =
    blockCount > 0 ? "blocked" : warnCount > 0 ? "needs_review" : "ready";

  let highestRisk: PrRiskLevel = "low";
  for (const fr of fileRisks) {
    if (classifyRiskRank(fr.risk) > classifyRiskRank(highestRisk)) {
      highestRisk = fr.risk;
    }
  }

  const score = Math.max(0, 100 - blockCount * 30 - warnCount * 10);

  return {
    verdict,
    highestRisk,
    score,
    blockCount,
    warnCount,
    totalBytes,
    payloadFileCount,
    historicalSnapshotCount,
    duplicatePaths,
    invalidContentPaths,
    unchangedFileIds,
    publishOrder: dag.publishOrder,
    fileRisks,
    gates,
  };
}

/** Each digest in a staged manifest that is not that of the text this pull request writes. */
function findStaleManifestPins(stagedFiles: ReadonlyArray<StagedWorkspaceFile>): string[] {
  const byPath = new Map(stagedFiles.map((f) => [fullRepoPath(f.repoPath), f]));
  const stale: string[] = [];
  for (const [path, file] of byPath) {
    const doc = file.currentDoc;
    if (!path.endsWith(".manifest.json") || !doc || typeof doc !== "object" || Array.isArray(doc)) continue;
    const stem = path.slice(0, -".manifest.json".length);
    for (const [field, siblingPath] of [
      ["source_sha256", `${stem}.rhai`],
      ["envelope_sha256", `${stem}.envelope.json`],
    ] as const) {
      const sibling = byPath.get(siblingPath);
      if (!sibling || doc[field] === undefined) continue;
      const digest = sha256HexUtf8(formatStagedFileContent(sibling.repoPath, sibling.currentDoc));
      if (doc[field] !== digest) stale.push(`${file.repoPath} needs ${field} ${digest} for ${sibling.repoPath}`);
    }
  }
  return stale;
}

/**
 * Generate a Conventional Commits PR title and sanitized git branch slug from staged workspace files.
 */
export function suggestPrMetadata(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
): SuggestedPrMetadata {
  if (stagedFiles.length === 0) {
    return {
      title: "feat(content): Content Studio update",
      branchSlug: "content-update",
      families: [],
    };
  }
  const families: string[] = [];
  for (const f of stagedFiles) {
    const fam = classifyRepoFamily(f.repoPath);
    if (!families.includes(fam)) families.push(fam);
  }
  const allNew = stagedFiles.every((f) => f.baselineDoc === null);
  const verb = allNew ? "add" : "update";
  const primaryStem = cleanFileStem(stagedFiles[0]!.repoPath);
  const primaryFamily = families[0] ?? "content";

  if (stagedFiles.length === 1) {
    return {
      title: `feat(${primaryFamily}): ${verb} ${primaryStem}`,
      branchSlug: sanitizeBranchSlug(`${primaryFamily}-${primaryStem}-${verb}`),
      families,
    };
  }

  const extra = stagedFiles.length - 1;
  const scope = families.length === 1 ? primaryFamily : "content";
  const title = `feat(${scope}): ${verb} ${primaryStem} and ${extra} other file${extra === 1 ? "" : "s"}`;
  const branchSlug = sanitizeBranchSlug(
    families.length === 1
      ? `${primaryFamily}-${primaryStem}-batch-${stagedFiles.length}`
      : `${primaryStem}-${families.slice(0, 2).join("-")}`,
  );
  return { title, branchSlug, families };
}

/** The words of a verdict. The server alone says what is ready (Q-53-20). */
export function prVerdictLabel(verdict: PrReadinessVerdict): string {
  return verdict === "ready" ? "Clear" : verdict === "blocked" ? "Blocked" : "Needs Review";
}

/** Build a structured reviewer-ready Pull Request markdown description from the readiness report. */
export function composeStructuredPrBody(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  report: PrReadinessReport,
  impact: PrReleaseImpactReport | null = null,
  qualitySectionMarkdown = "",
): string {
  const lines: string[] = [
    "## Content Studio Change Summary",
    "",
    `- **Readiness:** ${prVerdictLabel(report.verdict)} (${report.score}%)`,
    `- **Highest Risk:** ${report.highestRisk.toUpperCase()}`,
    `- **Staged Files:** ${stagedFiles.length}`,
  ];

  if (report.publishOrder.length > 0) {
    lines.push(`- **Publish Order:** ${report.publishOrder.map((p) => `\`${p}\``).join(" -> ")}`);
  }

  lines.push(
    "",
    "### File Risk & Semantic Changes",
    "",
    "| Repo Path | Risk | Changes (+/~/-) | Highlights |",
    "| :--- | :---: | :---: | :--- |",
  );

  for (const fr of report.fileRisks) {
    const highlights =
      fr.sampleChanges.length > 0
        ? fr.sampleChanges.join("; ").replace(/\|/g, "/")
        : fr.reasons.join("; ").replace(/\|/g, "/");
    lines.push(
      `| \`${fr.fullPath}\` | ${fr.risk} | +${fr.addedCount} / ~${fr.changedCount} / -${fr.removedCount} | ${highlights} |`,
    );
  }

  lines.push("", "### Automated Readiness Checklist", "");
  for (const g of report.gates) {
    const box = g.status === "pass" ? "x" : " ";
    lines.push(`- [${box}] **${g.label}** (${g.status}): ${g.detail}`);
  }

  if (impact) {
    const verifyMd = composePrVerificationMarkdown(impact);
    if (verifyMd) {
      lines.push("", verifyMd);
    }
  }

  const trimmedQuality = qualitySectionMarkdown.trim();
  if (trimmedQuality) {
    lines.push("", trimmedQuality);
  }

  return lines.join("\n");
}

export interface PrDomainImpactRow {
  domain: string;
  fileCount: number;
  newFileCount: number;
  highRiskCount: number;
  addedCount: number;
  changedCount: number;
  removedCount: number;
  totalBytes: number;
  fileIds: string[];
}

export type PrCompanionWarningCode =
  | "LATCHED_VERSION_NO_SNAPSHOT"
  | "MISSING_COMPANION_LOOK"
  | "MISSING_COMPANION_CAST"
  | "MISSING_COMPANION_MANIFEST";

export interface PrCompanionWarning {
  code: PrCompanionWarningCode;
  severity: "warn";
  message: string;
  fileIds: string[];
}

export type PrRemediationActionId =
  | "resolve_refusals"
  | "resolve_upstream_drift"
  | "resolve_payload_errors"
  | "resolve_dependency_cycles"
  | "sync_requires_pins"
  | "enable_historical_snapshots"
  | "prune_unchanged"
  | "check_and_sign_all"
  | "run_preflight"
  | "review_companions";

export type PrRemediationPriority = "blocker" | "recommended" | "advisory";

export interface PrRemediationStep {
  actionId: PrRemediationActionId;
  priority: PrRemediationPriority;
  autoFixable: boolean;
  label: string;
  detail: string;
  targetFileIds: string[];
}

export interface PrReleaseImpactReport {
  readiness: PrReadinessReport;
  domains: PrDomainImpactRow[];
  companionWarnings: PrCompanionWarning[];
  recommendedCommands: string[];
  remediationSteps: PrRemediationStep[];
  blockerStepCount: number;
  autoFixableStepCount: number;
  latchedMissingSnapshotIds: string[];
}

/**
 * Analyze multi-pack PR domain blast-radius, cross-pack companion completeness,
 * recommended verification commands, and prioritized auto-remediation steps.
 */
export function analyzePrReleaseImpact(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">> = [],
  codeBoundIds: ReadonlyArray<string> = [],
  preflight: PreflightContentPrResponse | null = null,
): PrReleaseImpactReport {
  const readiness = evaluatePrReadiness(stagedFiles, catalogPacks, codeBoundIds, preflight);
  const dag = buildPackDependencyDag(stagedFiles, catalogPacks);
  const riskById = new Map(readiness.fileRisks.map((fr) => [fr.id, fr]));

  const domainMap = new Map<string, PrDomainImpactRow>();
  const latchedMissingSnapshotIds: string[] = [];
  const newUnitIds: string[] = [];
  const newStationIds: string[] = [];
  const newRhaiIds: string[] = [];
  let hasLook = false;
  let hasCast = false;
  let hasManifestJson = false;

  for (const file of stagedFiles) {
    const domain = classifyRepoFamily(file.repoPath);
    const fr = riskById.get(file.id);
    const isNew = file.baselineDoc === null;
    const lowerPath = file.repoPath.toLowerCase();

    let row = domainMap.get(domain);
    if (!row) {
      row = {
        domain,
        fileCount: 0,
        newFileCount: 0,
        highRiskCount: 0,
        addedCount: 0,
        changedCount: 0,
        removedCount: 0,
        totalBytes: 0,
        fileIds: [],
      };
      domainMap.set(domain, row);
    }
    row.fileCount += 1;
    if (isNew) row.newFileCount += 1;
    if (fr?.risk === "high") row.highRiskCount += 1;
    row.addedCount += fr?.addedCount ?? 0;
    row.changedCount += fr?.changedCount ?? 0;
    row.removedCount += fr?.removedCount ?? 0;
    row.totalBytes += fr?.bytes ?? 0;
    row.fileIds.push(file.id);

    if (domain === "look") hasLook = true;
    if (domain === "cast") hasCast = true;
    if (lowerPath.endsWith(".manifest.json")) hasManifestJson = true;

    if (isNew && domain === "unit") newUnitIds.push(file.id);
    if (isNew && domain === "station") newStationIds.push(file.id);
    if (isNew && lowerPath.endsWith(".rhai")) newRhaiIds.push(file.id);

    if (file.latchedVersion !== null && !file.preserveHistorical) {
      const curVer = versionIn(file.repoPath, file.currentDoc);
      if (curVer !== null && curVer > file.latchedVersion) {
        latchedMissingSnapshotIds.push(file.id);
      }
    }
  }

  const domains = [...domainMap.values()].sort((a, b) =>
    a.domain < b.domain ? -1 : a.domain > b.domain ? 1 : 0,
  );
  const domainSet = new Set(domains.map((d) => d.domain));

  const companionWarnings: PrCompanionWarning[] = [];
  if (latchedMissingSnapshotIds.length > 0) {
    companionWarnings.push({
      code: "LATCHED_VERSION_NO_SNAPSHOT",
      severity: "warn",
      message: `${latchedMissingSnapshotIds.length} latched pack(s) bumped manifest.version without Preserve Historical (-vN) enabled.`,
      fileIds: [...latchedMissingSnapshotIds],
    });
  }
  if (newUnitIds.length > 0 && !hasLook) {
    companionWarnings.push({
      code: "MISSING_COMPANION_LOOK",
      severity: "warn",
      message: "New unit pack(s) staged without a companion look/sprite file in crates/mush-pixel/looks/.",
      fileIds: [...newUnitIds],
    });
  }
  if (newStationIds.length > 0 && !hasCast) {
    companionWarnings.push({
      code: "MISSING_COMPANION_CAST",
      severity: "warn",
      message: "New station neighborhood staged without a companion cast/storefront pack.",
      fileIds: [...newStationIds],
    });
  }
  if (newRhaiIds.length > 0 && !hasManifestJson) {
    companionWarnings.push({
      code: "MISSING_COMPANION_MANIFEST",
      severity: "warn",
      message: "New Rhai mind script staged without a companion .manifest.json doctrine manifest.",
      fileIds: [...newRhaiIds],
    });
  }

  const recommendedCommands: string[] = [];
  const hasContentPackDomain =
    domainSet.has("station") ||
    domainSet.has("cast") ||
    domainSet.has("quest") ||
    domainSet.has("corridor") ||
    domainSet.has("economy") ||
    domainSet.has("encounter");
  if (hasContentPackDomain) {
    recommendedCommands.push("cargo test -p tacsim --test domain_world");
    recommendedCommands.push("cargo test -p tacsim --test domain_economy");
  }
  if (domainSet.has("encounter")) {
    recommendedCommands.push("cargo test -p tacsim --test domain_field");
  }
  if (domainSet.has("unit") || domainSet.has("component")) {
    recommendedCommands.push("cargo test -p tacsim --test domain_arena definitions");
  }
  if (domainSet.has("look")) {
    recommendedCommands.push("cargo test -p mush-pixel");
  }
  if (domainSet.has("mind")) {
    recommendedCommands.push("cargo test -p tacsim --test domain_arena minds");
  }
  if (
    hasContentPackDomain ||
    domainSet.has("unit") ||
    domainSet.has("look")
  ) {
    recommendedCommands.push("cargo test -p mush-contract-tests --test engine_contracts us_spelling");
  }

  const remediationSteps: PrRemediationStep[] = [];
  const refusedIds = stagedFiles.filter((f) => f.refusals.length > 0).map((f) => f.id);
  if (refusedIds.length > 0) {
    remediationSteps.push({
      actionId: "resolve_refusals",
      priority: "blocker",
      autoFixable: false,
      label: "Resolve Server Refusals",
      detail: `${refusedIds.length} file(s) failed server schema validation and must be fixed before opening a PR.`,
      targetFileIds: refusedIds,
    });
  }

  if (preflight && (preflight.has_conflicts || preflight.has_errors)) {
    const driftedPaths = new Set(
      preflight.files
        .filter((pf) => pf.status === "upstream_drift" || pf.status === "invalid")
        .map((pf) => pf.path),
    );
    const driftedIds = stagedFiles
      .filter((f) => driftedPaths.has(fullRepoPath(f.repoPath)))
      .map((f) => f.id);
    remediationSteps.push({
      actionId: "resolve_upstream_drift",
      priority: "blocker",
      autoFixable: false,
      label: "Reconcile Upstream Drift",
      detail: `Preflight detected conflicts or errors against ${preflight.base_branch} @ ${preflight.base_sha}.`,
      targetFileIds: driftedIds,
    });
  }

  const payloadGate = readiness.gates.find((g) => g.id === "payload");
  if (payloadGate?.status === "block") {
    remediationSteps.push({
      actionId: "resolve_payload_errors",
      priority: "blocker",
      autoFixable: false,
      label: "Fix Payload Budget / Format",
      detail: payloadGate.detail,
      targetFileIds: [],
    });
  }

  if (dag.cyclePackIds.length > 0) {
    remediationSteps.push({
      actionId: "resolve_dependency_cycles",
      priority: "blocker",
      autoFixable: false,
      label: "Break Dependency Cycle",
      detail: `Circular manifest.requires cycle detected (${dag.cyclePackIds.join(", ")}).`,
      targetFileIds: [...dag.cyclePackIds],
    });
  }

  if (dag.driftCount > 0) {
    const driftedFromIds: string[] = [];
    for (const e of dag.edges) {
      if (e.status === "version_drift" && !driftedFromIds.includes(e.fromPackId)) {
        driftedFromIds.push(e.fromPackId);
      }
    }
    remediationSteps.push({
      actionId: "sync_requires_pins",
      priority: "recommended",
      autoFixable: true,
      label: "Sync Requires Pins",
      detail: `Synchronize ${dag.driftCount} drifted manifest.requires version pin(s).`,
      targetFileIds: driftedFromIds,
    });
  }

  if (latchedMissingSnapshotIds.length > 0) {
    remediationSteps.push({
      actionId: "enable_historical_snapshots",
      priority: "recommended",
      autoFixable: true,
      label: "Preserve Historical Snapshots",
      detail: `Enable Keep -vN snapshots on ${latchedMissingSnapshotIds.length} version-bumped latched pack(s).`,
      targetFileIds: [...latchedMissingSnapshotIds],
    });
  }

  if (readiness.unchangedFileIds.length > 0) {
    remediationSteps.push({
      actionId: "prune_unchanged",
      priority: "recommended",
      autoFixable: true,
      label: "Prune Unchanged Files",
      detail: `Remove ${readiness.unchangedFileIds.length} staged file(s) carrying zero semantic changes.`,
      targetFileIds: [...readiness.unchangedFileIds],
    });
  }

  const unsignedIds = stagedFiles
    .filter((f) => !f.checked && f.refusals.length === 0)
    .map((f) => f.id);
  if (unsignedIds.length > 0) {
    remediationSteps.push({
      actionId: "check_and_sign_all",
      priority: "recommended",
      autoFixable: false,
      label: "Check & Sign All",
      detail: `Run server schema check and digest signing on ${unsignedIds.length} modified file(s).`,
      targetFileIds: unsignedIds,
    });
  }

  if (!preflight && stagedFiles.length > 0) {
    remediationSteps.push({
      actionId: "run_preflight",
      priority: "recommended",
      autoFixable: false,
      label: "Run Preflight Drift Check",
      detail: "Verify staged files cleanly against the target base branch before opening the PR.",
      targetFileIds: [],
    });
  }

  const nonSnapshotCompanions = companionWarnings.filter(
    (w) => w.code !== "LATCHED_VERSION_NO_SNAPSHOT",
  );
  if (nonSnapshotCompanions.length > 0) {
    const targetIds: string[] = [];
    for (const w of nonSnapshotCompanions) {
      for (const fid of w.fileIds) {
        if (!targetIds.includes(fid)) targetIds.push(fid);
      }
    }
    remediationSteps.push({
      actionId: "review_companions",
      priority: "advisory",
      autoFixable: false,
      label: "Review Companion Packs",
      detail: nonSnapshotCompanions.map((w) => w.message).join(" "),
      targetFileIds: targetIds,
    });
  }

  const blockerStepCount = remediationSteps.filter((s) => s.priority === "blocker").length;
  const autoFixableStepCount = remediationSteps.filter((s) => s.autoFixable).length;

  return {
    readiness,
    domains,
    companionWarnings,
    recommendedCommands,
    remediationSteps,
    blockerStepCount,
    autoFixableStepCount,
    latchedMissingSnapshotIds,
  };
}

/** Render a Markdown Domain Impact & Verification Plan section for structured PR bodies. */
export function composePrVerificationMarkdown(impact: PrReleaseImpactReport): string {
  if (impact.domains.length === 0 && impact.recommendedCommands.length === 0) return "";
  const lines: string[] = [
    "### Domain Impact & Verification Plan",
    "",
    "| Domain | Files | New | High-Risk | Deltas (+/~/-) |",
    "| :--- | :---: | :---: | :---: | :---: |",
  ];
  for (const d of impact.domains) {
    lines.push(
      `| \`${d.domain}\` | ${d.fileCount} | ${d.newFileCount} | ${d.highRiskCount} | +${d.addedCount} / ~${d.changedCount} / -${d.removedCount} |`,
    );
  }
  if (impact.companionWarnings.length > 0) {
    lines.push("", "#### Cross-Pack Advisories", "");
    for (const w of impact.companionWarnings) {
      lines.push(`- **${w.code}**: ${w.message}`);
    }
  }
  if (impact.recommendedCommands.length > 0) {
    lines.push("", "#### Recommended Verification Commands", "", "```bash");
    for (const cmd of impact.recommendedCommands) {
      lines.push(cmd);
    }
    lines.push("```");
  }
  return lines.join("\n");
}

export interface WorkspaceReleasePrepReport {
  /** The changed files whose version is not above that of the baseline or of the running world. */
  latchedNeedsBumpIds: string[];
  latchedNeedsSnapshotIds: string[];
  projectedDriftedPinCount: number;
  projectedDriftedPackIds: string[];
  unchangedPrunableIds: string[];
  breakingRemovalFileIds: string[];
  breakingRemovedEntriesCount: number;
  prepScore: number;
  needsAutoPrep: boolean;
}

export interface WorkspaceVersionBumpEntry {
  id: string;
  fromVersion: number;
  toVersion: number;
}

export interface WorkspaceDocUpdate {
  id: string;
  nextDoc: import("../proto").JsonValue;
}

export interface WorkspaceReleasePrepResult {
  prepared: boolean;
  files: StagedWorkspaceFile[];
  updatedDocs: WorkspaceDocUpdate[];
  prunedIds: string[];
  bumpedVersions: WorkspaceVersionBumpEntry[];
  snapshotsEnabledIds: string[];
  pinsSyncedCount: number;
  pinsSyncedFileIds: string[];
  totalActions: number;
  scoreBefore: number;
  scoreAfter: number;
  summary: string;
}

function cmpOrdinalPrep(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function countRemovedTopLevelEntries(beforeDoc: unknown, afterDoc: unknown): number {
  if (
    !beforeDoc ||
    typeof beforeDoc !== "object" ||
    Array.isArray(beforeDoc) ||
    !afterDoc ||
    typeof afterDoc !== "object" ||
    Array.isArray(afterDoc)
  ) {
    return 0;
  }
  const bEntries = (beforeDoc as Record<string, unknown>).entries;
  const aEntries = (afterDoc as Record<string, unknown>).entries;
  if (
    !bEntries ||
    typeof bEntries !== "object" ||
    Array.isArray(bEntries) ||
    !aEntries ||
    typeof aEntries !== "object" ||
    Array.isArray(aEntries)
  ) {
    return 0;
  }
  const afterMap = aEntries as Record<string, unknown>;
  let removed = 0;
  for (const key of Object.keys(bEntries as Record<string, unknown>)) {
    if (!(key in afterMap)) removed++;
  }
  return removed;
}

function readManifestRequiresList(
  doc: unknown,
): Array<{ id: string; version: number }> {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return [];
  const manifest = (doc as Record<string, unknown>).manifest;
  if (!manifest || typeof manifest !== "object" || Array.isArray(manifest)) return [];
  const rawReqs = (manifest as Record<string, unknown>).requires;
  if (!Array.isArray(rawReqs)) return [];
  const out: Array<{ id: string; version: number }> = [];
  for (const r of rawReqs) {
    if (!r || typeof r !== "object" || Array.isArray(r)) continue;
    const rec = r as Record<string, unknown>;
    const id = typeof rec.id === "string" ? rec.id.trim() : "";
    const ver = rec.version;
    if (id && typeof ver === "number" && Number.isInteger(ver) && ver >= 1) {
      out.push({ id, version: ver });
    }
  }
  return out;
}

/**
 * Audit staged workspace files for version-bump compliance,
 * historical `-vN` snapshot preservation, projected `manifest.requires` version pin drift,
 * unchanged noise files, and breaking top-level `entries.*` removals.
 */
export function analyzeWorkspaceReleasePrep(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">> = [],
): WorkspaceReleasePrepReport {
  const readiness = evaluatePrReadiness(stagedFiles, catalogPacks);
  const unchangedSet = new Set(readiness.unchangedFileIds);
  const unchangedPrunableIds = [...readiness.unchangedFileIds].sort(cmpOrdinalPrep);

  const sortedFiles = [...stagedFiles].sort((a, b) => cmpOrdinalPrep(a.id, b.id));
  const latchedNeedsBumpIds: string[] = [];
  const latchedNeedsSnapshotIds: string[] = [];
  const breakingRemovalFileIds: string[] = [];
  let breakingRemovedEntriesCount = 0;
  const plannedVersions = new Map<string, number>();

  for (const f of sortedFiles) {
    const isUnchanged = unchangedSet.has(f.id);
    const curVer = versionIn(f.repoPath, f.currentDoc);
    const taken = takenVersion(f);
    let willBump = false;

    if (!isUnchanged) {
      if (curVer !== null && curVer <= taken) {
        latchedNeedsBumpIds.push(f.id);
        plannedVersions.set(f.id, taken + 1);
        willBump = true;
      } else if (curVer !== null) {
        plannedVersions.set(f.id, curVer);
      }

      if (
        f.latchedVersion !== null &&
        !f.preserveHistorical &&
        (willBump || (curVer !== null && curVer > f.latchedVersion))
      ) {
        latchedNeedsSnapshotIds.push(f.id);
      }

      if (f.baselineDoc !== null) {
        const removedEntries = countRemovedTopLevelEntries(f.baselineDoc, f.currentDoc);
        if (removedEntries > 0) {
          breakingRemovedEntriesCount += removedEntries;
          breakingRemovalFileIds.push(f.id);
        }
      }
    }
  }

  const effectiveVersionByPack = new Map<string, HeldPackVersion>();
  for (const p of catalogPacks) {
    if (p.id && typeof p.version === "number" && p.version >= 1) {
      effectiveVersionByPack.set(p.id, { version: p.version, staged: false });
    }
  }
  for (const [id, ver] of plannedVersions.entries()) {
    effectiveVersionByPack.set(id, { version: ver, staged: true });
  }

  let projectedDriftedPinCount = 0;
  const projectedDriftedPackIds: string[] = [];
  for (const f of sortedFiles) {
    if (unchangedSet.has(f.id)) continue;
    const reqs = readManifestRequiresList(f.currentDoc);
    let fileHasDrift = false;
    for (const r of reqs) {
      const held = effectiveVersionByPack.get(r.id);
      if (held !== undefined && isStalePin(r.version, held)) {
        projectedDriftedPinCount++;
        fileHasDrift = true;
      }
    }
    if (fileHasDrift) projectedDriftedPackIds.push(f.id);
  }

  let penalty = 0;
  penalty += Math.min(36, latchedNeedsBumpIds.length * 18);
  penalty += Math.min(20, latchedNeedsSnapshotIds.length * 10);
  penalty += Math.min(20, projectedDriftedPinCount * 10);
  penalty += Math.min(12, unchangedPrunableIds.length * 6);
  penalty += Math.min(12, breakingRemovalFileIds.length * 6);

  const prepScore = Math.max(0, Math.min(100, 100 - penalty));
  const needsAutoPrep =
    latchedNeedsBumpIds.length > 0 ||
    latchedNeedsSnapshotIds.length > 0 ||
    projectedDriftedPinCount > 0 ||
    unchangedPrunableIds.length > 0;

  return {
    latchedNeedsBumpIds,
    latchedNeedsSnapshotIds,
    projectedDriftedPinCount,
    projectedDriftedPackIds,
    unchangedPrunableIds,
    breakingRemovalFileIds,
    breakingRemovedEntriesCount,
    prepScore,
    needsAutoPrep,
  };
}

/**
 * 1-click idempotent Source-Tree PR Workspace Release Prep:
 * prunes unchanged files, raises the version of each edited file that needs it, clearing stale digests,
 * enables historical `-vN` snapshots on bumped latched packs, and cascades updated
 * `manifest.requires` version pins across all remaining staged packs.
 */
export function prepareWorkspaceForPr(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">> = [],
): WorkspaceReleasePrepResult {
  const before = analyzeWorkspaceReleasePrep(stagedFiles, catalogPacks);
  if (!before.needsAutoPrep) {
    return {
      prepared: false,
      files: [...stagedFiles],
      updatedDocs: [],
      prunedIds: [],
      bumpedVersions: [],
      snapshotsEnabledIds: [],
      pinsSyncedCount: 0,
      pinsSyncedFileIds: [],
      totalActions: 0,
      scoreBefore: before.prepScore,
      scoreAfter: before.prepScore,
      summary: "Workspace versions, historical snapshots, and dependency pins need no preparation.",
    };
  }

  const pruneSet = new Set(before.unchangedPrunableIds);
  const bumpSet = new Set(before.latchedNeedsBumpIds);
  const prunedIds = [...before.unchangedPrunableIds];
  const bumpedVersions: WorkspaceVersionBumpEntry[] = [];
  const snapshotsEnabledIds: string[] = [];
  const mutatedDocIds = new Set<string>();

  // Step 1: prune unchanged files & copy working file records.
  const nextFiles: StagedWorkspaceFile[] = [];
  for (const f of stagedFiles) {
    if (pruneSet.has(f.id)) continue;
    nextFiles.push({ ...f });
  }

  // Step 2: raise the version of each edited file that another text may be out under.
  const nextById = new Map(nextFiles.map((f) => [f.id, f]));
  const remainingSortedIds = [...nextById.keys()].sort(cmpOrdinalPrep);

  for (const id of remainingSortedIds) {
    const f = nextById.get(id)!;
    const curVer = versionIn(f.repoPath, f.currentDoc);
    if (!bumpSet.has(id) || curVer === null) continue;
    const targetVer = takenVersion(f) + 1;
    const clonedDoc = JSON.parse(JSON.stringify(f.currentDoc)) as import("../proto").JsonValue;
    const holder = versionHolder(f.repoPath, clonedDoc)!;
    holder.version = targetVer;
    delete holder.digest;
    f.currentDoc = clonedDoc;
    f.checked = false;
    f.digest = null;
    mutatedDocIds.add(id);
    bumpedVersions.push({ id, fromVersion: curVer, toVersion: targetVer });
  }

  // Step 3: enable Keep -vN historical snapshots on bumped latched packs.
  for (const id of remainingSortedIds) {
    const f = nextById.get(id)!;
    if (f.latchedVersion === null || f.preserveHistorical) continue;
    const curVer = versionIn(f.repoPath, f.currentDoc);
    if (curVer !== null && curVer > f.latchedVersion) {
      f.preserveHistorical = true;
      snapshotsEnabledIds.push(id);
    }
  }

  // Step 4: cascade manifest.requires version pins against updated versions.
  const liveVersionByPack = new Map<string, HeldPackVersion>();
  for (const p of catalogPacks) {
    if (p.id && typeof p.version === "number" && p.version >= 1) {
      liveVersionByPack.set(p.id, { version: p.version, staged: false });
    }
  }
  for (const id of remainingSortedIds) {
    const { repoPath, currentDoc } = nextById.get(id)!;
    const ver = versionIn(repoPath, currentDoc);
    if (ver !== null) liveVersionByPack.set(id, { version: ver, staged: true });
  }

  let pinsSyncedCount = 0;
  const pinsSyncedFileIds: string[] = [];
  for (const id of remainingSortedIds) {
    const f = nextById.get(id)!;
    const reqs = readManifestRequiresList(f.currentDoc);
    let needsPinUpdate = false;
    for (const r of reqs) {
      const held = liveVersionByPack.get(r.id);
      if (held !== undefined && isStalePin(r.version, held)) {
        needsPinUpdate = true;
        break;
      }
    }
    if (!needsPinUpdate) continue;

    const clonedDoc = mutatedDocIds.has(id)
      ? (f.currentDoc as Record<string, unknown>)
      : (JSON.parse(JSON.stringify(f.currentDoc)) as Record<string, unknown>);
    const manifest = clonedDoc.manifest as Record<string, unknown>;
    const rawReqs = manifest.requires as Array<Record<string, unknown>>;
    for (const rec of rawReqs) {
      if (!rec || typeof rec !== "object" || Array.isArray(rec)) continue;
      const reqId = typeof rec.id === "string" ? rec.id.trim() : "";
      const held = reqId ? liveVersionByPack.get(reqId) : undefined;
      const pinned = typeof rec.version === "number" ? rec.version : 0;
      if (held !== undefined && isStalePin(pinned, held)) {
        setPinVersion(rec, held.version);
        pinsSyncedCount++;
      }
    }
    if ("digest" in manifest) delete manifest.digest;
    f.currentDoc = clonedDoc as import("../proto").JsonValue;
    f.checked = false;
    f.digest = null;
    mutatedDocIds.add(id);
    pinsSyncedFileIds.push(id);
  }

  const updatedDocs: WorkspaceDocUpdate[] = [];
  for (const id of remainingSortedIds) {
    if (mutatedDocIds.has(id)) {
      updatedDocs.push({ id, nextDoc: nextById.get(id)!.currentDoc });
    }
  }

  const totalActions =
    prunedIds.length +
    bumpedVersions.length +
    snapshotsEnabledIds.length +
    pinsSyncedCount;
  const after = analyzeWorkspaceReleasePrep(nextFiles, catalogPacks);

  const parts: string[] = [];
  if (prunedIds.length > 0) parts.push(`${prunedIds.length} unchanged file(s) pruned`);
  if (bumpedVersions.length > 0) parts.push(`${bumpedVersions.length} version(s) raised`);
  if (snapshotsEnabledIds.length > 0) parts.push(`${snapshotsEnabledIds.length} historical snapshot(s) enabled`);
  if (pinsSyncedCount > 0) parts.push(`${pinsSyncedCount} requires pin(s) cascaded`);

  return {
    prepared: totalActions > 0,
    files: nextFiles,
    updatedDocs,
    prunedIds,
    bumpedVersions,
    snapshotsEnabledIds,
    pinsSyncedCount,
    pinsSyncedFileIds,
    totalActions,
    scoreBefore: before.prepScore,
    scoreAfter: after.prepScore,
    summary:
      totalActions > 0
        ? `Prepared PR workspace (${totalActions} action(s): ${parts.join(", ")}) — prep readiness ${before.prepScore}% -> ${after.prepScore}%.`
        : "No automated PR workspace prep actions were applicable.",
  };
}

// =========================================================================
// Dependency-Safe Multi-PR Workspace Wave Splitter & Stacked PR Batch Planner
// (PR 266 / Engine #148)
// =========================================================================

export type PrWavePlanFindingCode =
  | "EMPTY_WORKSPACE"
  | "REFUSED_FILES_BLOCKING_WAVE"
  | "DEPENDENCY_CYCLE_GROUPED"
  | "OVERSIZED_ATOMIC_GROUP";

export interface PrWavePlanOptions {
  maxFilesPerWave?: number;
  maxBytesPerWave?: number;
  baseBranch?: string;
  splitByDomain?: boolean;
}

export interface PrWavePlanFinding {
  severity: "error" | "warning";
  code: PrWavePlanFindingCode;
  targetId: string;
  message: string;
}

export interface PrWaveBundle {
  waveIndex: number;
  waveId: string;
  tier: number;
  suggestedBranch: string;
  baseBranch: string;
  suggestedTitle: string;
  domains: string[];
  fileIds: string[];
  repoPaths: string[];
  fileCount: number;
  totalBytes: number;
  requiresWaveIds: string[];
  hasMindTriad: boolean;
  hasCycle: boolean;
  oversized: boolean;
  refusedFileIds: string[];
  readyToOpen: boolean;
}

export interface WorkspacePrWavePlanReport {
  baseBranch: string;
  maxFilesPerWave: number;
  maxBytesPerWave: number;
  splitByDomain: boolean;
  totalFiles: number;
  totalBytes: number;
  totalWaves: number;
  independentWaveCount: number;
  stackedWaveCount: number;
  readyWaveCount: number;
  blockedWaveCount: number;
  maxDependencyDepth: number;
  mindTriadGroupsKeptAtomic: number;
  cycleGroupCount: number;
  errorCount: number;
  warningCount: number;
  planScore: number;
  waves: PrWaveBundle[];
  findings: PrWavePlanFinding[];
  summary: string;
  markdownPlan: string;
}

function classifyWaveDomain(repoPath: string): string {
  const norm = repoPath.replace(/\\/g, "/");
  if (norm.includes("arenas/")) return "arena";
  if (norm.includes("atlas/region.")) return "region";
  if (norm.includes("space/picket_cast")) return "encounter";
  return classifyRepoFamily(norm);
}

function mindTriadStem(normPath: string): string {
  const lower = normPath.toLowerCase();
  if (lower.endsWith(".manifest.json")) return normPath.slice(0, normPath.length - 14);
  if (lower.endsWith(".envelope.json")) return normPath.slice(0, normPath.length - 14);
  if (lower.endsWith(".rhai")) return normPath.slice(0, normPath.length - 5);
  return "";
}

function formatBytesCompact(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  const kbTenths = Math.floor((bytes / 1024) * 10 + 0.5) / 10;
  return `${kbTenths} KB`;
}

/**
 * Splits a multi-file Content Studio workspace into dependency-safe, atomic
 * PR waves (respecting `manifest.requires` DAG tiers, Mind doctrine triads,
 * cycle safety, domain boundaries, and per-wave file/byte budgets).
 */
export function planWorkspacePrWaves(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  options: PrWavePlanOptions = {},
): WorkspacePrWavePlanReport {
  const maxFilesPerWave = Math.max(
    1,
    Math.min(MAX_PR_FILES, Math.floor(options.maxFilesPerWave ?? 6)),
  );
  const maxBytesPerWave = Math.max(
    4096,
    Math.min(MAX_PR_TOTAL_BYTES, Math.floor(options.maxBytesPerWave ?? 512 * 1024)),
  );
  const baseBranch = (options.baseBranch ?? "main").trim() || "main";
  const splitByDomain = options.splitByDomain ?? true;

  // Deduplicate and sort staged files deterministically by id
  const fileMap = new Map<string, StagedWorkspaceFile>();
  for (const f of stagedFiles) {
    const id = (f?.id ?? "").trim();
    if (!id || fileMap.has(id)) continue;
    fileMap.set(id, f);
  }
  const sortedIds = Array.from(fileMap.keys()).sort(cmpOrdinalPrep);

  if (sortedIds.length === 0) {
    const findings: PrWavePlanFinding[] = [
      {
        severity: "error",
        code: "EMPTY_WORKSPACE",
        targetId: "workspace",
        message: "No staged workspace files are available to split into PR waves.",
      },
    ];
    const summary =
      "PR Wave Plan: advice score 0% · 0 file(s) -> 0 wave(s) (0 parallel, 0 stacked) · 0/0 clear · 1e/0w";
    const markdownPlan = [
      "## Dependency-Safe Multi-PR Workspace Wave Plan",
      "",
      "- **Advice score:** 0% — 1 error(s), 0 warning(s)",
      `- **Budget:** max ${maxFilesPerWave} file(s)/wave · max ${formatBytesCompact(maxBytesPerWave)}/wave · base \`${baseBranch}\``,
      "- **Summary:** 0 file(s) across 0 PR wave(s)",
      "",
      "### Findings",
      "",
      "- **[ERROR / EMPTY_WORKSPACE]** No staged workspace files are available to split into PR waves.",
    ].join("\n");
    return {
      baseBranch,
      maxFilesPerWave,
      maxBytesPerWave,
      splitByDomain,
      totalFiles: 0,
      totalBytes: 0,
      totalWaves: 0,
      independentWaveCount: 0,
      stackedWaveCount: 0,
      readyWaveCount: 0,
      blockedWaveCount: 0,
      maxDependencyDepth: 0,
      mindTriadGroupsKeptAtomic: 0,
      cycleGroupCount: 0,
      errorCount: 1,
      warningCount: 0,
      planScore: 0,
      waves: [],
      findings,
      summary,
      markdownPlan,
    };
  }

  interface FileMeta {
    id: string;
    normPath: string;
    domain: string;
    bytes: number;
    triadStem: string;
    hasRefusals: boolean;
    requiresIds: string[];
  }

  const metaById = new Map<string, FileMeta>();
  const triadBuckets = new Map<string, string[]>();

  for (const id of sortedIds) {
    const f = fileMap.get(id)!;
    const normPath = (f.repoPath ?? "").replace(/\\/g, "/");
    const domain = classifyWaveDomain(normPath);
    const bytes = utf8ByteLength(formatStagedFileContent(f.repoPath, f.currentDoc));
    const triadStem = mindTriadStem(normPath);
    const rawReqs = readManifestRequiresList(f.currentDoc);
    const reqSet = new Set<string>();
    for (const r of rawReqs) {
      if (r.id !== id && fileMap.has(r.id)) {
        reqSet.add(r.id);
      }
    }
    const requiresIds = Array.from(reqSet).sort(cmpOrdinalPrep);
    metaById.set(id, {
      id,
      normPath,
      domain,
      bytes,
      triadStem,
      hasRefusals: (f.refusals?.length ?? 0) > 0,
      requiresIds,
    });
    if (triadStem) {
      const bucket = triadBuckets.get(triadStem) ?? [];
      bucket.push(id);
      triadBuckets.set(triadStem, bucket);
    }
  }

  // Build adjacency for Tarjan SCC (directed requires + undirected triad siblings)
  const sccAdj = new Map<string, Set<string>>();
  for (const id of sortedIds) {
    sccAdj.set(id, new Set<string>());
  }
  for (const id of sortedIds) {
    const m = metaById.get(id)!;
    for (const reqId of m.requiresIds) {
      sccAdj.get(id)!.add(reqId);
    }
  }
  for (const members of triadBuckets.values()) {
    if (members.length < 2) continue;
    for (let k = 0; k + 1 < members.length; k++) {
      const a = members[k]!;
      const b = members[k + 1]!;
      sccAdj.get(a)!.add(b);
      sccAdj.get(b)!.add(a);
    }
  }

  // Tarjan's Strongly Connected Components
  let nextIdx = 0;
  const indexMap = new Map<string, number>();
  const lowLink = new Map<string, number>();
  const onStack = new Set<string>();
  const stack: string[] = [];
  const rawSccs: string[][] = [];

  function strongConnect(v: string): void {
    indexMap.set(v, nextIdx);
    lowLink.set(v, nextIdx);
    nextIdx++;
    stack.push(v);
    onStack.add(v);

    const neighbors = Array.from(sccAdj.get(v)!).sort(cmpOrdinalPrep);
    for (const w of neighbors) {
      if (!indexMap.has(w)) {
        strongConnect(w);
        lowLink.set(v, Math.min(lowLink.get(v)!, lowLink.get(w)!));
      } else if (onStack.has(w)) {
        lowLink.set(v, Math.min(lowLink.get(v)!, indexMap.get(w)!));
      }
    }

    if (lowLink.get(v) === indexMap.get(v)) {
      const comp: string[] = [];
      while (stack.length > 0) {
        const w = stack.pop()!;
        onStack.delete(w);
        comp.push(w);
        if (w === v) break;
      }
      comp.sort(cmpOrdinalPrep);
      rawSccs.push(comp);
    }
  }

  for (const id of sortedIds) {
    if (!indexMap.has(id)) strongConnect(id);
  }

  interface AtomicGroup {
    groupId: string;
    fileIds: string[];
    fileCount: number;
    bytes: number;
    domains: string[];
    primaryDomain: string;
    upstreamGroupIds: string[];
    isMindTriad: boolean;
    hasCycle: boolean;
    tier: number;
  }

  const groupIdOfFile = new Map<string, string>();
  const groupMap = new Map<string, AtomicGroup>();

  for (const comp of rawSccs) {
    const groupId = comp[0]!;
    for (const id of comp) groupIdOfFile.set(id, groupId);
  }

  for (const comp of rawSccs) {
    const groupId = comp[0]!;
    const compSet = new Set(comp);
    let bytes = 0;
    const domSet = new Set<string>();
    const firstStem = metaById.get(comp[0]!)!.triadStem;
    let allSameTriadStem = comp.length >= 2 && firstStem.length > 0;
    let hasInternalRequires = false;
    const upSet = new Set<string>();

    for (const id of comp) {
      const m = metaById.get(id)!;
      bytes += m.bytes;
      domSet.add(m.domain);
      if (m.triadStem !== firstStem) allSameTriadStem = false;
      for (const reqId of m.requiresIds) {
        if (compSet.has(reqId)) {
          hasInternalRequires = true;
        } else {
          const upGroup = groupIdOfFile.get(reqId);
          if (upGroup && upGroup !== groupId) upSet.add(upGroup);
        }
      }
    }

    const isMindTriad = allSameTriadStem && !hasInternalRequires;
    const hasCycle = comp.length >= 2 && !isMindTriad;
    const domains = Array.from(domSet).sort(cmpOrdinalPrep);
    const upstreamGroupIds = Array.from(upSet).sort(cmpOrdinalPrep);

    groupMap.set(groupId, {
      groupId,
      fileIds: comp,
      fileCount: comp.length,
      bytes,
      domains,
      primaryDomain: domains[0] ?? "content",
      upstreamGroupIds,
      isMindTriad,
      hasCycle,
      tier: -1,
    });
  }

  // Compute DAG tier depth for every atomic group
  function computeTier(gid: string): number {
    const g = groupMap.get(gid)!;
    if (g.tier >= 0) return g.tier;
    if (g.upstreamGroupIds.length === 0) {
      g.tier = 0;
      return 0;
    }
    let maxUp = 0;
    for (const u of g.upstreamGroupIds) {
      const ut = computeTier(u);
      if (ut > maxUp) maxUp = ut;
    }
    g.tier = maxUp + 1;
    return g.tier;
  }

  let maxDependencyDepth = 0;
  let mindTriadGroupsKeptAtomic = 0;
  let cycleGroupCount = 0;
  const allGroups = Array.from(groupMap.values());
  for (const g of allGroups) {
    const t = computeTier(g.groupId);
    if (t > maxDependencyDepth) maxDependencyDepth = t;
    if (g.isMindTriad) mindTriadGroupsKeptAtomic++;
    if (g.hasCycle) cycleGroupCount++;
  }

  // Group into (tier, bucketDomain) buckets and pack waves respecting caps
  const bucketMap = new Map<string, { tier: number; bucketDomain: string; groups: AtomicGroup[] }>();
  for (const g of allGroups) {
    const bucketDomain = splitByDomain ? g.primaryDomain : "all";
    const key = `${g.tier}::${bucketDomain}`;
    let b = bucketMap.get(key);
    if (!b) {
      b = { tier: g.tier, bucketDomain, groups: [] };
      bucketMap.set(key, b);
    }
    b.groups.push(g);
  }

  const orderedBuckets = Array.from(bucketMap.values()).sort(
    (a, b) => a.tier - b.tier || cmpOrdinalPrep(a.bucketDomain, b.bucketDomain),
  );

  interface DraftWave {
    tier: number;
    groups: AtomicGroup[];
  }
  const draftWaves: DraftWave[] = [];

  for (const bucket of orderedBuckets) {
    bucket.groups.sort((a, b) => cmpOrdinalPrep(a.groupId, b.groupId));
    let curGroups: AtomicGroup[] = [];
    let curFiles = 0;
    let curBytes = 0;

    for (const g of bucket.groups) {
      if (
        curGroups.length > 0 &&
        (curFiles + g.fileCount > maxFilesPerWave || curBytes + g.bytes > maxBytesPerWave)
      ) {
        draftWaves.push({ tier: bucket.tier, groups: curGroups });
        curGroups = [];
        curFiles = 0;
        curBytes = 0;
      }
      curGroups.push(g);
      curFiles += g.fileCount;
      curBytes += g.bytes;
    }
    if (curGroups.length > 0) {
      draftWaves.push({ tier: bucket.tier, groups: curGroups });
    }
  }

  // Assign 1-based wave indices to groups
  const waveIndexOfGroup = new Map<string, number>();
  for (let wi = 0; wi < draftWaves.length; wi++) {
    for (const g of draftWaves[wi]!.groups) {
      waveIndexOfGroup.set(g.groupId, wi + 1);
    }
  }

  // The wave that each wave's branch grows from, by 1-based index; 0 is the base branch.
  const baseWaveOf: number[] = [0];

  const waves: PrWaveBundle[] = [];
  let totalBytes = 0;
  for (let wi = 0; wi < draftWaves.length; wi++) {
    const dw = draftWaves[wi]!;
    const waveIndex = wi + 1;
    const waveId = `wave_${waveIndex}`;

    const fileIds: string[] = [];
    const domSet = new Set<string>();
    const reqWaveIdxSet = new Set<number>();
    let waveBytes = 0;
    let hasMindTriad = false;
    let hasCycle = false;

    for (const g of dw.groups) {
      if (g.isMindTriad) hasMindTriad = true;
      if (g.hasCycle) hasCycle = true;
      waveBytes += g.bytes;
      for (const fid of g.fileIds) fileIds.push(fid);
      for (const d of g.domains) domSet.add(d);
      for (const u of g.upstreamGroupIds) {
        const uwi = waveIndexOfGroup.get(u);
        if (uwi !== undefined && uwi !== waveIndex) {
          reqWaveIdxSet.add(uwi);
        }
      }
    }

    fileIds.sort(cmpOrdinalPrep);
    const repoPaths = fileIds.map((fid) => metaById.get(fid)!.normPath);
    const refusedFileIds = fileIds.filter((fid) => metaById.get(fid)!.hasRefusals);
    const domains = Array.from(domSet).sort(cmpOrdinalPrep);
    const primaryDomain = domains[0] ?? "content";
    const reqWaveIndices = Array.from(reqWaveIdxSet).sort((a, b) => a - b);
    const requiresWaveIds = reqWaveIndices.map((idx) => `wave_${idx}`);
    const suggestedBranch = `content/wave-${waveIndex}-${primaryDomain}`;
    // A branch has one base, so the waves that this one needs, and theirs, form one line in order.
    const line = new Set<number>();
    for (let idx of reqWaveIndices) {
      for (; idx > 0; idx = baseWaveOf[idx]!) line.add(idx);
    }
    let baseWave = 0;
    for (const idx of Array.from(line).sort((a, b) => a - b)) {
      baseWaveOf[idx] = baseWave;
      baseWave = idx;
    }
    baseWaveOf[waveIndex] = baseWave;
    const suggestedTitle =
      fileIds.length === 1
        ? `feat(content): wave ${waveIndex} — ${primaryDomain} (${fileIds[0]})`
        : `feat(content): wave ${waveIndex} — ${domains.join(" + ")} (${fileIds.length} files)`;
    const oversized = fileIds.length > maxFilesPerWave || waveBytes > maxBytesPerWave;
    const readyToOpen = refusedFileIds.length === 0 && !hasCycle;

    totalBytes += waveBytes;
    waves.push({
      waveIndex,
      waveId,
      tier: dw.tier,
      suggestedBranch,
      baseBranch,
      suggestedTitle,
      domains,
      fileIds,
      repoPaths,
      fileCount: fileIds.length,
      totalBytes: waveBytes,
      requiresWaveIds,
      hasMindTriad,
      hasCycle,
      oversized,
      refusedFileIds,
      readyToOpen,
    });
  }

  for (const w of waves) {
    const baseWave = baseWaveOf[w.waveIndex]!;
    if (baseWave > 0) w.baseBranch = waves[baseWave - 1]!.suggestedBranch;
  }

  // Emit deterministic findings
  const findings: PrWavePlanFinding[] = [];
  for (const w of waves) {
    if (w.refusedFileIds.length > 0) {
      findings.push({
        severity: "error",
        code: "REFUSED_FILES_BLOCKING_WAVE",
        targetId: w.waveId,
        message: `Wave ${w.waveIndex} (${w.suggestedBranch}) contains ${w.refusedFileIds.length} refused file(s): ${w.refusedFileIds.join(", ")}.`,
      });
    }
  }
  for (const w of waves) {
    if (w.hasCycle) {
      findings.push({
        severity: "warning",
        code: "DEPENDENCY_CYCLE_GROUPED",
        targetId: w.waveId,
        message: `Wave ${w.waveIndex} (${w.suggestedBranch}) keeps a circular requires cycle atomic in a single PR.`,
      });
    }
  }
  for (const w of waves) {
    if (w.oversized) {
      findings.push({
        severity: "warning",
        code: "OVERSIZED_ATOMIC_GROUP",
        targetId: w.waveId,
        message: `Wave ${w.waveIndex} (${w.suggestedBranch}) exceeds wave cap (${w.fileCount}/${maxFilesPerWave} files, ${formatBytesCompact(w.totalBytes)}/${formatBytesCompact(maxBytesPerWave)}) due to an atomic group.`,
      });
    }
  }

  let independentWaveCount = 0;
  let readyWaveCount = 0;
  for (const w of waves) {
    if (w.baseBranch === baseBranch) independentWaveCount++;
    if (w.readyToOpen) readyWaveCount++;
  }

  const totalFiles = sortedIds.length;
  const totalWaves = waves.length;
  const stackedWaveCount = totalWaves - independentWaveCount;
  const blockedWaveCount = totalWaves - readyWaveCount;
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const planScore = Math.max(0, Math.min(100, 100 - errorCount * 20 - warningCount * 8));

  const summary = `PR Wave Plan: advice score ${planScore}% · ${totalFiles} file(s) -> ${totalWaves} wave(s) (${independentWaveCount} parallel, ${stackedWaveCount} stacked) · ${readyWaveCount}/${totalWaves} clear · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Dependency-Safe Multi-PR Workspace Wave Plan",
    "",
    `- **Advice score:** ${planScore}% — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Budget:** max ${maxFilesPerWave} file(s)/wave · max ${formatBytesCompact(maxBytesPerWave)}/wave · base \`${baseBranch}\` · splitByDomain=${splitByDomain ? "true" : "false"}`,
    `- **Waves:** ${totalFiles} file(s) (${formatBytesCompact(totalBytes)}) -> ${totalWaves} wave(s) (${independentWaveCount} parallel, ${stackedWaveCount} stacked · max depth ${maxDependencyDepth}) · ${readyWaveCount}/${totalWaves} clear`,
    `- **Atomic Guards:** ${mindTriadGroupsKeptAtomic} mind triad(s) kept atomic · ${cycleGroupCount} dependency cycle group(s)`,
    "",
    "### PR Wave Schedule",
    "",
    "| Wave | Branch | Base | Domains | Files | Size | Depends On | Status |",
    "| :---: | :--- | :--- | :--- | :---: | :---: | :---: | :---: |",
  ];

  for (const w of waves) {
    const depCol = w.requiresWaveIds.length > 0 ? w.requiresWaveIds.join(", ") : "none";
    const statusCol = w.readyToOpen ? "Clear" : "Blocked";
    mdLines.push(
      `| ${w.waveIndex} | \`${w.suggestedBranch}\` | \`${w.baseBranch}\` | ${w.domains.join(", ")} | ${w.fileCount} | ${formatBytesCompact(w.totalBytes)} | ${depCol} | ${statusCol} |`,
    );
  }

  mdLines.push("", "### Wave File Breakdown", "");
  for (const w of waves) {
    mdLines.push(
      `- **Wave ${w.waveIndex} (\`${w.suggestedBranch}\` -> \`${w.baseBranch}\`):** ${w.suggestedTitle}`,
    );
    for (const p of w.repoPaths) {
      mdLines.push(`  - \`${p}\``);
    }
  }

  if (findings.length > 0) {
    mdLines.push("", "### Findings", "");
    for (const f of findings) {
      mdLines.push(`- **[${f.severity.toUpperCase()} / ${f.code}]** ${f.message}`);
    }
  }

  return {
    baseBranch,
    maxFilesPerWave,
    maxBytesPerWave,
    splitByDomain,
    totalFiles,
    totalBytes,
    totalWaves,
    independentWaveCount,
    stackedWaveCount,
    readyWaveCount,
    blockedWaveCount,
    maxDependencyDepth,
    mindTriadGroupsKeptAtomic,
    cycleGroupCount,
    errorCount,
    warningCount,
    planScore,
    waves,
    findings,
    summary,
    markdownPlan: mdLines.join("\n"),
  };
}

// =========================================================================
// Multi-PR Workspace Wave Stack Exporter & Stacked gh CLI Script Generator
// (PR 272 / Engine #154)
// =========================================================================

export type WorkspacePrWaveStackFindingCode =
  | "EMPTY_WAVE_STACK"
  | "BLOCKED_WAVE_REFUSALS"
  | "UNSIGNED_WAVE_FILES"
  | "CYCLIC_WAVE_GROUP";

export interface WorkspacePrWaveStackExportOptions {
  maxFilesPerWave?: number;
  maxBytesPerWave?: number;
  baseBranch?: string;
  splitByDomain?: boolean;
  remoteName?: string;
  draftPr?: boolean;
  /** Who wrote the changes: each commit and pull request names them. */
  author?: string;
}

export interface WorkspacePrWaveStackFinding {
  severity: "error" | "warning";
  code: WorkspacePrWaveStackFindingCode;
  targetId: string;
  message: string;
}

export interface WorkspacePrWaveExportStep {
  waveIndex: number;
  waveId: string;
  suggestedBranch: string;
  baseBranch: string;
  suggestedTitle: string;
  commitMessage: string;
  domains: string[];
  fileIds: string[];
  repoPaths: string[];
  sourcePaths: string[];
  fileCount: number;
  totalBytes: number;
  requiresWaveIds: string[];
  unsignedFileCount: number;
  refusedFileCount: number;
  readyToOpen: boolean;
  executable: boolean;
  stackChainLabel: string;
  prBodyMarkdown: string;
}

export interface WorkspacePrWaveStackExportReport {
  baseBranch: string;
  remoteName: string;
  contentPrefix: string;
  draftPr: boolean;
  totalFiles: number;
  totalBytes: number;
  totalWaves: number;
  independentWaveCount: number;
  stackedWaveCount: number;
  executableWaveCount: number;
  blockedWaveCount: number;
  unsignedTotalCount: number;
  refusedTotalCount: number;
  readyToExecute: boolean;
  errorCount: number;
  warningCount: number;
  exportScore: number;
  steps: WorkspacePrWaveExportStep[];
  findings: WorkspacePrWaveStackFinding[];
  bashScript: string;
  powershellScript: string;
  manifestJson: string;
  summary: string;
}

function escapeShellSingleQuote(val: string): string {
  return val.replace(/'/g, "'\"'\"'");
}

function escapePowerShellSingleQuote(val: string): string {
  return val.replace(/'/g, "''");
}

/** The same JSON in ASCII, since Windows PowerShell reads a script without a byte order mark as ANSI text. */
function asciiJson(json: string): string {
  return json.replace(/[\u0080-\uffff]/g, (ch) => `\\u${ch.charCodeAt(0).toString(16).padStart(4, "0")}`);
}

function blockedWaveNote(s: WorkspacePrWaveExportStep): string {
  return s.readyToOpen && s.unsignedFileCount === 0
    ? `# [blocked] This wave builds on ${s.baseBranch}, which is blocked.`
    : `# [blocked] Resolve ${s.refusedFileCount} refusal(s) and ${s.unsignedFileCount} unsigned file(s) before running this wave.`;
}

const CONTENT_PREFIX = "crates/tacsim/content";

/**
 * The second half of both scripts. A refusal stops the first half with nothing pushed, so the whole script
 * can be run again.
 */
const PUBLISH_WAVES_NOTE = "# The waves are committed. Push them, and open the pull requests.";

/**
 * Compiles a multi-file Content Studio staged workspace into a dependency-safe,
 * ready-to-execute stacked PR export bundle (bash script, Windows PowerShell 5.1
 * script, and structured manifest) built on top of `planWorkspacePrWaves`.
 */
export function buildWorkspacePrWaveStackExport(
  files: readonly StagedWorkspaceFile[],
  options: WorkspacePrWaveStackExportOptions = {},
): WorkspacePrWaveStackExportReport {
  const baseBranch = (options.baseBranch ?? "main").trim() || "main";
  const remoteName = (options.remoteName ?? "origin").trim() || "origin";
  const draftPr = Boolean(options.draftPr);
  const byline = writtenBy(options.author ?? "");

  const plan = planWorkspacePrWaves(files, {
    maxFilesPerWave: options.maxFilesPerWave,
    maxBytesPerWave: options.maxBytesPerWave,
    baseBranch,
    splitByDomain: options.splitByDomain,
  });

  const fileById = new Map<string, StagedWorkspaceFile>();
  for (const f of files) {
    const id = (f?.id ?? "").trim();
    if (id && !fileById.has(id)) fileById.set(id, f);
  }

  const steps: WorkspacePrWaveExportStep[] = [];
  const bundleOfWave = new Map<string, string>();
  const executableBranches = new Set([baseBranch]);
  const findings: WorkspacePrWaveStackFinding[] = [];
  let executableWaveCount = 0;
  let unsignedTotalCount = 0;
  let refusedTotalCount = 0;

  if (plan.waves.length === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_WAVE_STACK",
      targetId: "stack",
      message: "No staged workspace files are available to export as stacked PR waves.",
    });
  } else {
    for (const w of plan.waves) {
      let unsignedInWave = 0;
      for (const fid of w.fileIds) {
        const f = fileById.get(fid);
        if (f && !f.checked) unsignedInWave += 1;
      }
      const refusedInWave = w.refusedFileIds.length;
      unsignedTotalCount += unsignedInWave;
      refusedTotalCount += refusedInWave;

      const executable =
        w.readyToOpen && unsignedInWave === 0 && executableBranches.has(w.baseBranch);
      if (executable) {
        executableWaveCount += 1;
        executableBranches.add(w.suggestedBranch);
      }

      const prFiles = buildPreflightPrFiles(w.fileIds.map((fid) => fileById.get(fid)!));
      bundleOfWave.set(w.waveId, JSON.stringify({ schema: 1, files: prFiles }));
      const sourcePaths = prFiles.map((p) => p.path);
      const commitMessage = `content(studio): ${w.suggestedTitle}`;
      const after = w.requiresWaveIds.length > 0 ? ` (after ${w.requiresWaveIds.join(", ")})` : "";
      const stackChainLabel =
        w.baseBranch === baseBranch
          ? `independent -> ${w.baseBranch}`
          : `stacked on ${w.baseBranch}${after}`;

      const bodyLines: string[] = [
        `## Content Studio Wave ${w.waveIndex}/${plan.totalWaves}: ${w.suggestedTitle}`,
        "",
        `- **Branch:** \`${w.suggestedBranch}\` -> \`${w.baseBranch}\` (${stackChainLabel})`,
        `- **Domains:** ${w.domains.join(", ")} · ${w.fileCount} file(s) (${formatBytesCompact(w.totalBytes)})`,
        "",
        "### Included Files",
        "",
        ...sourcePaths.map((sp) => `- \`${sp}\``),
      ];
      const prBodyMarkdown = bodyLines.join("\n");

      steps.push({
        waveIndex: w.waveIndex,
        waveId: w.waveId,
        suggestedBranch: w.suggestedBranch,
        baseBranch: w.baseBranch,
        suggestedTitle: w.suggestedTitle,
        commitMessage,
        domains: [...w.domains],
        fileIds: [...w.fileIds],
        repoPaths: [...w.repoPaths],
        sourcePaths,
        fileCount: w.fileCount,
        totalBytes: w.totalBytes,
        requiresWaveIds: [...w.requiresWaveIds],
        unsignedFileCount: unsignedInWave,
        refusedFileCount: refusedInWave,
        readyToOpen: w.readyToOpen,
        executable,
        stackChainLabel,
        prBodyMarkdown,
      });

      if (refusedInWave > 0) {
        findings.push({
          severity: "error",
          code: "BLOCKED_WAVE_REFUSALS",
          targetId: w.waveId,
          message: `Wave ${w.waveIndex} (${w.suggestedBranch}) contains ${refusedInWave} refused file(s): ${w.refusedFileIds.join(", ")}.`,
        });
      }
      if (unsignedInWave > 0) {
        findings.push({
          severity: "warning",
          code: "UNSIGNED_WAVE_FILES",
          targetId: w.waveId,
          message: `Wave ${w.waveIndex} (${w.suggestedBranch}) has ${unsignedInWave} unchecked/unsigned file(s); run Check & Sign All before executing.`,
        });
      }
      if (w.hasCycle) {
        findings.push({
          severity: "warning",
          code: "CYCLIC_WAVE_GROUP",
          targetId: w.waveId,
          message: `Wave ${w.waveIndex} (${w.suggestedBranch}) bundles a cyclic manifest dependency group atomically.`,
        });
      }
    }
  }

  const totalWaves = steps.length;
  const blockedWaveCount = totalWaves - executableWaveCount;
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const readyToExecute = totalWaves > 0 && errorCount === 0 && unsignedTotalCount === 0;
  const exportScore =
    totalWaves === 0 ? 0 : Math.max(0, Math.min(100, 100 - errorCount * 20 - warningCount * 8));

  // Build Bash script (LF)
  const bashLines: string[] = [
    "#!/usr/bin/env bash",
    "set -euo pipefail",
    `# Content Studio Stacked PR Wave Export (${totalWaves} wave(s), ${plan.totalFiles} file(s), base '${baseBranch}')`,
    'bundle="$(mktemp)"',
  ];
  const bashPublish: string[] = [];
  for (const s of steps) {
    const draftFlag = draftPr ? " --draft" : "";
    const addArgs = [...s.sourcePaths, SHIPPED_PINS_PATH].map((sp) => `'${escapeShellSingleQuote(sp)}'`).join(" ");
    const bodySummary = `Content Studio Wave ${s.waveIndex}/${totalWaves} (${s.domains.join(", ")}, ${s.fileCount} file(s), ${s.stackChainLabel}). ${byline}`;
    bashLines.push("");
    bashLines.push(`# Wave ${s.waveIndex}/${totalWaves}: ${s.suggestedBranch} (${s.stackChainLabel})`);
    if (!s.executable) {
      bashLines.push(blockedWaveNote(s));
      continue;
    }
    bashLines.push(
      `git checkout -B '${escapeShellSingleQuote(s.suggestedBranch)}' '${escapeShellSingleQuote(s.baseBranch)}'`,
    );
    bashLines.push(`printf '%s' '${escapeShellSingleQuote(bundleOfWave.get(s.waveId)!)}' > "$bundle"`);
    bashLines.push(`${CONTENT_PR_PROGRAM} apply "$bundle" .`);
    bashLines.push(`git add -- ${addArgs}`);
    bashLines.push(`git commit -m '${escapeShellSingleQuote(s.commitMessage)}' -m '${escapeShellSingleQuote(byline)}'`);
    bashPublish.push(
      `git push -u '${escapeShellSingleQuote(remoteName)}' '${escapeShellSingleQuote(s.suggestedBranch)}'`,
      "sleep 3",
      `gh pr create --base '${escapeShellSingleQuote(s.baseBranch)}' --head '${escapeShellSingleQuote(s.suggestedBranch)}' --title '${escapeShellSingleQuote(s.suggestedTitle)}' --body '${escapeShellSingleQuote(bodySummary)}'${draftFlag}`,
    );
  }
  if (bashPublish.length > 0) bashLines.push("", PUBLISH_WAVES_NOTE, ...bashPublish);
  const bashScript = bashLines.join("\n");

  // Build Windows PowerShell 5.1 script (LF, using ; and $LASTEXITCODE)
  const psLines: string[] = [
    "$ErrorActionPreference = 'Stop'",
    `# Content Studio Stacked PR Wave Export (${totalWaves} wave(s), ${plan.totalFiles} file(s), base '${baseBranch}')`,
    "$bundle = [IO.Path]::GetTempFileName()",
  ];
  const psPublish: string[] = [];
  for (const s of steps) {
    const draftFlag = draftPr ? " --draft" : "";
    const addArgs = [...s.sourcePaths, SHIPPED_PINS_PATH].map((sp) => `'${escapePowerShellSingleQuote(sp)}'`).join(", ");
    const bodySummary = `Content Studio Wave ${s.waveIndex}/${totalWaves} (${s.domains.join(", ")}, ${s.fileCount} file(s), ${s.stackChainLabel}). ${byline}`;
    psLines.push("");
    psLines.push(`# Wave ${s.waveIndex}/${totalWaves}: ${s.suggestedBranch} (${s.stackChainLabel})`);
    if (!s.executable) {
      psLines.push(blockedWaveNote(s));
      continue;
    }
    psLines.push(
      `git checkout -B '${escapePowerShellSingleQuote(s.suggestedBranch)}' '${escapePowerShellSingleQuote(s.baseBranch)}'; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }`,
    );
    psLines.push(
      `[IO.File]::WriteAllText($bundle, '${escapePowerShellSingleQuote(asciiJson(bundleOfWave.get(s.waveId)!))}')`,
    );
    psLines.push(`${CONTENT_PR_PROGRAM} apply $bundle .; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }`);
    psLines.push(
      `git add -- ${addArgs}; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }`,
    );
    psLines.push(
      `git commit -m '${escapePowerShellSingleQuote(s.commitMessage)}' -m '${escapePowerShellSingleQuote(byline)}'; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }`,
    );
    psPublish.push(
      `git push -u '${escapePowerShellSingleQuote(remoteName)}' '${escapePowerShellSingleQuote(s.suggestedBranch)}'; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }`,
      "Start-Sleep -Seconds 3",
      `gh pr create --base '${escapePowerShellSingleQuote(s.baseBranch)}' --head '${escapePowerShellSingleQuote(s.suggestedBranch)}' --title '${escapePowerShellSingleQuote(s.suggestedTitle)}' --body '${escapePowerShellSingleQuote(bodySummary)}'${draftFlag}; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }`,
    );
  }
  if (psPublish.length > 0) psLines.push("", PUBLISH_WAVES_NOTE, ...psPublish);
  const powershellScript = psLines.join("\n");

  const manifestObj = {
    schema: "tacsim.studio.pr_wave_stack.v1",
    base_branch: baseBranch,
    remote_name: remoteName,
    content_prefix: CONTENT_PREFIX,
    draft_pr: draftPr,
    ready_to_execute: readyToExecute,
    total_waves: totalWaves,
    executable_wave_count: executableWaveCount,
    blocked_wave_count: blockedWaveCount,
    total_files: plan.totalFiles,
    total_bytes: plan.totalBytes,
    waves: steps.map((s) => ({
      wave_index: s.waveIndex,
      wave_id: s.waveId,
      branch: s.suggestedBranch,
      base_branch: s.baseBranch,
      title: s.suggestedTitle,
      commit_message: s.commitMessage,
      domains: s.domains,
      source_paths: s.sourcePaths,
      requires_wave_ids: s.requiresWaveIds,
      executable: s.executable,
    })),
  };
  const manifestJson = JSON.stringify(manifestObj, null, 2);

  const summary = `PR Wave Stack Export: advice score ${exportScore}% · ${executableWaveCount}/${totalWaves} executable (${plan.independentWaveCount} parallel, ${plan.stackedWaveCount} stacked) · ${plan.totalFiles} file(s) · ${unsignedTotalCount} unsigned · ${errorCount}e/${warningCount}w`;

  return {
    baseBranch,
    remoteName,
    contentPrefix: CONTENT_PREFIX,
    draftPr,
    totalFiles: plan.totalFiles,
    totalBytes: plan.totalBytes,
    totalWaves,
    independentWaveCount: plan.independentWaveCount,
    stackedWaveCount: plan.stackedWaveCount,
    executableWaveCount,
    blockedWaveCount,
    unsignedTotalCount,
    refusedTotalCount,
    readyToExecute,
    errorCount,
    warningCount,
    exportScore,
    steps,
    findings,
    bashScript,
    powershellScript,
    manifestJson,
    summary,
  };
}
