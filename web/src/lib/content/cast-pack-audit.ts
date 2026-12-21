// Cast Pack Health Auditor, Lore-Pool Coverage Matrix, and Pack-Wide Interface
// Command Synchronizer (Content Studio PR 39).
import type { JsonValue } from "../proto";
import {
  applyNpcModelToDoc,
  extractLorePools,
  extractNpcModels,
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

// ---------------------------------------------------------------------------
// Unified Cast & NPC Pack Release Gate Scorecard & 1-Click 5-Stage Full Healer
// (Content Studio PR 221 — Engine #103)
// ---------------------------------------------------------------------------

export type CastReleaseGatePillarId =
  | "placement_schema"
  | "profile_dialogue"
  | "lore_interfaces"
  | "token_ops";

export interface CastReleaseGatePillar {
  id: CastReleaseGatePillarId;
  label: string;
  weight: number;
  score: number;
  errorCount: number;
  warningCount: number;
  summary: string;
}

export interface CastReleaseGateFinding {
  severity: "error" | "warning";
  code: string;
  pillar: CastReleaseGatePillarId;
  entryId: string;
  autoFixable: boolean;
  message: string;
}

export interface CastReleaseGateReport {
  npcCount: number;
  enabledCount: number;
  lorePoolCount: number;
  readinessScore: number;
  grade: CastOpsReadinessGrade;
  readyForRelease: boolean;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
  audit: CastPackAuditReport;
  budget: CastTokenAndLoreBudgetReport;
  pillars: CastReleaseGatePillar[];
  findings: CastReleaseGateFinding[];
  nextPriorityAction: string;
}

export interface CastPackFullHealResult {
  doc: JsonValue;
  changed: boolean;
  placementRepaired: number;
  profilesEnriched: number;
  lorePoolsSeeded: number;
  hygieneActions: number;
  totalActions: number;
  beforeReadiness: CastReleaseGateReport;
  afterReadiness: CastReleaseGateReport;
  summary: string;
}

const CAST_ANCHOR_ROOM_HINTS = [
  "concourse",
  "slack",
  "bar",
  "gallery",
  "arrivals",
  "exchange",
  "plaza",
  "commons",
] as const;

function pillarRankCast(id: CastReleaseGatePillarId): number {
  switch (id) {
    case "placement_schema":
      return 0;
    case "profile_dialogue":
      return 1;
    case "lore_interfaces":
      return 2;
    case "token_ops":
      return 3;
  }
}

function gradeForCastScore(score: number): CastOpsReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function humanizeCastSlug(rawId: string): string {
  const stripped = rawId.startsWith("npc.") ? rawId.slice(4) : rawId;
  const parts = stripped
    .split(/[_\-.]+/)
    .map((p) => p.trim())
    .filter((p) => p.length > 0);
  if (parts.length === 0) return "Station Resident";
  return parts.map((p) => p[0]!.toUpperCase() + p.slice(1)).join(" ");
}

function pickBestCastAnchorRoom(rooms: readonly string[]): string {
  for (const hint of CAST_ANCHOR_ROOM_HINTS) {
    const match = rooms.find((r) => r.toLowerCase().includes(hint));
    if (match) return match;
  }
  return rooms[0] ?? "room.c04_concourse";
}

function buildSortedCastModels(doc: JsonValue | null): {
  npcs: NpcEditorModel[];
  lorePools: LorePoolEditorModel[];
} {
  const npcs = extractNpcModels(doc).sort((a, b) => compareOrdinalCast(a.entryId, b.entryId));
  const lorePools = extractLorePools(doc).sort((a, b) => compareOrdinalCast(a.entryId, b.entryId));
  return { npcs, lorePools };
}

/**
 * Evaluate a Cast & NPC pack against all 4 unified release-gate pillars:
 * Placement & Schema (30%), Profile & Dialogue (25%), Lore & Interfaces (25%),
 * and LLM Token Budget Ops (20%).
 */
export function analyzeCastPackReleaseGate(
  doc: JsonValue | null,
  catalog: CatalogData | null = null,
  dailyTokenCap = DEFAULT_CAST_DAILY_TOKEN_CAP,
): CastReleaseGateReport {
  const { npcs, lorePools } = buildSortedCastModels(doc);
  const audit = auditCastPack(npcs, lorePools, catalog);
  const budget = analyzeCastTokenAndLoreBudget(npcs, lorePools, catalog, dailyTokenCap);

  const hasAnyCatalogRoom =
    catalog !== null && catalog.stations.some((st) => st.rooms.length > 0);

  const findings: CastReleaseGateFinding[] = [];

  // Pillar 1: Placement & Schema Integrity
  if (npcs.length === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_CAST_PACK",
      pillar: "placement_schema",
      entryId: "pack",
      autoFixable: false,
      message: "Cast pack contains no NPC entries.",
    });
  }
  for (const npc of npcs) {
    if (!npc.name.trim()) {
      findings.push({
        severity: "error",
        code: "BLANK_NPC_NAME",
        pillar: "placement_schema",
        entryId: npc.entryId,
        autoFixable: true,
        message: `Cast entry '${npc.entryId}' has a blank display name.`,
      });
    }
  }
  for (const pool of lorePools) {
    if (!pool.tag.trim()) {
      findings.push({
        severity: "error",
        code: "BLANK_LORE_TAG",
        pillar: "placement_schema",
        entryId: pool.entryId,
        autoFixable: true,
        message: `Lore pool '${pool.entryId}' has a blank tag.`,
      });
    }
    if (pool.entries.length === 0) {
      findings.push({
        severity: "warning",
        code: "EMPTY_LORE_POOL",
        pillar: "lore_interfaces",
        entryId: pool.entryId,
        autoFixable: true,
        message: `Lore pool '#${pool.tag.trim() || pool.entryId}' has zero authored facts.`,
      });
    }
  }

  // Pillar 2: Profile & Dialogue Readiness (supplemental checks)
  for (const npc of npcs) {
    const label = npc.name.trim() || npc.entryId;
    if (npc.persona.trim().length < 12) {
      findings.push({
        severity: "warning",
        code: "THIN_NPC_PERSONA",
        pillar: "profile_dialogue",
        entryId: npc.entryId,
        autoFixable: true,
        message: `${label} has a missing or overly brief persona (< 12 chars).`,
      });
    }
    if (!npc.speechStyle.trim()) {
      findings.push({
        severity: "warning",
        code: "MISSING_SPEECH_STYLE",
        pillar: "profile_dialogue",
        entryId: npc.entryId,
        autoFixable: true,
        message: `${label} has no speech_style guidance.`,
      });
    }
  }

  const npcById = new Map<string, NpcEditorModel>(npcs.map((n) => [n.entryId, n]));
  const poolById = new Map<string, LorePoolEditorModel>(lorePools.map((p) => [p.entryId, p]));

  // Map core audit findings into release-gate pillars with canonical parity wording
  for (const f of audit.findings) {
    const npc = npcById.get(f.entryId);
    const npcLabel = npc ? npc.name : f.entryId;
    switch (f.code) {
      case "BROKEN_CAST_STATION":
        findings.push({
          severity: f.severity,
          code: f.code,
          pillar: "placement_schema",
          entryId: f.entryId,
          autoFixable: hasAnyCatalogRoom,
          message: npc
            ? `${npcLabel} references unknown station '${npc.roomPack}'.`
            : f.message,
        });
        break;
      case "BROKEN_CAST_ROOM":
        findings.push({
          severity: f.severity,
          code: f.code,
          pillar: "placement_schema",
          entryId: f.entryId,
          autoFixable: hasAnyCatalogRoom,
          message: npc
            ? `${npcLabel} references missing room '${npc.room}' on ${npc.roomPack}.`
            : f.message,
        });
        break;
      case "INVALID_CREW_TERMS":
      case "INVALID_PASSENGER_TERMS":
        findings.push({
          severity: f.severity,
          code: f.code,
          pillar: "placement_schema",
          entryId: f.entryId,
          autoFixable: false,
          message: f.message,
        });
        break;
      case "MISSING_FALLBACK":
        findings.push({
          severity: f.severity,
          code: f.code,
          pillar: "profile_dialogue",
          entryId: f.entryId,
          autoFixable: true,
          message: `${npcLabel} has no offline fallback lines.`,
        });
        break;
      case "DUPLICATE_PERSONA":
        findings.push({
          severity: f.severity,
          code: f.code,
          pillar: "profile_dialogue",
          entryId: f.entryId,
          autoFixable: true,
          message: f.message,
        });
        break;
      case "TOO_MANY_COMMAND_REFS":
      case "DANGLING_LORE_TAG":
        findings.push({
          severity: f.severity,
          code: f.code,
          pillar: "lore_interfaces",
          entryId: f.entryId,
          autoFixable: true,
          message: f.message,
        });
        break;
      case "MISSING_COMMAND_REF": {
        const missingCmds = npc ? missingCommandsFor(npc) : [];
        findings.push({
          severity: f.severity,
          code: f.code,
          pillar: "lore_interfaces",
          entryId: f.entryId,
          autoFixable: npc ? npc.commandRefs.length < MAX_PROFILE_COMMAND_REFS : false,
          message:
            missingCmds.length > 0
              ? `${npcLabel} missing command ref(s): ${missingCmds.join(", ")}.`
              : f.message,
        });
        break;
      }
      case "ORPHAN_LORE_POOL": {
        const pool = poolById.get(f.entryId);
        const tag = pool ? pool.tag.trim() : f.entryId;
        findings.push({
          severity: f.severity,
          code: f.code,
          pillar: "lore_interfaces",
          entryId: f.entryId,
          autoFixable: npcs.length > 0,
          message: `Lore pool '#${tag}' has zero subscribed cast members.`,
        });
        break;
      }
      default:
        break;
    }
  }

  // Pillar 4: LLM Token Budget Ops
  let reducibleTotal = 0;
  for (const npc of npcs) {
    if (!npc.enabled) continue;
    const cur = npc.dailyTokens ?? defaultTokensForTier(npc.tier);
    reducibleTotal += Math.max(0, cur - floorTokensForTier(npc.tier));
  }
  if (budget.isOverBudget) {
    findings.push({
      severity: "warning",
      code: "OVER_DAILY_TOKEN_BUDGET",
      pillar: "token_ops",
      entryId: "pack",
      autoFixable: reducibleTotal > 0,
      message: `Daily token budget (${budget.totalDailyTokens}/${budget.dailyTokenCap}) exceeds cap by ${budget.overBudgetTokens} tokens.`,
    });
  }

  findings.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      pillarRankCast(a.pillar) - pillarRankCast(b.pillar) ||
      compareOrdinalCast(a.code, b.code) ||
      compareOrdinalCast(a.entryId, b.entryId) ||
      compareOrdinalCast(a.message, b.message),
  );

  const countFor = (pillar: CastReleaseGatePillarId) => {
    let e = 0;
    let w = 0;
    for (const f of findings) {
      if (f.pillar !== pillar) continue;
      if (f.severity === "error") e += 1;
      else w += 1;
    }
    return { e, w };
  };

  const c1 = countFor("placement_schema");
  const c2 = countFor("profile_dialogue");
  const c3 = countFor("lore_interfaces");
  const c4 = countFor("token_ops");

  const p1Score = Math.max(0, 100 - c1.e * 25 - c1.w * 10);
  const p2Score = Math.max(0, 100 - c2.e * 20 - c2.w * 8);
  const p3Score = Math.max(0, 100 - c3.e * 25 - c3.w * 7);
  const p4Score = budget.isOverBudget
    ? Math.max(
        0,
        100 -
          Math.min(
            60,
            Math.max(15, roundAwayFromZeroCast((budget.overBudgetTokens / budget.dailyTokenCap) * 80)),
          ),
      )
    : 100;

  const pillars: CastReleaseGatePillar[] = [
    {
      id: "placement_schema",
      label: "Placement & Schema",
      weight: 30,
      score: p1Score,
      errorCount: c1.e,
      warningCount: c1.w,
      summary:
        c1.e === 0 && c1.w === 0
          ? `${npcs.length} cast member(s) cleanly placed`
          : `${c1.e} placement/schema error(s)`,
    },
    {
      id: "profile_dialogue",
      label: "Profile & Voice",
      weight: 25,
      score: p2Score,
      errorCount: c2.e,
      warningCount: c2.w,
      summary:
        c2.w === 0
          ? `Fallbacks ${budget.fallbackCoveragePct}% · distinct personas`
          : `${c2.w} profile/fallback warning(s)`,
    },
    {
      id: "lore_interfaces",
      label: "Lore & Interfaces",
      weight: 25,
      score: p3Score,
      errorCount: c3.e,
      warningCount: c3.w,
      summary:
        c3.e === 0 && c3.w === 0
          ? `Lore ${budget.loreCoveragePct}% · commands synced`
          : `${c3.e} command err · ${c3.w} lore/cmd warn`,
    },
    {
      id: "token_ops",
      label: "LLM Token Ops",
      weight: 20,
      score: p4Score,
      errorCount: c4.e,
      warningCount: c4.w,
      summary: `${budget.totalDailyTokens}/${budget.dailyTokenCap} tok/day (${budget.budgetUtilizationPct}%)`,
    },
  ];

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;

  const rawWeighted = roundAwayFromZeroCast(
    (p1Score * 30 + p2Score * 25 + p3Score * 25 + p4Score * 20) / 100,
  );
  const readinessScore = errorCount > 0 ? Math.min(rawWeighted, 74) : rawWeighted;
  const grade = gradeForCastScore(readinessScore);
  const readyForRelease = errorCount === 0 && readinessScore >= 80;
  const nextPriorityAction =
    findings.length > 0
      ? findings[0]!.message
      : "Cast pack meets all placement, profile, lore, and token-budget release gates.";

  return {
    npcCount: npcs.length,
    enabledCount: audit.enabledCount,
    lorePoolCount: lorePools.length,
    readinessScore,
    grade,
    readyForRelease,
    errorCount,
    warningCount,
    autoFixableCount,
    audit,
    budget,
    pillars,
    findings,
    nextPriorityAction,
  };
}

