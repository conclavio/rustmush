// Pure DOM-free Content Integrity Auditor & Live-World vs. Source Drift Engine.
// Combines the Rust server's whole-project cross-pack audit with live client
// Workspace staging state and release-readiness scoring.
import type { JsonValue } from "../proto";
import type {
  AuditDriftEntry,
  AuditFindingEntry,
  CatalogData,
} from "./store";
import type { StagedWorkspaceFile } from "./workspace-pr";

export type AuditPillarFilter =
  | "all"
  | "stations"
  | "cast"
  | "units"
  | "economy"
  | "corridor"
  | "workspace";

export interface EvaluatedAuditReport {
  catalogLoaded: boolean;
  checkedPacks: number;
  findings: AuditFindingEntry[];
  drift: AuditDriftEntry[];
  errorCount: number;
  warningCount: number;
  driftCount: number;
  uncheckedStagedCount: number;
  readinessScore: number;
  releaseReady: boolean;
}

/**
 * Merge server-side cross-pack audit findings and live-world drift with active
 * local Workspace staging state and client-side catalog fallback checks.
 */
export function evaluateProjectAudit(
  catalog: CatalogData | null,
  stagedFiles: readonly StagedWorkspaceFile[] = [],
): EvaluatedAuditReport {
  const findings: AuditFindingEntry[] = [];
  const drift: AuditDriftEntry[] = [];
  let checkedPacks = catalog?.packs.length ?? 0;

  if (catalog?.audit) {
    checkedPacks = Math.max(checkedPacks, catalog.audit.checked_packs ?? 0);
    if (Array.isArray(catalog.audit.findings)) {
      findings.push(...catalog.audit.findings);
    }
    if (Array.isArray(catalog.audit.drift)) {
      drift.push(...catalog.audit.drift);
    }
  } else if (catalog) {
    // Fallback client-side cross-pack verification when server audit isn't attached
    const lanePackId =
      catalog.packs.find(
        (pk) =>
          pk.repo_path.startsWith("lane/") ||
          pk.repo_path.includes("/lane/") ||
          pk.id.startsWith("tacsim.lane."),
      )?.id ?? "tacsim.lane.ceres_phobos";
    const stationRooms = new Map<string, Set<string>>();
    for (const st of catalog.stations) {
      stationRooms.set(st.pack_id, new Set(st.rooms.map((r) => r.id)));
    }
    for (const port of catalog.ports) {
      if (!port.area) continue;
      const rooms = stationRooms.get(port.area);
      if (!rooms) {
        findings.push({
          severity: "error",
          category: "station",
          pack_id: lanePackId,
          entry_id: port.id,
          message: `Port ${port.id} references unknown neighborhood ${port.area}.`,
          suggestion: "Update port.area or register the station neighborhood pack.",
        });
        continue;
      }
      const prefix = `${port.area}.`;
      for (const [role, rawRef] of Object.entries(port.rooms ?? {})) {
        const roomId = rawRef.startsWith(prefix) ? rawRef.slice(prefix.length) : rawRef;
        if (!rooms.has(roomId)) {
          findings.push({
            severity: "error",
            category: "station",
            pack_id: lanePackId,
            entry_id: port.id,
            message: `Port ${port.id} role ${role} points to missing room ${roomId}.`,
            suggestion: "Add the room in the Station Blueprint editor or update port.rooms.",
          });
        }
      }
    }
    for (const npc of catalog.npcs) {
      if (!npc.room_pack || !npc.room) continue;
      const rooms = stationRooms.get(npc.room_pack);
      const roomNorm = npc.room.startsWith(`${npc.room_pack}.`)
        ? npc.room.slice(npc.room_pack.length + 1)
        : npc.room;
      if (!rooms || (!rooms.has(npc.room) && !rooms.has(roomNorm))) {
        findings.push({
          severity: "error",
          category: "npc",
          pack_id: npc.pack_id,
          entry_id: npc.entry_id,
          message: `Character ${npc.entry_id} assigned to missing room ${npc.room_pack}::${npc.room}.`,
          suggestion: "Relocate the character to an existing station room.",
        });
      }
    }
    for (const pk of catalog.packs) {
      if (pk.retired) {
        drift.push({
          pack_id: pk.id,
          repo_path: pk.repo_path,
          status: "retired",
          shipped_version: pk.version,
          live_version: pk.latched_version,
          detail: "Pack is retired on the live world.",
        });
      } else if (pk.latched_version !== null && pk.latched_version !== pk.version) {
        drift.push({
          pack_id: pk.id,
          repo_path: pk.repo_path,
          status: "version_drift",
          shipped_version: pk.version,
          live_version: pk.latched_version,
          detail: `Live world latched v${pk.latched_version} differs from shipped v${pk.version}.`,
        });
      }
    }
  }

  // Overlay active local Workspace staged files
  let uncheckedStagedCount = 0;
  for (const file of stagedFiles) {
    if (file.refusals.length > 0) {
      findings.unshift({
        severity: "error",
        category: "workspace",
        pack_id: file.id,
        entry_id: file.repoPath,
        message: `Staged draft ${file.repoPath} has ${file.refusals.length} validation refusal(s): ${file.refusals[0]}`,
        suggestion: "Fix the refusal and run Check & Sign before opening a PR.",
      });
    } else if (!file.checked) {
      uncheckedStagedCount++;
      findings.unshift({
        severity: "warning",
        category: "workspace",
        pack_id: file.id,
        entry_id: file.repoPath,
        message: `Staged draft ${file.repoPath} has not been Check & Signed yet.`,
        suggestion: "Run Check & Sign All to compute canonical digests and cascade packs.",
      });
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.length - errorCount;
  const driftCount = drift.length;
  const catalogLoaded =
    checkedPacks > 0 ||
    (catalog !== null &&
      (catalog.stations.length > 0 ||
        catalog.npcs.length > 0 ||
        catalog.units.length > 0 ||
        catalog.ports.length > 0 ||
        catalog.goods.length > 0));
  const penalty = errorCount * 20 + warningCount * 5 + driftCount * 3;
  const readinessScore = catalogLoaded ? Math.max(0, Math.min(100, 100 - penalty)) : 0;
  const releaseReady = catalogLoaded && errorCount === 0 && uncheckedStagedCount === 0;

  return {
    catalogLoaded,
    checkedPacks,
    findings,
    drift,
    errorCount,
    warningCount,
    driftCount,
    uncheckedStagedCount,
    readinessScore,
    releaseReady,
  };
}

/** Map an audit finding category onto its Content Studio Executive Health pillar. */
export function findingMatchesPillar(category: string, pillar: AuditPillarFilter): boolean {
  if (pillar === "all") return true;
  const c = category.trim().toLowerCase();
  if (pillar === "stations") return c === "station";
  if (pillar === "cast") return c === "npc" || c === "quest" || c === "cast";
  if (pillar === "units") {
    return (
      c === "unit" ||
      c === "look" ||
      c === "arena" ||
      c === "encounter" ||
      c === "doctrine" ||
      c === "mind"
    );
  }
  if (pillar === "economy") {
    return c === "industry" || c === "component" || c === "goods" || c === "economy";
  }
  if (pillar === "corridor") return c === "corridor" || c === "port" || c === "relay";
  return c === "workspace";
}

/** Filter audit findings by severity, executive health pillar, and free-text query. */
export function filterAuditFindings(
  report: EvaluatedAuditReport,
  opts: {
    severity?: "all" | "error" | "warning" | "drift";
    pillar?: AuditPillarFilter;
    query?: string;
  } = {},
): AuditFindingEntry[] {
  const sev = opts.severity ?? "all";
  if (sev === "drift") return [];
  const pillar = opts.pillar ?? "all";
  const q = (opts.query ?? "").trim().toLowerCase();
  return report.findings.filter((f) => {
    if (sev !== "all" && f.severity !== sev) return false;
    if (!findingMatchesPillar(f.category, pillar)) return false;
    if (!q) return true;
    return (
      f.pack_id.toLowerCase().includes(q) ||
      f.entry_id.toLowerCase().includes(q) ||
      f.category.toLowerCase().includes(q) ||
      f.message.toLowerCase().includes(q) ||
      f.suggestion.toLowerCase().includes(q)
    );
  });
}

/** Filter live-world drift rows by free-text query. */
export function filterAuditDrift(
  report: EvaluatedAuditReport,
  query = "",
): AuditDriftEntry[] {
  const q = query.trim().toLowerCase();
  if (!q) return report.drift;
  return report.drift.filter(
    (d) =>
      d.pack_id.toLowerCase().includes(q) ||
      d.repo_path.toLowerCase().includes(q) ||
      d.status.toLowerCase().includes(q) ||
      d.detail.toLowerCase().includes(q),
  );
}

/** Format a GitHub-ready Markdown audit report suitable for PR descriptions or release notes. */
export function formatAuditMarkdownReport(
  report: EvaluatedAuditReport,
  pillars?: ReadonlyArray<{
    label: string;
    score: number;
    grade: string;
    headlineMetric: string;
    errorCount: number;
    warningCount: number;
  }>,
): string {
  const statusLabel = !report.catalogLoaded
    ? "Not Loaded"
    : report.releaseReady
      ? "Release Ready"
      : "Action Needed";
  const lines: string[] = [
    `## Content Studio Integrity Audit`,
    `- **Readiness:** ${report.readinessScore}% (${statusLabel})`,
    `- **Coverage:** ${report.checkedPacks} packs · ${report.errorCount} error(s) · ${report.warningCount} warning(s) · ${report.driftCount} live drift`,
  ];
  if (pillars && pillars.length > 0) {
    lines.push("", "### Health Pillars", "| Pillar | Score | Status | Summary |", "|---|---:|---|---|");
    for (const p of pillars) {
      lines.push(`| ${p.label} | ${p.score}% | ${p.grade} | ${p.headlineMetric} (${p.errorCount} err / ${p.warningCount} warn) |`);
    }
  }
  if (report.findings.length > 0) {
    lines.push("", `### Findings (${report.findings.length})`);
    for (const f of report.findings.slice(0, 50)) {
      lines.push(
        `- **[${f.severity.toUpperCase()}]** \`${f.pack_id}\` (${f.category}): ${f.message}${f.suggestion ? ` — _${f.suggestion}_` : ""}`,
      );
    }
  }
  if (report.drift.length > 0) {
    lines.push("", `### Live-World Drift (${report.drift.length})`);
    for (const d of report.drift.slice(0, 50)) {
      lines.push(`- **${d.status}** \`${d.repo_path || d.pack_id}\`: ${d.detail}`);
    }
  }
  if (!report.catalogLoaded) {
    lines.push("", "_Catalog not loaded yet — connect to server and refresh to audit content packs._");
  } else if (report.findings.length === 0 && report.drift.length === 0) {
    lines.push("", "_All audited cross-pack references, station rooms, units, industry recipes, and source digests are clean._");
  }
  return `${lines.join("\n")}\n`;
}

export type DriftSyncKind =
  | "retired_conflict"
  | "staged_version_collision"
  | "live_ahead_of_source"
  | "source_ahead_of_live"
  | "retired_archive"
  | "synced_staged"
  | "live_table_differs";

export interface LiveDriftSyncItem {
  packId: string;
  repoPath: string;
  driftKind: DriftSyncKind;
  severity: "blocker" | "warning" | "info";
  autoFixable: boolean;
  shippedVersion: number;
  liveVersion: number | null;
  stagedVersion: number | null;
  recommendedVersion: number | null;
  actionHint: string;
}

export interface LiveWorldDriftSyncPlan {
  totalDriftCount: number;
  blockerCount: number;
  warningCount: number;
  autoFixableCount: number;
  retiredConflictCount: number;
  retiredArchiveCount: number;
  stagedCollisionCount: number;
  liveAheadCount: number;
  sourceAheadCount: number;
  syncedStagedCount: number;
  syncScore: number;
  grade: "A" | "B" | "C" | "D" | "F";
  readyForPr: boolean;
  items: LiveDriftSyncItem[];
  summary: string;
}

export interface DriftVersionUpdate {
  id: string;
  repoPath: string;
  nextDoc: JsonValue;
  nextVersion: number;
  preserveHistorical: boolean;
}

export interface LiveWorldDriftReconcileResult {
  updates: DriftVersionUpdate[];
  reconciledCount: number;
  skippedRetiredIds: string[];
  actions: string[];
  beforePlan: LiveWorldDriftSyncPlan;
  afterPlan: LiveWorldDriftSyncPlan;
}

function cmpOrdAudit(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function readManifestVersion(doc: JsonValue | null): number {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return 0;
  const man = (doc as Record<string, unknown>).manifest;
  if (!man || typeof man !== "object" || Array.isArray(man)) return 0;
  const v = Number((man as Record<string, unknown>).version ?? 0);
  return Number.isFinite(v) && v > 0 ? Math.round(v) : 0;
}

function driftGradeFromScore(score: number): "A" | "B" | "C" | "D" | "F" {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

/**
 * Analyze live-world vs. source drift against currently staged Workspace edits to
 * detect latch-version collisions, retired-pack edit conflicts, and hot-reload gaps.
 */
export function planLiveWorldDriftSync(
  report: EvaluatedAuditReport,
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc" | "preserveHistorical">> = [],
): LiveWorldDriftSyncPlan {
  const stagedById = new Map<string, Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc" | "preserveHistorical">>();
  for (const f of stagedFiles) stagedById.set(f.id, f);

  const items: LiveDriftSyncItem[] = [];
  let blockerCount = 0;
  let warningCount = 0;
  let autoFixableCount = 0;
  let retiredConflictCount = 0;
  let retiredArchiveCount = 0;
  let stagedCollisionCount = 0;
  let liveAheadCount = 0;
  let sourceAheadCount = 0;
  let syncedStagedCount = 0;

  for (const d of report.drift) {
    const staged = stagedById.get(d.pack_id);
    const stagedVersion = staged ? readManifestVersion(staged.currentDoc) : null;
    const isRetired = d.status === "retired";

    let driftKind: DriftSyncKind;
    let severity: "blocker" | "warning" | "info";
    let autoFixable = false;
    let recommendedVersion: number | null = null;
    let actionHint: string;

    if (isRetired) {
      if (staged) {
        driftKind = "retired_conflict";
        severity = "blocker";
        retiredConflictCount++;
        actionHint = `Pack '${d.pack_id}' is retired on live world; clone to a new pack ID before opening a PR.`;
      } else {
        driftKind = "retired_archive";
        severity = "info";
        retiredArchiveCount++;
        actionHint = `Retired live pack '${d.pack_id}' is archived and untouched in Workspace.`;
      }
    } else if (d.status === "table_override") {
      // A table has no manifest and so no version, which leaves nothing to collide or to bump.
      driftKind = "live_table_differs";
      severity = "info";
      actionHint = staged
        ? `The live table '${d.pack_id}' differs from source; the staged copy brings the source up to date.`
        : `The live table '${d.pack_id}' differs from source; stage it to bring the source up to date.`;
    } else {
      const liveV = d.live_version ?? 0;
      const ceiling = Math.max(d.shipped_version, liveV);
      recommendedVersion = ceiling + 1;

      if (staged) {
        if (liveV > d.shipped_version && stagedVersion === liveV) {
          // A publish raised it to this version. Check raises it again if the text changes.
          driftKind = "synced_staged";
          severity = "info";
          syncedStagedCount++;
          actionHint = `Staged '${d.pack_id}' is at v${liveV}, the version that the running world is trying out.`;
        } else if ((stagedVersion ?? 0) <= ceiling) {
          driftKind = "staged_version_collision";
          severity = "blocker";
          autoFixable = true;
          stagedCollisionCount++;
          actionHint = `Bump staged manifest.version of '${d.pack_id}' to v${recommendedVersion} and preserve historical snapshot.`;
        } else {
          driftKind = "synced_staged";
          severity = "info";
          syncedStagedCount++;
          actionHint = `Staged '${d.pack_id}' is already bumped to v${stagedVersion} (> live v${liveV}).`;
        }
      } else if (liveV > d.shipped_version) {
        driftKind = "live_ahead_of_source";
        severity = "warning";
        liveAheadCount++;
        actionHint = `Live world v${liveV} is ahead of source v${d.shipped_version}; bump to v${recommendedVersion} before editing.`;
      } else {
        driftKind = "source_ahead_of_live";
        severity = "info";
        sourceAheadCount++;
        actionHint = `Source v${d.shipped_version} is ahead of live v${liveV}; ready for reload or latch update.`;
      }
    }

    if (severity === "blocker") blockerCount++;
    else if (severity === "warning") warningCount++;
    if (autoFixable) autoFixableCount++;

    items.push({
      packId: d.pack_id,
      repoPath: d.repo_path || staged?.repoPath || "",
      driftKind,
      severity,
      autoFixable,
      shippedVersion: d.shipped_version,
      liveVersion: d.live_version,
      stagedVersion,
      recommendedVersion,
      actionHint,
    });
  }

  const sevRank = (s: "blocker" | "warning" | "info"): number =>
    s === "blocker" ? 0 : s === "warning" ? 1 : 2;
  items.sort((a, b) => {
    const sr = sevRank(a.severity) - sevRank(b.severity);
    if (sr !== 0) return sr;
    const pc = cmpOrdAudit(a.packId, b.packId);
    if (pc !== 0) return pc;
    return cmpOrdAudit(a.driftKind, b.driftKind);
  });

  const penalty = Math.min(100, blockerCount * 28 + warningCount * 10 + retiredArchiveCount * 2);
  const syncScore = Math.max(0, 100 - penalty);
  const grade = driftGradeFromScore(syncScore);
  const readyForPr = blockerCount === 0;
  const summary = `Drift Sync Grade ${grade} (${syncScore}%): ${items.length} drifted (${blockerCount} blockers, ${warningCount} warnings, ${autoFixableCount} auto-fixable)`;

  return {
    totalDriftCount: items.length,
    blockerCount,
    warningCount,
    autoFixableCount,
    retiredConflictCount,
    retiredArchiveCount,
    stagedCollisionCount,
    liveAheadCount,
    sourceAheadCount,
    syncedStagedCount,
    syncScore,
    grade,
    readyForPr,
    items,
    summary,
  };
}

/**
 * 1-click strictly idempotent reconciler for staged Workspace drafts colliding with
 * live-world latched versions: bumps `manifest.version` to `max(shipped, live) + 1`
 * and flags `preserveHistorical: true`, while safely skipping retired pack conflicts.
 */
export function reconcileStagedDriftVersions(
  report: EvaluatedAuditReport,
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc" | "preserveHistorical">>,
): LiveWorldDriftReconcileResult {
  const beforePlan = planLiveWorldDriftSync(report, stagedFiles);
  const stagedById = new Map<string, Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc" | "preserveHistorical">>();
  for (const f of stagedFiles) stagedById.set(f.id, f);

  const updates: DriftVersionUpdate[] = [];
  const skippedRetiredIds: string[] = [];
  const actions: string[] = [];
  const updatedById = new Map<string, DriftVersionUpdate>();

  for (const item of beforePlan.items) {
    if (item.driftKind === "retired_conflict") {
      if (!skippedRetiredIds.includes(item.packId)) skippedRetiredIds.push(item.packId);
      continue;
    }
    if (item.driftKind !== "staged_version_collision" || item.recommendedVersion === null) {
      continue;
    }
    const staged = stagedById.get(item.packId);
    if (!staged) continue;
    const cloned = JSON.parse(JSON.stringify(staged.currentDoc)) as Record<string, unknown>;
    const man = cloned?.manifest as Record<string, unknown> | undefined;
    if (!man || typeof man !== "object" || Array.isArray(man)) continue;
    man.version = item.recommendedVersion;

    const upd: DriftVersionUpdate = {
      id: staged.id,
      repoPath: staged.repoPath,
      nextDoc: cloned as JsonValue,
      nextVersion: item.recommendedVersion,
      preserveHistorical: true,
    };
    updates.push(upd);
    updatedById.set(staged.id, upd);
    actions.push(
      `Bumped '${staged.id}' manifest.version to v${item.recommendedVersion} (past live v${item.liveVersion ?? 0}) with historical snapshot preservation.`,
    );
  }

  skippedRetiredIds.sort(cmpOrdAudit);

  const virtualFiles = stagedFiles.map((f) => {
    const u = updatedById.get(f.id);
    return u ? { ...f, currentDoc: u.nextDoc, preserveHistorical: u.preserveHistorical } : f;
  });
  const afterPlan = planLiveWorldDriftSync(report, virtualFiles);

  return {
    updates,
    reconciledCount: updates.length,
    skippedRetiredIds,
    actions,
    beforePlan,
    afterPlan,
  };
}
