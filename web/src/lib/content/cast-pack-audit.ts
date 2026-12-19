// Cast Pack Health Auditor, Lore-Pool Coverage Matrix, and Pack-Wide Interface
// Command Synchronizer (Content Studio PR 39).
import type { JsonValue } from "../proto";
import {
  applyNpcModelToDoc,
  type LorePoolEditorModel,
  type NpcEditorModel,
} from "./npc-editor";
import type { CatalogData } from "./store";

export interface CastAuditFinding {
  severity: "error" | "warning";
  code: string;
  targetKind: "npc" | "lore";
  entryId: string;
  message: string;
}

export interface LorePoolCoverageRow {
  entryId: string;
  tag: string;
  factCount: number;
  publicCount: number;
  guardedCount: number;
  secretCount: number;
  subscribers: string[];
  orphan: boolean;
}

export interface CastPackAuditReport {
  npcCount: number;
  enabledCount: number;
  lorePoolCount: number;
  tierCounts: { major: number; minor: number; extra: number };
  roleCounts: { station: number; crew: number; passenger: number };
  totalDailyTokens: number;
  driftedCommandCount: number;
  loreCoverage: LorePoolCoverageRow[];
  findings: CastAuditFinding[];
  errorCount: number;
  warningCount: number;
  packScore: number;
}

// Matches `mush_npc::profile::MAX_PROFILE_COMMAND_REFS` (crates/mush-npc/src/profile.rs:279-281).
export const MAX_PROFILE_COMMAND_REFS = 8;

// Crew hiring lives under `+sortie` (`crates/tacsim/src/detachment/crew/commands.rs:9-18`).
const INTERFACE_COMMAND_MAP: Record<string, string> = {
  hire: "+sortie",
  passenger: "+passage",
  quest: "+quest",
  coop: "+coop",
};

function missingCommandsFor(npc: NpcEditorModel): string[] {
  const existing = new Set(npc.commandRefs.map((c) => c.trim()));
  const missing: string[] = [];
  for (const iface of npc.interfaces) {
    const cmd = INTERFACE_COMMAND_MAP[iface];
    if (cmd && !existing.has(cmd) && !missing.includes(cmd)) {
      missing.push(cmd);
    }
  }
  return missing;
}

/**
 * Audit a full cast/crew/passenger pack for room links, lore-pool coverage,
 * interface/command parity, fallback safety, duplicate personas, and contract terms.
 */