/**
 * 1-Click 5-Stage Full Cast & NPC Pack Healer:
 * 1) Repairs blank NPC names, blank lore tags, and broken station/room placements
 * 2) Enriches thin/missing personas, missing speech styles, and disambiguates duplicate personas
 * 3) Seeds empty lore pools with a starter public briefing
 * 4) Runs command parity/cap, fallback synthesis, lore tag hygiene, orphan binding, and token budget scaling
 * 5) Re-verifies all 4 release-gate pillars (strictly idempotent on pass 2)
 */
export function healCastPackFull(
  doc: JsonValue,
  catalog: CatalogData | null = null,
  dailyTokenCap = DEFAULT_CAST_DAILY_TOKEN_CAP,
): CastPackFullHealResult {
  const beforeReadiness = analyzeCastPackReleaseGate(doc, catalog, dailyTokenCap);
  const cloned = JSON.parse(JSON.stringify(doc)) as JsonValue;
  if (
    beforeReadiness.autoFixableCount === 0 ||
    !cloned ||
    typeof cloned !== "object" ||
    Array.isArray(cloned)
  ) {
    return {
      doc: cloned,
      changed: false,
      placementRepaired: 0,
      profilesEnriched: 0,
      lorePoolsSeeded: 0,
      hygieneActions: 0,
      totalActions: 0,
      beforeReadiness,
      afterReadiness: beforeReadiness,
      summary: "Cast pack already satisfies all auto-fixable release gates.",
    };
  }

  let workingDoc: JsonValue = cloned;
  const { npcs, lorePools } = buildSortedCastModels(workingDoc);

  const stationRoomsByPack = new Map<string, string[]>();
  const stationPackIds: string[] = [];
  if (catalog) {
    for (const st of catalog.stations) {
      if (!st.pack_id || st.rooms.length === 0) continue;
      stationRoomsByPack.set(
        st.pack_id,
        st.rooms.map((r) => r.id),
      );
      stationPackIds.push(st.pack_id);
    }
  }
  stationPackIds.sort(compareOrdinalCast);
  const fallbackStationPackId = stationPackIds[0] ?? "";

  let placementRepaired = 0;
  let profilesEnriched = 0;
  let lorePoolsSeeded = 0;
  const dirtyNpcIds = new Set<string>();

  // Stage 1a & Stage 3: Repair blank lore tags and seed empty lore pools
  const entriesObj =
    workingDoc &&
    typeof workingDoc === "object" &&
    !Array.isArray(workingDoc) &&
    workingDoc.entries &&
    typeof workingDoc.entries === "object" &&
    !Array.isArray(workingDoc.entries)
      ? (workingDoc.entries as Record<string, Record<string, unknown>>)
      : null;

  if (entriesObj) {
    for (const pool of lorePools) {
      const entryObj = entriesObj[pool.entryId];
      const defObj =
        entryObj && typeof entryObj.def === "object" && entryObj.def && !Array.isArray(entryObj.def)
          ? (entryObj.def as Record<string, unknown>)
          : null;
      if (!defObj) continue;

      if (!pool.tag.trim()) {
        const derived =
          (pool.entryId.startsWith("lore.") ? pool.entryId.slice(5) : pool.entryId).trim() ||
          "station_lore";
        defObj.tag = derived;
        pool.tag = derived;
        placementRepaired += 1;
      }

      if (pool.entries.length === 0) {
        const tagLabel = humanizeCastSlug(pool.tag);
        const seededFact = {
          tier: "public",
          subject: `${tagLabel} overview`,
          fact: `Publicly posted corridor briefing covering ${pool.tag} operations and standing notices.`,
        };
        defObj.entries = [seededFact];
        pool.entries = [{ tier: "public", subject: seededFact.subject, fact: seededFact.fact, source: "" }];
        lorePoolsSeeded += 1;
      }
    }
  }

  // Stage 1b & Stage 2: Repair NPC names, broken room/station placements, thin/duplicate personas & speech_style
  const seenPersonas = new Set<string>();
  for (const npc of npcs) {
    if (!npc.name.trim()) {
      npc.name = humanizeCastSlug(npc.entryId);
      dirtyNpcIds.add(npc.entryId);
      placementRepaired += 1;
    }

    if (fallbackStationPackId) {
      const rooms = stationRoomsByPack.get(npc.roomPack);
      const roomNorm =
        npc.roomPack && npc.room.startsWith(`${npc.roomPack}.`)
          ? npc.room.slice(npc.roomPack.length + 1)
          : npc.room;
      if (!rooms) {
        npc.roomPack = fallbackStationPackId;
        npc.room = pickBestCastAnchorRoom(stationRoomsByPack.get(fallbackStationPackId)!);
        dirtyNpcIds.add(npc.entryId);
        placementRepaired += 1;
      } else if (!rooms.includes(npc.room) && !rooms.includes(roomNorm)) {
        npc.room = pickBestCastAnchorRoom(rooms);
        dirtyNpcIds.add(npc.entryId);
        placementRepaired += 1;
      }
    }

    if (npc.persona.trim().length < 12) {
      const label = npc.name.trim() || npc.entryId;
      const roleDesc =
        npc.role === "crew"
          ? "belt-rated working hand"
          : npc.role === "passenger"
            ? "corridor traveler waiting on transit"
            : "station regular keeping the watch";
      npc.persona = `${label} is a practical ${roleDesc} stationed around ${npc.room || "the concourse"}.`;
      dirtyNpcIds.add(npc.entryId);
      profilesEnriched += 1;
    }

    const normPersona = npc.persona.trim().toLowerCase();
    if (normPersona.length >= 20 && seenPersonas.has(normPersona)) {
      const label = npc.name.trim() || npc.entryId;
      const roomLabel = npc.room || npc.entryId;
      let candidate = `${npc.persona.trim()} Keeps shift watch near ${roomLabel} (${label}).`;
      while (seenPersonas.has(candidate.trim().toLowerCase())) {
        candidate = `${candidate} (${npc.entryId})`;
      }
      npc.persona = candidate;
      dirtyNpcIds.add(npc.entryId);
      profilesEnriched += 1;
    }
    const finalNorm = npc.persona.trim().toLowerCase();
    if (finalNorm.length >= 20) seenPersonas.add(finalNorm);

    if (!npc.speechStyle.trim()) {
      npc.speechStyle = "Plain, direct, and grounded in working 2350 corridor trade.";
      dirtyNpcIds.add(npc.entryId);
      profilesEnriched += 1;
    }
  }

  for (const npc of npcs) {
    if (dirtyNpcIds.has(npc.entryId)) {
      workingDoc = applyNpcModelToDoc(workingDoc, npc);
    }
  }

  // Stage 4: Run hygiene & daily token budget healer
  const afterStages = buildSortedCastModels(workingDoc);
  const hygieneRes = healCastPackHygieneAndBudget(
    workingDoc,
    afterStages.npcs,
    afterStages.lorePools,
    catalog,
    dailyTokenCap,
  );
  if (hygieneRes.healed) {
    workingDoc = hygieneRes.doc;
  }
  const hygieneActions =
    hygieneRes.commandsFixed +
    hygieneRes.fallbacksAdded +
    hygieneRes.orphanPoolsBound +
    hygieneRes.danglingTagsPruned +
    hygieneRes.tokenBudgetsScaled;

  // Stage 5: Re-score release gate
  const totalActions = placementRepaired + profilesEnriched + lorePoolsSeeded + hygieneActions;
  const changed = totalActions > 0;
  const afterReadiness = changed
    ? analyzeCastPackReleaseGate(workingDoc, catalog, dailyTokenCap)
    : beforeReadiness;

  const summary = changed
    ? `Healed cast pack (${totalActions} action(s): Grade ${beforeReadiness.grade} ${beforeReadiness.readinessScore}% -> Grade ${afterReadiness.grade} ${afterReadiness.readinessScore}%).`
    : "Cast pack already satisfies all auto-fixable release gates.";

  return {
    doc: workingDoc,
    changed,
    placementRepaired,
    profilesEnriched,
    lorePoolsSeeded,
    hygieneActions,
    totalActions,
    beforeReadiness,
    afterReadiness,
    summary,
  };
}

