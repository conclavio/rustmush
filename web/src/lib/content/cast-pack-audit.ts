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

export const DEFAULT_CAST_DAILY_TOKEN_CAP = 12_000;

export type CastOpsReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface CastTokenConsumerRow {
  entryId: string;
  name: string;
  tier: "major" | "minor" | "extra";
  dailyTokens: number;
}

export interface CastTokenAndLoreBudgetReport {
  dailyTokenCap: number;
  majorTokens: number;
  minorTokens: number;
  extraTokens: number;
  totalDailyTokens: number;
  budgetUtilizationPct: number;
  overBudgetTokens: number;
  isOverBudget: boolean;
  missingFallbackNpcIds: string[];
  fallbackCoveragePct: number;
  orphanPoolTags: string[];
  danglingTagCount: number;
  loreCoveragePct: number;
  driftedCommandCount: number;
  overCapCommandNpcIds: string[];
  topConsumers: CastTokenConsumerRow[];
  opsReadinessScore: number;
  opsReadinessGrade: CastOpsReadinessGrade;
  needsHealing: boolean;
}

export interface CastPackHealResult {
  doc: JsonValue;
  healed: boolean;
  commandsFixed: number;
  fallbacksAdded: number;
  orphanPoolsBound: number;
  danglingTagsPruned: number;
  tokenBudgetsScaled: number;
  scoreBefore: number;
  scoreAfter: number;
}

