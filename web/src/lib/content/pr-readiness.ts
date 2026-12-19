// Automated PR Readiness Gate, Schema Risk Classifier & Structured PR Body
// Composer for the Content Studio Source-Tree Workspace (Content Studio PR 40).
import type { PackSummary } from "./store";
import { buildPackDependencyDag } from "./pack-dependency-dag";
import { computeSemanticDiff } from "./semantic-diff";
import {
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
  publishOrder: string[];
  fileRisks: FileRiskSummary[];
  gates: PrReadinessGate[];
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

/**
 * Evaluate staged workspace files for PR readiness: per-file schema risk,
 * check/sign status, dependency graph integrity, preflight drift, and code-bound impact.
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

  const fileRisks: FileRiskSummary[] = [];
  const allCodeBoundTouched = new Set<string>();
  let emptyDiffCount = 0;
  let totalBytes = 0;
  let oversizedFileCount = 0;
  let nearLimitFileCount = 0;

  for (const file of stagedFiles) {
    const fullPath = fullRepoPath(file.repoPath);
    const serialized =
      typeof file.currentDoc === "string"
        ? file.currentDoc
        : JSON.stringify(file.currentDoc, null, 2) ?? "";
    const fileBytes = serialized.length;
    totalBytes += fileBytes;
    if (fileBytes > MAX_PR_FILE_BYTES) oversizedFileCount++;
    else if (fileBytes > MAX_PR_FILE_BYTES * 0.75) nearLimitFileCount++;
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
      file.repoPath.endsWith(".rhai") ||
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

  // Gate 6: Payload Size Budget (matches crates/mush-net-web/src/content_pr.rs)
  const totalKib = (totalBytes / 1024).toFixed(1);
  if (
    stagedFiles.length > MAX_PR_FILES ||
    oversizedFileCount > 0 ||
    totalBytes > MAX_PR_TOTAL_BYTES
  ) {
    gates.push({
      id: "payload",
      label: "Payload Budget",
      status: "block",
      detail: `${totalKib} KiB across ${stagedFiles.length} file(s) exceeds coordinator limits (${MAX_PR_FILES} files, 1 MiB/file, 4 MiB total).`,
    });
  } else if (nearLimitFileCount > 0 || totalBytes > MAX_PR_TOTAL_BYTES * 0.75) {
    gates.push({
      id: "payload",
      label: "Payload Budget",
      status: "warn",
      detail: `${totalKib} KiB across ${stagedFiles.length} file(s) is above 75% of the coordinator size cap.`,
    });
  } else {
    gates.push({
      id: "payload",
      label: "Payload Budget",
      status: "pass",
      detail: `${totalKib} KiB across ${stagedFiles.length} file(s) (within 1 MiB/file, 4 MiB PR cap).`,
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
    publishOrder: dag.publishOrder,
    fileRisks,
    gates,
  };
}

/** Build a structured reviewer-ready Pull Request markdown description from the readiness report. */
export function composeStructuredPrBody(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  report: PrReadinessReport,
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

  return lines.join("\n");
}
