// Pure DOM-free Content Integrity Auditor & Live-World vs. Source Drift Engine.
// Combines the Rust server's whole-project cross-pack audit with live client
// Workspace staging state and release-readiness scoring.
import type {
  AuditDriftEntry,
  AuditFindingEntry,
  CatalogData,
} from "./store";
import type { StagedWorkspaceFile } from "./workspace-pr";

export interface EvaluatedAuditReport {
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
          pack_id: "tacsim.lane.ceres_phobos",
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
            pack_id: "tacsim.lane.ceres_phobos",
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
  const penalty = errorCount * 20 + warningCount * 5 + driftCount * 3;
  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const releaseReady = errorCount === 0 && uncheckedStagedCount === 0;

  return {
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
