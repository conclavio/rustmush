// Automated PR Readiness Gate, Schema Risk Classifier & Structured PR Body
// Composer for the Content Studio Source-Tree Workspace (Content Studio PR 40).
import type { PackSummary } from "./store";
import { buildPackDependencyDag } from "./pack-dependency-dag";
import { computeSemanticDiff } from "./semantic-diff";
import {
  buildStagedPrFiles,
  formatStagedFileContent,
  fullRepoPath,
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
 * and content integrity checks matching `crates/mush-net-web/src/content_pr.rs`).
 */
export function evaluatePrReadiness(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">> = [],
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
      } else if (ch.path === "manifest.version") {
        elevate("medium", "Manifest version bumped");
      }

      if (ch.kind === "removed") {
        elevate("high", "Removes existing schema keys or entries");
      } else if (ch.kind === "added") {
        elevate("medium", "Adds new entries or fields");
      }

      const leaf = lastPathSegment(ch.path);
      if (
        ch.path !== "manifest.digest" &&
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
    } else if (reasons.length === 0) {
      reasons.push("Prose, label, or documentation update");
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

  // Gate 2: Dependency Graph & Requires Pins
  if (dag.cyclePackIds.length > 0) {
    gates.push({
      id: "dag",
      label: "Dependencies",
      status: "block",
      detail: `Circular manifest dependency detected (${dag.cyclePackIds.join(", ")}).`,
    });
  } else if (dag.driftCount > 0 || dag.missingCount > 0) {
    gates.push({
      id: "dag",
      label: "Dependencies",
      status: "warn",
      detail: `${dag.driftCount} drifted pin(s), ${dag.missingCount} missing dependency ref(s).`,
    });
  } else {
    gates.push({
      id: "dag",
      label: "Dependencies",
      status: "pass",
      detail: `Acyclic publish order (${dag.publishOrder.length} staged pack(s)).`,
    });
  }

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

  // Gate 6: Payload Size Budget & Wire Integrity (matches crates/mush-net-web/src/content_pr.rs)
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

/** Build a structured reviewer-ready Pull Request markdown description from the readiness report. */
export function composeStructuredPrBody(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  report: PrReadinessReport,
  impact: PrReleaseImpactReport | null = null,
  qualitySectionMarkdown = "",
): string {
  const verdictLabel =
    report.verdict === "ready"
      ? "Ready"
      : report.verdict === "blocked"
        ? "Blocked"
        : "Needs Review";
  const lines: string[] = [
    "## Content Studio Change Summary",
    "",
    `- **Readiness:** ${verdictLabel} (${report.score}%)`,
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

function readManifestVersionInt(doc: unknown): number | null {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return null;
  const m = (doc as Record<string, unknown>).manifest;
  if (!m || typeof m !== "object" || Array.isArray(m)) return null;
  const v = (m as Record<string, unknown>).version;
  return typeof v === "number" && Number.isInteger(v) && v >= 1 ? v : null;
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
      const curVer = readManifestVersionInt(file.currentDoc);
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
    recommendedCommands.push("cargo test -p tacsim --test content_packs");
  }
  if (domainSet.has("unit") || domainSet.has("component")) {
    recommendedCommands.push("cargo test -p tacsim --test unit_catalog");
  }
  if (domainSet.has("look")) {
    recommendedCommands.push("cargo test -p mush-pixel");
  }
  if (domainSet.has("mind")) {
    recommendedCommands.push("cargo test -p tacsim --test minds");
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

export type WorkspacePrepGrade = "A" | "B" | "C" | "D" | "F";

export interface WorkspaceReleasePrepReport {
  latchedNeedsBumpIds: string[];
  latchedNeedsSnapshotIds: string[];
  projectedDriftedPinCount: number;
  projectedDriftedPackIds: string[];
  unchangedPrunableIds: string[];
  breakingRemovalFileIds: string[];
  breakingRemovedEntriesCount: number;
  prepScore: number;
  prepGrade: WorkspacePrepGrade;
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

function gradeForPrepScore(score: number): WorkspacePrepGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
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
 * Audit staged workspace files for latched pack version-bump compliance,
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
    const curVer = readManifestVersionInt(f.currentDoc);
    let willBump = false;

    if (!isUnchanged) {
      if (f.latchedVersion !== null && curVer !== null && curVer <= f.latchedVersion) {
        latchedNeedsBumpIds.push(f.id);
        plannedVersions.set(f.id, f.latchedVersion + 1);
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

  const effectiveVersionByPack = new Map<string, number>();
  for (const p of catalogPacks) {
    if (p.id && typeof p.version === "number" && p.version >= 1) {
      effectiveVersionByPack.set(p.id, p.version);
    }
  }
  for (const [id, ver] of plannedVersions.entries()) {
    effectiveVersionByPack.set(id, ver);
  }

  let projectedDriftedPinCount = 0;
  const projectedDriftedPackIds: string[] = [];
  for (const f of sortedFiles) {
    if (unchangedSet.has(f.id)) continue;
    const reqs = readManifestRequiresList(f.currentDoc);
    let fileHasDrift = false;
    for (const r of reqs) {
      const targetVer = effectiveVersionByPack.get(r.id);
      if (targetVer !== undefined && targetVer !== r.version) {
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
  const prepGrade = gradeForPrepScore(prepScore);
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
    prepGrade,
    needsAutoPrep,
  };
}

/**
 * 1-click idempotent Source-Tree PR Workspace Release Prep:
 * prunes unchanged files, auto-bumps edited latched packs (+1) clearing stale digests,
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
      summary: "Workspace versions, historical snapshots, and dependency pins are already PR-ready.",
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

  // Step 2: auto-bump edited latched packs whose manifest.version <= latchedVersion.
  const nextById = new Map(nextFiles.map((f) => [f.id, f]));
  const remainingSortedIds = [...nextById.keys()].sort(cmpOrdinalPrep);

  for (const id of remainingSortedIds) {
    const f = nextById.get(id)!;
    if (!bumpSet.has(id) || f.latchedVersion === null) continue;
    const curVer = readManifestVersionInt(f.currentDoc);
    if (curVer === null || curVer > f.latchedVersion) continue;
    const targetVer = f.latchedVersion + 1;
    const clonedDoc = JSON.parse(JSON.stringify(f.currentDoc)) as Record<string, unknown>;
    const manifest = clonedDoc.manifest as Record<string, unknown>;
    manifest.version = targetVer;
    if ("digest" in manifest) delete manifest.digest;
    f.currentDoc = clonedDoc as import("../proto").JsonValue;
    f.checked = false;
    f.digest = null;
    mutatedDocIds.add(id);
    bumpedVersions.push({ id, fromVersion: curVer, toVersion: targetVer });
  }

  // Step 3: enable Keep -vN historical snapshots on bumped latched packs.
  for (const id of remainingSortedIds) {
    const f = nextById.get(id)!;
    if (f.latchedVersion === null || f.preserveHistorical) continue;
    const curVer = readManifestVersionInt(f.currentDoc);
    if (curVer !== null && curVer > f.latchedVersion) {
      f.preserveHistorical = true;
      snapshotsEnabledIds.push(id);
    }
  }

  // Step 4: cascade manifest.requires version pins against updated versions.
  const liveVersionByPack = new Map<string, number>();
  for (const p of catalogPacks) {
    if (p.id && typeof p.version === "number" && p.version >= 1) {
      liveVersionByPack.set(p.id, p.version);
    }
  }
  for (const id of remainingSortedIds) {
    const ver = readManifestVersionInt(nextById.get(id)!.currentDoc);
    if (ver !== null) liveVersionByPack.set(id, ver);
  }

  let pinsSyncedCount = 0;
  const pinsSyncedFileIds: string[] = [];
  for (const id of remainingSortedIds) {
    const f = nextById.get(id)!;
    const reqs = readManifestRequiresList(f.currentDoc);
    let needsPinUpdate = false;
    for (const r of reqs) {
      const targetVer = liveVersionByPack.get(r.id);
      if (targetVer !== undefined && targetVer !== r.version) {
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
      const targetVer = reqId ? liveVersionByPack.get(reqId) : undefined;
      if (targetVer !== undefined && rec.version !== targetVer) {
        rec.version = targetVer;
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
  if (bumpedVersions.length > 0) parts.push(`${bumpedVersions.length} latched pack(s) version-bumped`);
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