function roundAwayFromZeroCast(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function round1Cast(val: number): number {
  return roundAwayFromZeroCast(val * 10) / 10;
}

function compareOrdinalCast(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function defaultTokensForTier(tier: "major" | "minor" | "extra"): number {
  return tier === "major" ? 1600 : tier === "extra" ? 400 : 800;
}

function floorTokensForTier(tier: "major" | "minor" | "extra"): number {
  return tier === "major" ? 800 : tier === "extra" ? 200 : 400;
}

function tierRankCast(tier: "major" | "minor" | "extra"): number {
  return tier === "major" ? 0 : tier === "minor" ? 1 : 2;
}

/**
 * Audit a cast pack's daily LLM token budget, offline fallback coverage,
 * lore-pool subscriber hygiene, and command-ref compliance.
 */
export function analyzeCastTokenAndLoreBudget(
  npcs: NpcEditorModel[],
  lorePools: LorePoolEditorModel[],
  catalog: CatalogData | null,
  dailyTokenCap = DEFAULT_CAST_DAILY_TOKEN_CAP,
): CastTokenAndLoreBudgetReport {
  const audit = auditCastPack(npcs, lorePools, catalog);
  const tokenCap = Math.max(
    1000,
    Number.isFinite(dailyTokenCap) ? roundAwayFromZeroCast(dailyTokenCap) : DEFAULT_CAST_DAILY_TOKEN_CAP,
  );

  const knownLoreTags = new Set<string>();
  for (const pool of lorePools) {
    const tag = pool.tag.trim();
    if (tag) knownLoreTags.add(tag);
  }
  if (catalog) {
    for (const pool of catalog.lore_pools) {
      const tag = pool.tag.trim();
      if (tag) knownLoreTags.add(tag);
    }
  }

  let majorTokens = 0;
  let minorTokens = 0;
  let extraTokens = 0;
  const missingFallbackNpcIds: string[] = [];
  const overCapCommandNpcIds: string[] = [];
  const consumers: CastTokenConsumerRow[] = [];
  let danglingTagCount = 0;

  for (const npc of npcs) {
    if (npc.enabled) {
      const tok = npc.dailyTokens ?? defaultTokensForTier(npc.tier);
      if (npc.tier === "major") majorTokens += tok;
      else if (npc.tier === "extra") extraTokens += tok;
      else minorTokens += tok;
      consumers.push({
        entryId: npc.entryId,
        name: npc.name,
        tier: npc.tier,
        dailyTokens: tok,
      });
    }
    if (npc.fallback.length === 0) missingFallbackNpcIds.push(npc.entryId);
    if (npc.commandRefs.length > MAX_PROFILE_COMMAND_REFS) {
      overCapCommandNpcIds.push(npc.entryId);
    }
    if (knownLoreTags.size > 0) {
      const seen = new Set<string>();
      for (const raw of npc.tags) {
        const tag = raw.trim();
        if (!tag || seen.has(tag)) continue;
        seen.add(tag);
        if (!knownLoreTags.has(tag)) danglingTagCount += 1;
      }
    }
  }

  missingFallbackNpcIds.sort(compareOrdinalCast);
  overCapCommandNpcIds.sort(compareOrdinalCast);
  consumers.sort(
    (a, b) => b.dailyTokens - a.dailyTokens || compareOrdinalCast(a.entryId, b.entryId),
  );

  const orphanPoolTags = [
    ...new Set(
      audit.loreCoverage
        .filter((r) => r.orphan && r.tag.trim().length > 0)
        .map((r) => r.tag.trim()),
    ),
  ].sort(compareOrdinalCast);

  const totalDailyTokens = majorTokens + minorTokens + extraTokens;
  const budgetUtilizationPct = round1Cast((totalDailyTokens / tokenCap) * 100);
  const overBudgetTokens = Math.max(0, totalDailyTokens - tokenCap);
  const isOverBudget = overBudgetTokens > 0;
  const fallbackCoveragePct =
    npcs.length > 0 ? round1Cast(((npcs.length - missingFallbackNpcIds.length) / npcs.length) * 100) : 100;
  const loreCoveragePct =
    audit.loreCoverage.length > 0
      ? round1Cast(((audit.loreCoverage.length - orphanPoolTags.length) / audit.loreCoverage.length) * 100)
      : 100;

  let penalty = 0;
  if (isOverBudget) {
    penalty += Math.min(30, Math.max(10, roundAwayFromZeroCast((overBudgetTokens / tokenCap) * 40)));
  }
  penalty += Math.min(20, missingFallbackNpcIds.length * 6);
  penalty += Math.min(20, orphanPoolTags.length * 8);
  penalty += Math.min(15, danglingTagCount * 5);
  penalty += Math.min(15, audit.driftedCommandCount * 5 + overCapCommandNpcIds.length * 10);

  const opsReadinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const opsReadinessGrade: CastOpsReadinessGrade =
    opsReadinessScore >= 90
      ? "A"
      : opsReadinessScore >= 75
        ? "B"
        : opsReadinessScore >= 60
          ? "C"
          : opsReadinessScore >= 40
            ? "D"
            : "F";

  const needsHealing =
    isOverBudget ||
    missingFallbackNpcIds.length > 0 ||
    (orphanPoolTags.length > 0 && npcs.length > 0) ||
    danglingTagCount > 0 ||
    audit.driftedCommandCount > 0 ||
    overCapCommandNpcIds.length > 0;

  return {
    dailyTokenCap: tokenCap,
    majorTokens,
    minorTokens,
    extraTokens,
    totalDailyTokens,
    budgetUtilizationPct,
    overBudgetTokens,
    isOverBudget,
    missingFallbackNpcIds,
    fallbackCoveragePct,
    orphanPoolTags,
    danglingTagCount,
    loreCoveragePct,
    driftedCommandCount: audit.driftedCommandCount,
    overCapCommandNpcIds,
    topConsumers: consumers.slice(0, 3),
    opsReadinessScore,
    opsReadinessGrade,
    needsHealing,
  };
}

/**
 * 1-click Cast Pack Hygiene & Token Budget Auto-Healer: enforces command_refs parity and cap,
 * synthesizes missing offline fallbacks, prunes dangling lore tags, subscribes enabled cast
 * members to orphan lore pools, and scales over-budget daily token ceilings to fit the cap.
 */
export function healCastPackHygieneAndBudget(
  doc: JsonValue,
  npcs: NpcEditorModel[],
  lorePools: LorePoolEditorModel[],
  catalog: CatalogData | null,
  dailyTokenCap = DEFAULT_CAST_DAILY_TOKEN_CAP,
): CastPackHealResult {
  const before = analyzeCastTokenAndLoreBudget(npcs, lorePools, catalog, dailyTokenCap);
  if (!before.needsHealing) {
    return {
      doc,
      healed: false,
      commandsFixed: 0,
      fallbacksAdded: 0,
      orphanPoolsBound: 0,
      danglingTagsPruned: 0,
      tokenBudgetsScaled: 0,
      scoreBefore: before.opsReadinessScore,
      scoreAfter: before.opsReadinessScore,
    };
  }

  const knownLoreTags = new Set<string>();
  for (const pool of lorePools) {
    const tag = pool.tag.trim();
    if (tag) knownLoreTags.add(tag);
  }
  if (catalog) {
    for (const pool of catalog.lore_pools) {
      const tag = pool.tag.trim();
      if (tag) knownLoreTags.add(tag);
    }
  }

  const working: NpcEditorModel[] = npcs
    .map((n) => ({
      ...n,
      tags: [...n.tags],
      fallback: [...n.fallback],
      commandRefs: [...n.commandRefs],
      interfaces: [...n.interfaces],
    }))
    .sort((a, b) => compareOrdinalCast(a.entryId, b.entryId));
  const dirtyIds = new Set<string>();

  let commandsFixed = 0;
  let fallbacksAdded = 0;
  let danglingTagsPruned = 0;
  let orphanPoolsBound = 0;
  let tokenBudgetsScaled = 0;

  for (const npc of working) {
    // 1. Command cap & interface command parity
    if (npc.commandRefs.length > MAX_PROFILE_COMMAND_REFS) {
      npc.commandRefs = npc.commandRefs.slice(0, MAX_PROFILE_COMMAND_REFS);
      commandsFixed += 1;
      dirtyIds.add(npc.entryId);
    }
    const missingCmds = missingCommandsFor(npc);
    const slots = Math.max(0, MAX_PROFILE_COMMAND_REFS - npc.commandRefs.length);
    if (missingCmds.length > 0 && slots > 0) {
      const toAdd = missingCmds.slice(0, slots);
      npc.commandRefs = [...npc.commandRefs, ...toAdd];
      commandsFixed += toAdd.length;
      dirtyIds.add(npc.entryId);
    }

    // 2. Offline fallback synthesis
    if (npc.fallback.length === 0) {
      const label = npc.name.trim() || npc.entryId;
      npc.fallback = [`${label} checks the manifest and gives a measured nod.`];
      fallbacksAdded += 1;
      dirtyIds.add(npc.entryId);
    }

    // 3a. Prune dangling lore tags
    if (knownLoreTags.size > 0 && npc.tags.length > 0) {
      const nextTags: string[] = [];
      const seenPruned = new Set<string>();
      let changedTags = false;
      for (const raw of npc.tags) {
        const tag = raw.trim();
        if (!tag) continue;
        if (!knownLoreTags.has(tag)) {
          changedTags = true;
          if (!seenPruned.has(tag)) {
            seenPruned.add(tag);
            danglingTagsPruned += 1;
          }
        } else if (!nextTags.includes(tag)) {
          nextTags.push(tag);
        }
      }
      if (changedTags) {
        npc.tags = nextTags;
        dirtyIds.add(npc.entryId);
      }
    }
  }

  // 3b. Subscribe best cast host to each orphan lore pool
  if (before.orphanPoolTags.length > 0 && working.length > 0) {
    const enabledCandidates = working.filter((n) => n.enabled);
    const hostPool = enabledCandidates.length > 0 ? enabledCandidates : working;
    const sortedHosts = [...hostPool].sort(
      (a, b) => tierRankCast(a.tier) - tierRankCast(b.tier) || compareOrdinalCast(a.entryId, b.entryId),
    );
    const primaryHost = sortedHosts[0]!;
    for (const orphanTag of before.orphanPoolTags) {
      if (!primaryHost.tags.includes(orphanTag)) {
        primaryHost.tags = [...primaryHost.tags, orphanTag];
        orphanPoolsBound += 1;
        dirtyIds.add(primaryHost.entryId);
      }
    }
  }

  // 4. Proportionally scale daily_tokens on enabled NPCs when over cap
  const enabledNpcs = working.filter((n) => n.enabled);
  const curTotalTokens = enabledNpcs.reduce(
    (sum, n) => sum + (n.dailyTokens ?? defaultTokensForTier(n.tier)),
    0,
  );
  if (curTotalTokens > before.dailyTokenCap) {
    const reducibleTotal = enabledNpcs.reduce((sum, n) => {
      const cur = n.dailyTokens ?? defaultTokensForTier(n.tier);
      return sum + Math.max(0, cur - floorTokensForTier(n.tier));
    }, 0);
    if (reducibleTotal > 0) {
      const excess = curTotalTokens - before.dailyTokenCap;
      const cutRatio = Math.min(1.0, excess / reducibleTotal);
      for (const npc of enabledNpcs) {
        const cur = npc.dailyTokens ?? defaultTokensForTier(npc.tier);
        const floor = floorTokensForTier(npc.tier);
        if (cur <= floor) continue;
        const rawTarget = cur - (cur - floor) * cutRatio;
        const nextTok = Math.max(floor, Math.floor((rawTarget + 1e-9) / 50) * 50);
        if (nextTok !== cur) {
          npc.dailyTokens = nextTok;
          tokenBudgetsScaled += 1;
          dirtyIds.add(npc.entryId);
        }
      }
    }
  }

  let nextDoc = doc;
  for (const npc of working) {
    if (dirtyIds.has(npc.entryId)) {
      nextDoc = applyNpcModelToDoc(nextDoc, npc);
    }
  }

  const after = analyzeCastTokenAndLoreBudget(working, lorePools, catalog, before.dailyTokenCap);
  const healed =
    commandsFixed > 0 ||
    fallbacksAdded > 0 ||
    orphanPoolsBound > 0 ||
    danglingTagsPruned > 0 ||
    tokenBudgetsScaled > 0;

  return {
    doc: healed ? nextDoc : doc,
    healed,
    commandsFixed,
    fallbacksAdded,
    orphanPoolsBound,
    danglingTagsPruned,
    tokenBudgetsScaled,
    scoreBefore: before.opsReadinessScore,
    scoreAfter: after.opsReadinessScore,
  };
}