export type CatalogHubStaffingStatus = "unstaffed" | "understaffed" | "staffed";

export interface CatalogHubStaffingRow {
  packId: string;
  stationName: string;
  hasPort: boolean;
  roomCount: number;
  storefrontCount: number;
  npcCount: number;
  stationRoleCount: number;
  crewCount: number;
  passengerCount: number;
  questGiverCount: number;
  codeBoundCount: number;
  staffingRatio: number;
  status: CatalogHubStaffingStatus;
  recommendedAction: string;
}

export interface CatalogCastCoverageFinding {
  severity: "error" | "warning";
  code:
    | "UNSTAFFED_PORT_HUB"
    | "UNSTAFFED_STATION"
    | "UNDERSTAFFED_PORT_HUB"
    | "ORPHAN_NPC_STATION"
    | "ORPHAN_NPC_ROOM"
    | "DUPLICATE_NPC_NAME"
    | "MISSING_CREW_POOL"
    | "MISSING_PASSENGER_POOL";
  targetId: string;
  message: string;
}

export interface CatalogCastCoverageReport {
  totalStations: number;
  staffedStationCount: number;
  unstaffedStationCount: number;
  understaffedStationCount: number;
  unstaffedPortHubCount: number;
  stationCoveragePct: number;
  totalNpcs: number;
  stationRoleNpcs: number;
  crewNpcs: number;
  passengerNpcs: number;
  questGiverNpcs: number;
  codeBoundNpcs: number;
  errorCount: number;
  warningCount: number;
  coverageScore: number;
  grade: CastOpsReadinessGrade;
  readyForRelease: boolean;
  hubs: CatalogHubStaffingRow[];
  findings: CatalogCastCoverageFinding[];
  summary: string;
  markdown: string;
}