export function auditCastPack(
  npcs: NpcEditorModel[],
  lorePools: LorePoolEditorModel[],
  catalog: CatalogData | null,
): CastPackAuditReport {
  const tierCounts = { major: 0, minor: 0, extra: 0 };
  const roleCounts = { station: 0, crew: 0, passenger: 0 };
  let enabledCount = 0;
  let totalDailyTokens = 0;
  let driftedCommandCount = 0;
  const findings: CastAuditFinding[] = [];

  const stationRooms = new Map<string, Set<string>>();
  if (catalog) {
    for (const st of catalog.stations) {
      stationRooms.set(
        st.pack_id,
        new Set(st.rooms.map((r) => r.id)),
      );
    }
  }

  const knownLoreTags = new Set<string>();
  for (const pool of lorePools) {
    if (pool.tag.trim()) knownLoreTags.add(pool.tag.trim());
  }
  if (catalog) {
    for (const pool of catalog.lore_pools) {
      if (pool.tag.trim()) knownLoreTags.add(pool.tag.trim());
    }
  }

  const subscribersByTag = new Map<string, string[]>();
  const personaSeen = new Map<string, string>();

  for (const npc of npcs) {
    tierCounts[npc.tier] += 1;
    roleCounts[npc.role] += 1;
    if (npc.enabled) {
      enabledCount += 1;
      totalDailyTokens += npc.dailyTokens ?? (npc.tier === "major" ? 1600 : npc.tier === "extra" ? 400 : 800);
    }

    // Room placement validation against loaded station catalog
    if (stationRooms.size > 0) {
      const rooms = stationRooms.get(npc.roomPack);
      const roomNorm =
        npc.roomPack && npc.room.startsWith(`${npc.roomPack}.`)
          ? npc.room.slice(npc.roomPack.length + 1)
          : npc.room;
      if (!rooms) {
        findings.push({
          severity: "error",
          code: "BROKEN_CAST_STATION",
          targetKind: "npc",
          entryId: npc.entryId,
          message: `${npc.name} references unknown station pack '${npc.roomPack}'.`,
        });
      } else if (!rooms.has(npc.room) && !rooms.has(roomNorm)) {
        findings.push({
          severity: "error",
          code: "BROKEN_CAST_ROOM",
          targetKind: "npc",
          entryId: npc.entryId,
          message: `${npc.name} is placed in missing room '${npc.room}' on ${npc.roomPack}.`,
        });
      }
    }

    // Interface <-> command_refs parity & MAX_PROFILE_COMMAND_REFS cap
    if (npc.commandRefs.length > MAX_PROFILE_COMMAND_REFS) {
      findings.push({
        severity: "error",
        code: "TOO_MANY_COMMAND_REFS",
        targetKind: "npc",
        entryId: npc.entryId,
        message: `${npc.name} declares ${npc.commandRefs.length} command refs (loader cap is ${MAX_PROFILE_COMMAND_REFS}).`,
      });
    }
    const missingCmds = missingCommandsFor(npc);
    if (missingCmds.length > 0) {
      driftedCommandCount += 1;
      findings.push({
        severity: "warning",
        code: "MISSING_COMMAND_REF",
        targetKind: "npc",
        entryId: npc.entryId,
        message: `${npc.name} exposes interface(s) missing command ref(s): ${missingCmds.join(", ")}.`,
      });
    }

    // Fallback safety
    if (npc.fallback.length === 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_FALLBACK",
        targetKind: "npc",
        entryId: npc.entryId,
        message: `${npc.name} has no offline fallback lines.`,
      });
    }

    // Duplicate persona check
    const normPersona = npc.persona.trim().toLowerCase();
    if (normPersona.length >= 20) {
      const prior = personaSeen.get(normPersona);
      if (prior) {
        findings.push({
          severity: "warning",
          code: "DUPLICATE_PERSONA",
          targetKind: "npc",
          entryId: npc.entryId,
          message: `${npc.name} shares identical persona prose with ${prior}.`,
        });
      } else {
        personaSeen.set(normPersona, npc.entryId);
      }
    }

    // Lore tags tracking & dangling tag check (deduplicated per NPC)
    const npcSeenTags = new Set<string>();
    for (const rawTag of npc.tags) {
      const tag = rawTag.trim();
      if (!tag || npcSeenTags.has(tag)) continue;
      npcSeenTags.add(tag);
      const list = subscribersByTag.get(tag) ?? [];
      list.push(npc.entryId);
      subscribersByTag.set(tag, list);
      if (knownLoreTags.size > 0 && !knownLoreTags.has(tag)) {
        findings.push({
          severity: "warning",
          code: "DANGLING_LORE_TAG",
          targetKind: "npc",
          entryId: npc.entryId,
          message: `${npc.name} subscribes to unknown lore tag '#${tag}'.`,
        });
      }
    }

    // Crew & passenger contract guardrails
    if (npc.crewTerms) {
      if (npc.crewTerms.duties.length === 0 || npc.crewTerms.fee_minor < 0) {
        findings.push({
          severity: "error",
          code: "INVALID_CREW_TERMS",
          targetKind: "npc",
          entryId: npc.entryId,
          message: `${npc.name} has invalid crew duties or negative fee.`,
        });
      }
    }
    if (npc.passengerTerms) {
      if (
        npc.passengerTerms.origin === npc.passengerTerms.destination ||
        npc.passengerTerms.deadline_days <= 0
      ) {
        findings.push({
          severity: "error",
          code: "INVALID_PASSENGER_TERMS",
          targetKind: "npc",
          entryId: npc.entryId,
          message: `${npc.name} passenger route has identical origin/destination or non-positive deadline.`,
        });
      }
    }
  }

  const loreCoverage: LorePoolCoverageRow[] = lorePools.map((pool) => {
    const tag = pool.tag.trim();
    const subscribers = subscribersByTag.get(tag) ?? [];
    let publicCount = 0;
    let guardedCount = 0;
    let secretCount = 0;
    for (const item of pool.entries) {
      if (item.tier === "secret") secretCount += 1;
      else if (item.tier === "guarded") guardedCount += 1;
      else publicCount += 1;
    }
    const orphan = subscribers.length === 0;
    if (orphan) {
      findings.push({
        severity: "warning",
        code: "ORPHAN_LORE_POOL",
        targetKind: "lore",
        entryId: pool.entryId,
        message: `Lore pool '#${tag}' (${pool.entries.length} fact(s)) has zero subscribed cast members in this pack.`,
      });
    }
    return {
      entryId: pool.entryId,
      tag,
      factCount: pool.entries.length,
      publicCount,
      guardedCount,
      secretCount,
      subscribers,
      orphan,
    };
  });

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const packScore = Math.max(0, 100 - errorCount * 15 - warningCount * 5);

  return {
    npcCount: npcs.length,
    enabledCount,
    lorePoolCount: lorePools.length,
    tierCounts,
    roleCounts,
    totalDailyTokens,
    driftedCommandCount,
    loreCoverage,
    findings,
    errorCount,
    warningCount,
    packScore,
  };
}

/** Sync missing interface-recommended commands across every cast member in a pack in one click. */
export function syncAllPackCommands(
  doc: JsonValue,
  npcs: NpcEditorModel[],
): {
  updated: JsonValue;
  updatedNpcCount: number;
  addedCommandCount: number;
} {
  let current = doc;
  let updatedNpcCount = 0;
  let addedCommandCount = 0;

  for (const npc of npcs) {
    const missing = missingCommandsFor(npc);
    const availableSlots = Math.max(0, MAX_PROFILE_COMMAND_REFS - npc.commandRefs.length);
    const toAdd = missing.slice(0, availableSlots);
    if (toAdd.length === 0) continue;
    const merged: NpcEditorModel = {
      ...npc,
      commandRefs: [...npc.commandRefs, ...toAdd],
    };
    current = applyNpcModelToDoc(current, merged);
    updatedNpcCount += 1;
    addedCommandCount += toAdd.length;
  }

  return {
    updated: current,
    updatedNpcCount,
    addedCommandCount,
  };
}