function hubStatusRank(status: CatalogHubStaffingStatus): number {
  if (status === "unstaffed") return 0;
  if (status === "understaffed") return 1;
  return 2;
}

function round2Cast(val: number): number {
  return roundAwayFromZeroCast(val * 100) / 100;
}

/**
 * Audit NPC & Hub staffing coverage across the entire Content Studio catalog:
 * detects unstaffed trade ports, understaffed hubs, orphan station/room placements,
 * duplicate display names, and missing hireable crew or charter passenger pools.
 */
export function auditCatalogCastCoverage(
  catalog: CatalogData | null | undefined,
): CatalogCastCoverageReport {
  const stations = catalog?.stations ?? [];
  const ports = catalog?.ports ?? [];
  const npcs = catalog?.npcs ?? [];

  const portStationIds = new Set<string>();
  for (const p of ports) {
    const area = (p.area ?? "").trim();
    const venue = (p.venue ?? "").trim();
    if (area) portStationIds.add(area);
    if (venue) portStationIds.add(venue);
  }

  const stationRoomsByPack = new Map<string, Set<string>>();
  for (const st of stations) {
    const pk = (st.pack_id ?? "").trim();
    if (!pk) continue;
    const set = new Set<string>();
    for (const rm of st.rooms ?? []) {
      const rid = (rm.id ?? "").trim();
      if (rid) set.add(rid);
    }
    stationRoomsByPack.set(pk, set);
  }

  const findings: CatalogCastCoverageFinding[] = [];
  const npcsByStation = new Map<string, typeof npcs>();
  const entryIdsByNormName = new Map<string, string[]>();

  let stationRoleNpcs = 0;
  let crewNpcs = 0;
  let passengerNpcs = 0;
  let questGiverNpcs = 0;
  let codeBoundNpcs = 0;

  for (const npc of npcs) {
    const role = (npc.role ?? "station").trim();
    if (role === "crew") crewNpcs++;
    else if (role === "passenger") passengerNpcs++;
    else stationRoleNpcs++;

    const isQuestGiver =
      (npc.quest_count ?? 0) > 0 || (npc.interfaces ?? []).includes("quest");
    if (isQuestGiver) questGiverNpcs++;
    if (npc.code_bound) codeBoundNpcs++;

    const rp = (npc.room_pack ?? "").trim();
    const rm = (npc.room ?? "").trim();
    const entryId = (npc.entry_id ?? "").trim() || "npc.unknown";

    if (rp) {
      const bucket = npcsByStation.get(rp) ?? [];
      bucket.push(npc);
      npcsByStation.set(rp, bucket);
    }

    if (stations.length > 0 && rp) {
      const roomSet = stationRoomsByPack.get(rp);
      if (!roomSet) {
        findings.push({
          severity: "error",
          code: "ORPHAN_NPC_STATION",
          targetId: entryId,
          message: `Cast member '${entryId}' references unknown station pack '${rp}'.`,
        });
      } else if (roomSet.size > 0 && rm) {
        const stripped = rm.startsWith(`${rp}.`) ? rm.slice(rp.length + 1) : rm;
        if (!roomSet.has(rm) && !roomSet.has(stripped)) {
          findings.push({
            severity: "error",
            code: "ORPHAN_NPC_ROOM",
            targetId: entryId,
            message: `Cast member '${entryId}' references missing room '${rm}' on '${rp}'.`,
          });
        }
      }
    }

    const normName = (npc.name ?? "").trim().toLowerCase();
    if (normName) {
      const ids = entryIdsByNormName.get(normName) ?? [];
      ids.push(entryId);
      entryIdsByNormName.set(normName, ids);
    }
  }

  for (const [normName, ids] of entryIdsByNormName.entries()) {
    if (ids.length >= 2) {
      const sortedIds = [...ids].sort(compareOrdinalCast);
      findings.push({
        severity: "warning",
        code: "DUPLICATE_NPC_NAME",
        targetId: normName,
        message: `Duplicate NPC display name '${normName}' shared by ${sortedIds.join(", ")}.`,
      });
    }
  }

  const hubs: CatalogHubStaffingRow[] = [];
  let staffedStationCount = 0;
  let unstaffedStationCount = 0;
  let understaffedStationCount = 0;
  let unstaffedPortHubCount = 0;

  for (const st of stations) {
    const packId = (st.pack_id ?? "").trim();
    const stationName = (st.name ?? "").trim() || packId;
    const hasPort = portStationIds.has(packId);
    const roomCount = (st.rooms ?? []).length;
    const storefrontCount = (st.items ?? []).length;
    const stNpcs = npcsByStation.get(packId) ?? [];

    let stRole = 0;
    let stCrew = 0;
    let stPax = 0;
    let stQuest = 0;
    let stCode = 0;
    for (const n of stNpcs) {
      const r = (n.role ?? "station").trim();
      if (r === "crew") stCrew++;
      else if (r === "passenger") stPax++;
      else stRole++;
      if ((n.quest_count ?? 0) > 0 || (n.interfaces ?? []).includes("quest")) stQuest++;
      if (n.code_bound) stCode++;
    }

    const npcCount = stNpcs.length;
    const staffingRatio = roomCount > 0 ? round2Cast(npcCount / roomCount) : 0;
    let status: CatalogHubStaffingStatus;
    if (npcCount === 0) {
      status = "unstaffed";
      unstaffedStationCount++;
      if (hasPort) {
        unstaffedPortHubCount++;
        findings.push({
          severity: "error",
          code: "UNSTAFFED_PORT_HUB",
          targetId: packId,
          message: `Active trade port station '${packId}' has zero cast NPCs.`,
        });
      } else {
        findings.push({
          severity: "warning",
          code: "UNSTAFFED_STATION",
          targetId: packId,
          message: `Station '${packId}' has zero cast NPCs.`,
        });
      }
    } else if ((hasPort && npcCount < 2) || (npcCount === 1 && roomCount >= 4)) {
      status = "understaffed";
      staffedStationCount++;
      understaffedStationCount++;
      if (hasPort) {
        findings.push({
          severity: "warning",
          code: "UNDERSTAFFED_PORT_HUB",
          targetId: packId,
          message: `Trade port station '${packId}' has only ${npcCount} cast NPC (recommended 2+).`,
        });
      }
    } else {
      status = "staffed";
      staffedStationCount++;
    }

    let recommendedAction: string;
    if (status === "unstaffed") {
      recommendedAction = hasPort
        ? "Author cast pack for active trade port hub"
        : "Add station regulars to populate rooms";
    } else if (status === "understaffed") {
      recommendedAction = hasPort
        ? "Add second cast regular / broker for port traffic"
        : "Add another NPC to balance multi-room coverage";
    } else if (stQuest === 0 && hasPort) {
      recommendedAction = "Wire a quest giver for port arrival guidance";
    } else {
      recommendedAction = "Hub cast coverage met";
    }

    hubs.push({
      packId,
      stationName,
      hasPort,
      roomCount,
      storefrontCount,
      npcCount,
      stationRoleCount: stRole,
      crewCount: stCrew,
      passengerCount: stPax,
      questGiverCount: stQuest,
      codeBoundCount: stCode,
      staffingRatio,
      status,
      recommendedAction,
    });
  }

  if (stations.length > 0 && crewNpcs === 0) {
    findings.push({
      severity: "warning",
      code: "MISSING_CREW_POOL",
      targetId: "catalog",
      message: "Catalog has zero hireable crew-role NPCs.",
    });
  }
  if (stations.length > 0 && passengerNpcs === 0) {
    findings.push({
      severity: "warning",
      code: "MISSING_PASSENGER_POOL",
      targetId: "catalog",
      message: "Catalog has zero charter passenger-role NPCs.",
    });
  }

  findings.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      compareOrdinalCast(a.code, b.code) ||
      compareOrdinalCast(a.targetId, b.targetId) ||
      compareOrdinalCast(a.message, b.message),
  );

  hubs.sort(
    (a, b) =>
      hubStatusRank(a.status) - hubStatusRank(b.status) ||
      (a.hasPort === b.hasPort ? 0 : a.hasPort ? -1 : 1) ||
      a.npcCount - b.npcCount ||
      compareOrdinalCast(a.packId, b.packId),
  );

  const totalStations = hubs.length;
  const totalNpcs = npcs.length;
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;

  let stationCoveragePct = 100;
  let coverageScore = 100;
  let grade: CastOpsReadinessGrade = "A";
  let readyForRelease = true;
  let summary = "No stations or NPCs in catalog to audit.";

  if (totalStations > 0 || totalNpcs > 0) {
    stationCoveragePct =
      totalStations > 0 ? roundAwayFromZeroCast((staffedStationCount * 100) / totalStations) : 100;
    const rawScore = Math.max(0, 100 - errorCount * 18 - warningCount * 6);
    coverageScore = errorCount > 0 ? Math.min(rawScore, 74) : rawScore;
    grade = gradeForCastScore(coverageScore);
    readyForRelease = errorCount === 0 && coverageScore >= 80;
    summary = `Catalog Cast Coverage ${grade} (${coverageScore}%): ${totalNpcs} NPC(s) (${stationRoleNpcs} station / ${crewNpcs} crew / ${passengerNpcs} pax) across ${staffedStationCount}/${totalStations} station(s) · ${errorCount} err / ${warningCount} warn.`;
  }

  const mdLines: string[] = [
    "### Catalog NPC & Hub Staffing Coverage Matrix",
    "",
    summary,
  ];
  if (hubs.length > 0) {
    mdLines.push(
      "",
      "| Station | Port | Rooms | NPCs | Quest Givers | Status | Next Action |",
      "| --- | :---: | ---: | ---: | ---: | :---: | --- |",
    );
    for (const h of hubs) {
      mdLines.push(
        `| ${h.packId} | ${h.hasPort ? "yes" : "no"} | ${h.roomCount} | ${h.npcCount} | ${h.questGiverCount} | ${h.status} | ${h.recommendedAction} |`,
      );
    }
  }

  return {
    totalStations,
    staffedStationCount,
    unstaffedStationCount,
    understaffedStationCount,
    unstaffedPortHubCount,
    stationCoveragePct,
    totalNpcs,
    stationRoleNpcs,
    crewNpcs,
    passengerNpcs,
    questGiverNpcs,
    codeBoundNpcs,
    errorCount,
    warningCount,
    coverageScore,
    grade,
    readyForRelease,
    hubs,
    findings,
    summary,
    markdown: mdLines.join("\n"),
  };
}
