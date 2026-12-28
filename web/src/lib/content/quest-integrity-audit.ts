// Quest pack audit: choice groups, room details, commodity links, and the mends for
// the few faults that have one right answer. The scores here are advice; the server judges a pack.
import type { JsonValue } from "../proto";
import { WORKS_RECIPES } from "../tacsim/reference";
import type { CatalogData } from "./store";
import {
  extractQuestModels,
  opensAfter,
  prerequisiteQuests,
  QUEST_BOUNDS,
  type QuestEditorModel,
  utf8ByteLength,
} from "./quest-editor";

export interface QuestChoiceGroupAudit {
  group: string;
  paths: string[];
  questIds: string[];
  balanced: boolean;
}

export interface QuestIntegrityFinding {
  severity: "error" | "warning";
  code: string;
  questId: string;
  checkpointId?: string;
  message: string;
  suggestedRoomEntry?: string;
}

export interface QuestPackIntegrityReport {
  packScore: number;
  questCount: number;
  errorCount: number;
  warningCount: number;
  choiceGroups: QuestChoiceGroupAudit[];
  findings: QuestIntegrityFinding[];
}

export function auditQuestPack(
  quests: ReadonlyArray<QuestEditorModel>,
  catalog: CatalogData | null,
  packId = "",
): QuestPackIntegrityReport {
  const findings: QuestIntegrityFinding[] = [];
  const giverCounts = new Map<string, number>();
  const choiceMap = new Map<string, { paths: string[]; questIds: string[] }>();
  const localQuestIds = new Set(quests.map((q) => q.entryId));
  const localPrereqParent = new Map<string, string>();
  const normalizedPackId = packId.trim();

  const npcByEntry = new Map(
    (catalog?.npcs ?? []).map((n) => [n.entry_id, n]),
  );
  const stationByPack = new Map(
    (catalog?.stations ?? []).map((s) => [s.pack_id, s]),
  );
  const goodIds = new Set((catalog?.goods ?? []).map((g) => g.id));
  const unitIds = new Set((catalog?.units ?? []).map((u) => u.unit_id));

  for (const q of quests) {
    giverCounts.set(q.npc, (giverCounts.get(q.npc) ?? 0) + 1);

    if (q.choiceGroup.trim()) {
      const grp = q.choiceGroup.trim();
      const rec = choiceMap.get(grp) ?? { paths: [], questIds: [] };
      rec.paths.push(q.choicePath.trim() || "(unnamed)");
      rec.questIds.push(q.entryId);
      choiceMap.set(grp, rec);
      if (q.prerequisiteKind === "paid_passage") {
        findings.push({
          severity: "error",
          code: "CHOICE_WITH_PAID_PASSAGE",
          questId: q.entryId,
          message: `Quest '${q.entryId}' combines a choice group with 'paid_passage' prerequisite (disallowed by engine).`,
        });
      }
    }

    if (!q.title.trim()) {
      findings.push({
        severity: "error",
        code: "EMPTY_QUEST_TITLE",
        questId: q.entryId,
        message: `Quest '${q.entryId}' requires a non-empty title.`,
      });
    }

    // UTF-8 byte budget checks (canonical crates/tacsim/src/quest/model.rs bounds)
    if (utf8ByteLength(q.title) > QUEST_BOUNDS.maxTitleBytes) {
      findings.push({
        severity: "error",
        code: "TITLE_TOO_LONG",
        questId: q.entryId,
        message: `Title exceeds ${QUEST_BOUNDS.maxTitleBytes} bytes.`,
      });
    }
    if (utf8ByteLength(q.introduction) > QUEST_BOUNDS.maxIntroductionBytes) {
      findings.push({
        severity: "error",
        code: "INTRO_TOO_LONG",
        questId: q.entryId,
        message: `Introduction exceeds ${QUEST_BOUNDS.maxIntroductionBytes} bytes.`,
      });
    }
    if (utf8ByteLength(q.completion) > QUEST_BOUNDS.maxCompletionBytes) {
      findings.push({
        severity: "error",
        code: "COMPLETION_TOO_LONG",
        questId: q.entryId,
        message: `Completion exceeds ${QUEST_BOUNDS.maxCompletionBytes} bytes.`,
      });
    }
    if (
      q.rewardSummary &&
      utf8ByteLength(q.rewardSummary) > QUEST_BOUNDS.maxRewardSummaryBytes
    ) {
      findings.push({
        severity: "error",
        code: "REWARD_SUMMARY_TOO_LONG",
        questId: q.entryId,
        message: `Reward summary exceeds ${QUEST_BOUNDS.maxRewardSummaryBytes} bytes.`,
      });
    }
    if (q.turnInDestination?.trim() && !q.turnInNpc?.trim()) {
      findings.push({
        severity: "error",
        code: "ORPHAN_TURN_IN_DEST",
        questId: q.entryId,
        message: `Quest '${q.title}' sets turn_in_destination without turn_in_npc.`,
      });
    }
    if (q.turnInNpc?.trim() && npcByEntry.size > 0 && !npcByEntry.has(q.turnInNpc.trim())) {
      findings.push({
        severity: "error",
        code: "MISSING_TURN_IN_NPC",
        questId: q.entryId,
        message: `Turn-in NPC '${q.turnInNpc}' was not found in catalog cast.`,
      });
    }
    for (const pre of prerequisiteQuests(q)) {
      if (!pre) {
        findings.push({
          severity: "error",
          code: "EMPTY_PREREQUISITE_QUEST",
          questId: q.entryId,
          message: `Quest '${q.title}' has prerequisite kind '${q.prerequisiteKind}' with no target quest.`,
        });
      } else {
        const slashIdx = pre.indexOf("/");
        const prePack = slashIdx >= 0 ? pre.slice(0, slashIdx) : "";
        const preEntry = slashIdx >= 0 ? pre.slice(slashIdx + 1) : pre;
        if (slashIdx < 0 || !prePack.trim() || !preEntry.trim()) {
          findings.push({
            severity: "error",
            code: "UNQUALIFIED_PREREQUISITE_QUEST",
            questId: q.entryId,
            message: `Quest '${q.entryId}' prerequisite '${pre}' must be pack-qualified as 'pack_id/entry_id' (bare ids never match at runtime).`,
          });
        }
        const isSamePack = slashIdx < 0 || !normalizedPackId || prePack === normalizedPackId;
        if (isSamePack && preEntry === q.entryId) {
          findings.push({
            severity: "error",
            code: "SELF_PREREQUISITE_CYCLE",
            questId: q.entryId,
            message: `Quest '${q.entryId}' cannot require itself as a prerequisite.`,
          });
        } else {
          let localTarget = "";
          let isIntraPack = false;
          if (slashIdx < 0) {
            localTarget = pre;
            isIntraPack = true;
          } else if (normalizedPackId && prePack === normalizedPackId) {
            localTarget = preEntry;
            isIntraPack = true;
          } else if (!normalizedPackId && localQuestIds.has(preEntry)) {
            localTarget = preEntry;
          }
          if (isIntraPack && !localQuestIds.has(localTarget)) {
            findings.push({
              severity: "error",
              code: "MISSING_PREREQUISITE_QUEST",
              questId: q.entryId,
              message: `Quest '${q.entryId}' requires missing intra-pack prerequisite '${pre}'.`,
            });
          } else if (q.prerequisiteKind === "completed" && localTarget && localQuestIds.has(localTarget)) {
            localPrereqParent.set(q.entryId, localTarget);
          }
        }
      }
    }

    // Giver link check when catalog NPCs are populated
    if (npcByEntry.size > 0) {
      const giver = npcByEntry.get(q.npc);
      if (!giver) {
        findings.push({
          severity: "error",
          code: "MISSING_GIVER_NPC",
          questId: q.entryId,
          message: `Quest giver '${q.npc}' was not found in catalog cast.`,
        });
      }
    }

    if (q.checkpoints.length === 0) {
      findings.push({
        severity: "error",
        code: "NO_CHECKPOINTS",
        questId: q.entryId,
        message: `Quest '${q.title}' has 0 checkpoints.`,
      });
    } else if (q.checkpoints.length > QUEST_BOUNDS.maxCheckpoints) {
      findings.push({
        severity: "error",
        code: "TOO_MANY_CHECKPOINTS",
        questId: q.entryId,
        message: `Quest '${q.title}' has ${q.checkpoints.length} checkpoints (limit ${QUEST_BOUNDS.maxCheckpoints}).`,
      });
    }

    const seenCpIds = new Set<string>();
    for (const cp of q.checkpoints) {
      const cpId = cp.id.trim();
      if (cpId && seenCpIds.has(cpId)) {
        findings.push({
          severity: "error",
          code: "DUPLICATE_CHECKPOINT_ID",
          questId: q.entryId,
          checkpointId: cp.id,
          message: `Duplicate checkpoint id '${cp.id}' on quest '${q.entryId}'.`,
        });
      } else if (cpId) {
        seenCpIds.add(cpId);
      }

      if (utf8ByteLength(cp.instructions) > QUEST_BOUNDS.maxInstructionsBytes) {
        findings.push({
          severity: "error",
          code: "INSTRUCTIONS_TOO_LONG",
          questId: q.entryId,
          checkpointId: cp.id,
          message: `Checkpoint '${cp.id}' instructions exceed ${QUEST_BOUNDS.maxInstructionsBytes} bytes.`,
        });
      }
      if (cp.objective.kind === "observation" && !cp.detail.trim()) {
        findings.push({
          severity: "error",
          code: "EMPTY_OBSERVATION_DETAIL",
          questId: q.entryId,
          checkpointId: cp.id,
          message: `Observation checkpoint '${cp.id}' requires a non-empty room detail key.`,
        });
      }

      if (stationByPack.size > 0) {
        const station = stationByPack.get(cp.roomPack);
        if (!station) {
          findings.push({
            severity: "warning",
            code: "UNKNOWN_STATION_PACK",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Checkpoint '${cp.id}' targets unknown station '${cp.roomPack}'.`,
          });
        } else {
          const roomNorm =
            cp.roomPack && cp.roomEntry.startsWith(`${cp.roomPack}.`)
              ? cp.roomEntry.slice(cp.roomPack.length + 1)
              : cp.roomEntry;
          const room = station.rooms.find((r) => r.id === cp.roomEntry || r.id === roomNorm);
          if (!room) {
            findings.push({
              severity: "error",
              code: "BROKEN_CHECKPOINT_ROOM",
              questId: q.entryId,
              checkpointId: cp.id,
              message: `Checkpoint '${cp.id}' references missing room '${cp.roomEntry}' in ${cp.roomPack}.`,
              suggestedRoomEntry: station.rooms[0]?.id,
            });
          } else if (
            cp.objective.kind === "observation" &&
            cp.detail.trim() &&
            room.details.length > 0 &&
            !room.details.some((d) => foldDetailKeyword(d) === foldDetailKeyword(cp.detail))
          ) {
            findings.push({
              severity: "warning",
              code: "MISSING_OBSERVATION_DETAIL",
              questId: q.entryId,
              checkpointId: cp.id,
              message: `Observation detail '${cp.detail}' is not listed on room '${room.name}'.`,
            });
          }
        }
      }

      if (cp.objective.kind === "contact" && npcByEntry.size > 0) {
        if (!npcByEntry.has(cp.objective.npc)) {
          findings.push({
            severity: "error",
            code: "MISSING_CONTACT_NPC",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Contact objective references missing cast entry '${cp.objective.npc}'.`,
          });
        }
      }
      if (
        (cp.objective.kind === "passenger" || cp.objective.kind === "paid_passage") &&
        npcByEntry.size > 0 &&
        !npcByEntry.has(cp.objective.npc)
      ) {
        findings.push({
          severity: "error",
          code: "MISSING_PASSENGER_NPC",
          questId: q.entryId,
          checkpointId: cp.id,
          message: `Passenger objective references missing cast entry '${cp.objective.npc}'.`,
        });
      }
      if (
        (cp.objective.kind === "trade" || cp.objective.kind === "paid_passage") &&
        cp.objective.origin.trim() &&
        cp.objective.origin.trim() === cp.objective.destination.trim()
      ) {
        findings.push({
          severity: "error",
          code: "SAME_ORIGIN_DEST",
          questId: q.entryId,
          checkpointId: cp.id,
          message: `Objective on '${cp.id}' has identical origin and destination ('${cp.objective.origin}').`,
        });
      }

      if (
        cp.objective.kind === "trade" ||
        cp.objective.kind === "market_purchase" ||
        cp.objective.kind === "market_sale" ||
        cp.objective.kind === "surface_mine"
      ) {
        if (goodIds.size > 0 && !goodIds.has(cp.objective.commodity)) {
          findings.push({
            severity: "error",
            code: "UNKNOWN_TRADE_COMMODITY",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Commodity objective references unknown good '${cp.objective.commodity}'.`,
          });
        }
        if (cp.objective.quantity <= 0) {
          findings.push({
            severity: "error",
            code: "INVALID_TRADE_QTY",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Commodity objective on '${cp.id}' requires positive quantity.`,
          });
        }
      }
      if (cp.objective.kind === "works_order") {
        const { recipe = "metals", runs = 1 } = cp.objective;
        if (!WORKS_RECIPES.some(([id]) => id === recipe)) {
          findings.push({
            severity: "error",
            code: "UNKNOWN_WORKS_RECIPE",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Works order objective references unknown recipe '${recipe}'.`,
          });
        }
        if (runs <= 0) {
          findings.push({
            severity: "error",
            code: "INVALID_WORKS_RUNS",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Works order objective on '${cp.id}' requires a positive number of runs.`,
          });
        }
      }
      if (cp.objective.kind === "ship_refit") {
        const refitUnit = (cp.objective.unit ?? "").trim();
        if (!refitUnit || (unitIds.size > 0 && !unitIds.has(refitUnit))) {
          findings.push({
            severity: "error",
            code: "UNKNOWN_REFIT_UNIT",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Ship refit objective references unknown unit '${refitUnit || "(empty)"}'.`,
          });
        }
      }
      if (cp.objective.kind === "survey") {
        const mode = (cp.objective.mode ?? "").trim();
        if (mode !== "scan" && mode !== "sound") {
          findings.push({
            severity: "error",
            code: "INVALID_SURVEY_MODE",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Survey objective on '${cp.id}' has invalid mode '${mode || "(empty)"}' (must be 'scan' or 'sound').`,
          });
        }
      }
    }
  }

  // Detect multi-hop prerequisite cycles (length >= 2) within the pack
  const cycleReported = new Set<string>();
  for (const startId of localPrereqParent.keys()) {
    const pathIndex = new Map<string, number>();
    const path: string[] = [];
    let cur: string | undefined = startId;
    while (cur && !pathIndex.has(cur)) {
      pathIndex.set(cur, path.length);
      path.push(cur);
      cur = localPrereqParent.get(cur);
    }
    if (cur && pathIndex.has(cur)) {
      const cycleStart = pathIndex.get(cur)!;
      const members = path.slice(cycleStart);
      if (members.length >= 2) {
        const chain = [...members, cur].join(" -> ");
        for (const member of members) {
          if (!cycleReported.has(member)) {
            cycleReported.add(member);
            findings.push({
              severity: "error",
              code: "PREREQUISITE_CYCLE",
              questId: member,
              message: `Quest '${member}' participates in a prerequisite cycle (${chain}).`,
            });
          }
        }
      }
    }
  }

  for (const [giverId, count] of giverCounts.entries()) {
    if (count > QUEST_BOUNDS.maxQuestsPerNpc) {
      findings.push({
        severity: "error",
        code: "GIVER_OVER_CAP",
        questId: quests.find((q) => q.npc === giverId)?.entryId ?? "",
        message: `Giver '${giverId}' carries ${count} quests (limit ${QUEST_BOUNDS.maxQuestsPerNpc}).`,
      });
    }
  }

  const choiceGroups: QuestChoiceGroupAudit[] = [];
  for (const [group, rec] of choiceMap.entries()) {
    const distinctPaths = new Set(rec.paths);
    // Runtime blocks only `taken.group == choice.group && taken.path != choice.path` (quest/commands.rs:249),
    // so multiple quests sharing the same `(group, path)` along one branch are valid.
    const balanced = distinctPaths.size >= 2;
    if (distinctPaths.size < 2) {
      findings.push({
        severity: "warning",
        code: "SINGLE_BRANCH_CHOICE_GROUP",
        questId: rec.questIds[0] ?? "",
        message: `Choice group '${group}' only has ${distinctPaths.size} distinct path; players need at least 2 mutually exclusive options.`,
      });
    }
    choiceGroups.push({
      group,
      paths: rec.paths,
      questIds: rec.questIds,
      balanced,
    });
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const packScore = Math.max(0, Math.min(100, 100 - errorCount * 15 - warningCount * 6));

  return {
    packScore,
    questCount: quests.length,
    errorCount,
    warningCount,
    choiceGroups,
    findings,
  };
}

/** Fold a room-detail word the way the game does before it looks one up (`fold_detail_keyword`). */
export function foldDetailKeyword(keyword: string): string {
  return keyword
    .trim()
    .replace(/ +/g, "_")
    .replace(/[A-Z]/g, (ch) => ch.toLowerCase());
}

/**
 * Mend the faults in one quest that the server refuses and that have one right answer:
 * a blank or repeated checkpoint id, a prerequisite in this pack without its pack id,
 * and a turn-in destination with no turn-in person.
 * Every other finding needs the author.
 */
export function repairQuestIntegrity(
  quest: QuestEditorModel,
  packId: string,
  localQuestIds: ReadonlySet<string>,
): { updated: QuestEditorModel; fixedCount: number } {
  let fixedCount = 0;
  const updated: QuestEditorModel = { ...quest };

  const pre = quest.prerequisiteQuest.trim();
  if (
    quest.prerequisiteKind === "completed" &&
    packId.trim() &&
    pre !== quest.entryId &&
    localQuestIds.has(pre)
  ) {
    updated.prerequisiteQuest = `${packId.trim()}/${pre}`;
    fixedCount += 1;
  }
  if (quest.turnInDestination?.trim() && !quest.turnInNpc?.trim()) {
    updated.turnInDestination = "";
    fixedCount += 1;
  }

  // Keep every id that is already good, so a new id never takes one of them.
  const usedIds = new Set(quest.checkpoints.map((cp) => cp.id.trim()));
  const seenIds = new Set<string>();
  updated.checkpoints = quest.checkpoints.map((cp, idx) => {
    const next = { ...cp };
    const id = cp.id.trim();
    if (!id || seenIds.has(id)) {
      const base = id || `step_${idx + 1}`;
      let unique = base;
      for (let suffix = 2; usedIds.has(unique); suffix++) unique = `${base}_${suffix}`;
      next.id = unique;
      usedIds.add(unique);
      fixedCount += 1;
    }
    seenIds.add(next.id.trim());
    return next;
  });

  return { updated, fixedCount };
}

export interface QuestPackCampaignReadinessReport {
  audit: QuestPackIntegrityReport;
  questCount: number;
  rootQuestCount: number;
  chainedQuestCount: number;
  choiceQuestCount: number;
  totalCheckpoints: number;
  avgCheckpointsPerQuest: number;
  distinctObjectiveKinds: string[];
  objectiveKindCount: number;
  cycleQuestIds: string[];
  missingPrereqCount: number;
  unqualifiedPrereqCount: number;
  brokenRefCount: number;
  byteOverflowCount: number;
  overCapGiverCount: number;
  unbalancedChoiceGroupCount: number;
  campaignReadinessScore: number;
  needsHealing: boolean;
}

export interface QuestPackHealResult {
  doc: JsonValue;
  healed: boolean;
  questsTouched: number;
  totalFixes: number;
  scoreBefore: number;
  scoreAfter: number;
  summary: string;
}

function compareOrdinalQuest(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function round1AwayQuest(val: number): number {
  const scaled = val * 10;
  return (scaled >= 0 ? Math.floor(scaled + 0.5) : -Math.floor(-scaled + 0.5)) / 10;
}

/**
 * Audit pack-wide quest campaign readiness: prerequisite cycle & dangling-prereq graph health,
 * catalog ref integrity, UTF-8 prose bounds, objective diversity, and giver cap balance (0–100, A–F).
 */
export function analyzeQuestPackCampaignReadiness(
  quests: ReadonlyArray<QuestEditorModel>,
  catalog: CatalogData | null,
  packId = "",
): QuestPackCampaignReadinessReport {
  const audit = auditQuestPack(quests, catalog, packId);

  let rootQuestCount = 0;
  let chainedQuestCount = 0;
  let choiceQuestCount = 0;
  let totalCheckpoints = 0;
  const objectiveKindsSet = new Set<string>();

  for (const q of quests) {
    if (q.prerequisiteKind === "open" || q.prerequisiteKind === "not_completed") rootQuestCount++;
    else if (opensAfter(q).length > 0) chainedQuestCount++;
    if (q.choiceGroup.trim()) choiceQuestCount++;
    totalCheckpoints += q.checkpoints.length;
    for (const cp of q.checkpoints) {
      const k = cp.objective.kind.trim();
      if (k) objectiveKindsSet.add(k);
    }
  }

  const distinctObjectiveKinds = [...objectiveKindsSet].sort(compareOrdinalQuest);
  const avgCheckpointsPerQuest =
    quests.length > 0 ? round1AwayQuest(totalCheckpoints / quests.length) : 0;

  const cycleSet = new Set<string>();
  let missingPrereqCount = 0;
  let unqualifiedPrereqCount = 0;
  let brokenRefCount = 0;
  let byteOverflowCount = 0;
  let overCapGiverCount = 0;
  let otherErrorCount = 0;

  for (const f of audit.findings) {
    if (f.code === "PREREQUISITE_CYCLE" || f.code === "SELF_PREREQUISITE_CYCLE") {
      if (f.questId) cycleSet.add(f.questId);
    } else if (f.code === "MISSING_PREREQUISITE_QUEST" || f.code === "EMPTY_PREREQUISITE_QUEST") {
      missingPrereqCount++;
    } else if (f.code === "UNQUALIFIED_PREREQUISITE_QUEST") {
      unqualifiedPrereqCount++;
    } else if (
      f.code === "BROKEN_CHECKPOINT_ROOM" ||
      f.code === "UNKNOWN_TRADE_COMMODITY" ||
      f.code === "UNKNOWN_REFIT_UNIT" ||
      f.code === "MISSING_GIVER_NPC" ||
      f.code === "MISSING_TURN_IN_NPC" ||
      f.code === "MISSING_CONTACT_NPC" ||
      f.code === "MISSING_PASSENGER_NPC"
    ) {
      brokenRefCount++;
    } else if (
      f.code === "TITLE_TOO_LONG" ||
      f.code === "INTRO_TOO_LONG" ||
      f.code === "COMPLETION_TOO_LONG" ||
      f.code === "REWARD_SUMMARY_TOO_LONG" ||
      f.code === "INSTRUCTIONS_TOO_LONG"
    ) {
      byteOverflowCount++;
    } else if (f.code === "GIVER_OVER_CAP") {
      overCapGiverCount++;
    } else if (f.severity === "error") {
      otherErrorCount++;
    }
  }

  const cycleQuestIds = [...cycleSet].sort(compareOrdinalQuest);
  const unbalancedChoiceGroupCount = audit.choiceGroups.filter((g) => !g.balanced).length;

  let penalty = 0;
  penalty += Math.min(30, cycleQuestIds.length * 15);
  penalty += Math.min(20, (missingPrereqCount + unqualifiedPrereqCount) * 10);
  penalty += Math.min(25, brokenRefCount * 8);
  penalty += Math.min(15, byteOverflowCount * 8 + overCapGiverCount * 10 + otherErrorCount * 8);
  penalty += Math.min(
    10,
    unbalancedChoiceGroupCount * 5 + Math.max(0, audit.warningCount - unbalancedChoiceGroupCount) * 3,
  );

  const campaignReadinessScore = Math.max(0, Math.min(100, 100 - penalty));

  const localQuestIds = new Set(quests.map((q) => q.entryId));
  const needsHealing = quests.some(
    (q) => repairQuestIntegrity(q, packId, localQuestIds).fixedCount > 0,
  );

  return {
    audit,
    questCount: quests.length,
    rootQuestCount,
    chainedQuestCount,
    choiceQuestCount,
    totalCheckpoints,
    avgCheckpointsPerQuest,
    distinctObjectiveKinds,
    objectiveKindCount: distinctObjectiveKinds.length,
    cycleQuestIds,
    missingPrereqCount,
    unqualifiedPrereqCount,
    brokenRefCount,
    byteOverflowCount,
    overCapGiverCount,
    unbalancedChoiceGroupCount,
    campaignReadinessScore,
    needsHealing,
  };
}

/** The fields of a stored quest that a heal may write. */
interface RawQuestDef {
  prerequisite?: JsonValue;
  turn_in_destination?: string;
  checkpoints?: Array<{ id: string }>;
}

/**
 * Mend every quest of a pack with `repairQuestIntegrity`. The pack comes back
 * unchanged when it has none of those faults.
 */
export function healQuestPackIntegrity(
  doc: JsonValue,
  catalog: CatalogData | null,
  packId = "",
): QuestPackHealResult {
  const manifest = (doc as { manifest?: { id?: unknown } } | null)?.manifest;
  const resolvedPackId =
    packId.trim() || (typeof manifest?.id === "string" ? manifest.id.trim() : "");
  const quests = extractQuestModels(doc);
  const scoreBefore = analyzeQuestPackCampaignReadiness(quests, catalog, resolvedPackId)
    .campaignReadinessScore;

  const localQuestIds = new Set(quests.map((q) => q.entryId));
  const nextDoc = JSON.parse(JSON.stringify(doc)) as {
    entries: Record<string, { def: RawQuestDef }>;
  };
  let questsTouched = 0;
  let totalFixes = 0;
  for (const quest of quests) {
    const { updated, fixedCount } = repairQuestIntegrity(quest, resolvedPackId, localQuestIds);
    if (fixedCount === 0) continue;
    // Only the mended fields are written. The editor's own write fills in and drops others.
    const def = nextDoc.entries[quest.entryId]!.def;
    if (updated.prerequisiteQuest !== quest.prerequisiteQuest) {
      def.prerequisite = { completed: { quest: updated.prerequisiteQuest } };
    }
    if (updated.turnInDestination !== quest.turnInDestination) delete def.turn_in_destination;
    updated.checkpoints.forEach((cp, idx) => {
      if (cp.id !== quest.checkpoints[idx]!.id) def.checkpoints![idx]!.id = cp.id;
    });
    questsTouched += 1;
    totalFixes += fixedCount;
  }
  const healedDoc = totalFixes > 0 ? (nextDoc as unknown as JsonValue) : doc;
  const scoreAfter =
    totalFixes > 0
      ? analyzeQuestPackCampaignReadiness(extractQuestModels(healedDoc), catalog, resolvedPackId)
          .campaignReadinessScore
      : scoreBefore;
  return {
    doc: healedDoc,
    healed: totalFixes > 0,
    questsTouched,
    totalFixes,
    scoreBefore,
    scoreAfter,
    summary:
      totalFixes > 0
        ? `Mended ${totalFixes} fault(s) in ${questsTouched} quest(s).`
        : "No fault here has an automatic mend.",
  };
}

// =========================================================================
// Multi-Pack Catalog Quest Suite & Port Coverage Auditor (PR 258 / Engine #140)
// =========================================================================

export type QuestActivityPillar =
  | "onboarding"
  | "trade"
  | "field_industry"
  | "survey";

export type QuestSuiteCoverageFindingCode =
  | "EMPTY_QUEST_SUITE"
  | "GLOBAL_GIVER_OVER_CAP"
  | "UNKNOWN_QUEST_GIVER"
  | "BROKEN_SUITE_PREREQUISITE"
  | "SUITE_PREREQ_CYCLE"
  | "DUPLICATE_CROSS_PACK_QUEST_ID"
  | "DUPLICATE_QUEST_TITLE"
  | "UNCOVERED_PORT_DESTINATION"
  | "MISSING_ACTIVITY_PILLAR";

export interface QuestCoveragePackInput {
  packId: string;
  quests: readonly QuestEditorModel[];
}

export interface QuestSuiteCoverageFinding {
  severity: "error" | "warning";
  code: QuestSuiteCoverageFindingCode;
  targetId: string;
  message: string;
}

export interface QuestSuitePortCoverageRow {
  portId: string;
  venue: string;
  questCount: number;
  giverCount: number;
  covered: boolean;
}

export interface QuestSuiteGiverCoverageRow {
  npcId: string;
  name: string;
  questCount: number;
  packCount: number;
  overCap: boolean;
  hasQuestInterface: boolean;
}

export interface CatalogQuestCoverageReport {
  packCount: number;
  totalQuests: number;
  totalPortCount: number;
  coveredPortCount: number;
  portCoveragePct: number;
  coveredPillarCount: number;
  missingPillars: QuestActivityPillar[];
  crossPackEdgeCount: number;
  maxChainDepth: number;
  overCapGiverCount: number;
  errorCount: number;
  warningCount: number;
  score: number;
  portRows: QuestSuitePortCoverageRow[];
  giverRows: QuestSuiteGiverCoverageRow[];
  findings: QuestSuiteCoverageFinding[];
  summary: string;
  markdownReport: string;
}

const QUEST_ACTIVITY_PILLAR_ORDER: readonly QuestActivityPillar[] = [
  "onboarding",
  "trade",
  "field_industry",
  "survey",
];

function classifyQuestObjectivePillar(kind: string): QuestActivityPillar {
  if (
    kind === "trade" ||
    kind === "market_purchase" ||
    kind === "market_sale" ||
    kind === "passenger"
  ) {
    return "trade";
  }
  if (
    kind === "surface_mine" ||
    kind === "works_order" ||
    kind === "ship_refit" ||
    kind === "prospecting_license" ||
    kind === "rig_aboard"
  ) {
    return "field_industry";
  }
  if (kind === "survey_commission" || kind === "survey") {
    return "survey";
  }
  return "onboarding";
}

function roundPctAwayQuest(num: number, den: number): number {
  if (den <= 0) return 100;
  return Math.floor((num * 100) / den + 0.5);
}

/**
 * Audit a multi-pack quest suite against the full live catalog: enforces the
 * global MAX_QUESTS_PER_NPC = 8 giver cap across packs, validates cross-pack
 * prerequisites & cycle freedom, measures 4-pillar activity coverage, and
 * benchmarks every catalog port's quest density (PR 258 / Engine #140).
 */
export function auditCatalogQuestCoverage(
  packs: readonly QuestCoveragePackInput[],
  catalog: CatalogData | null,
): CatalogQuestCoverageReport {
  const sortedPacks = [...(packs ?? [])].sort((a, b) =>
    compareOrdinalQuest((a.packId ?? "").trim(), (b.packId ?? "").trim()),
  );

  interface FlattenedQuest {
    packId: string;
    qualifiedId: string;
    quest: QuestEditorModel;
  }

  const entries: FlattenedQuest[] = [];
  const packIdsPresent = new Set<string>();
  const allQualifiedIds = new Set<string>();

  for (const p of sortedPacks) {
    const pid = (p.packId ?? "").trim();
    if (pid) packIdsPresent.add(pid);
    const qs = [...(p.quests ?? [])].sort((a, b) =>
      compareOrdinalQuest(a.entryId, b.entryId),
    );
    for (const q of qs) {
      const qid = pid ? `${pid}/${q.entryId}` : q.entryId;
      entries.push({ packId: pid, qualifiedId: qid, quest: q });
      allQualifiedIds.add(qid);
    }
  }

  const npcMap = new Map<
    string,
    { entryId: string; name: string; hasQuestInterface: boolean }
  >();
  for (const n of catalog?.npcs ?? []) {
    npcMap.set(n.entry_id, {
      entryId: n.entry_id,
      name: n.name || n.entry_id,
      hasQuestInterface: (n.interfaces ?? []).includes("quest"),
    });
  }

  const catalogPorts = [...(catalog?.ports ?? [])].sort((a, b) =>
    compareOrdinalQuest(a.id, b.id),
  );
  const portQuestSets = new Map<string, Set<string>>();
  const portGiverSets = new Map<string, Set<string>>();
  for (const p of catalogPorts) {
    portQuestSets.set(p.id, new Set<string>());
    portGiverSets.set(p.id, new Set<string>());
  }

  const touchPortToken = (
    tok: string | undefined,
    qualifiedId: string,
    giverId: string,
  ): void => {
    const norm = (tok ?? "").trim().toLowerCase();
    if (!norm) return;
    for (const p of catalogPorts) {
      const pidLow = p.id.trim().toLowerCase();
      const locLow = (p.location ?? "").trim().toLowerCase();
      if (norm === pidLow || (locLow.length > 0 && norm === locLow)) {
        portQuestSets.get(p.id)?.add(qualifiedId);
        if (giverId) portGiverSets.get(p.id)?.add(giverId);
      }
    }
  };

  const touchPortArea = (
    area: string | undefined,
    qualifiedId: string,
    giverId: string,
  ): void => {
    const norm = (area ?? "").trim();
    if (!norm) return;
    for (const p of catalogPorts) {
      if ((p.area ?? "").trim() === norm) {
        portQuestSets.get(p.id)?.add(qualifiedId);
        if (giverId) portGiverSets.get(p.id)?.add(giverId);
      }
    }
  };

  const giverCounts = new Map<string, number>();
  const giverPacks = new Map<string, Set<string>>();
  const entryIdPacks = new Map<string, Set<string>>();
  const titleOwners = new Map<string, string[]>();
  const pillarCounts: Record<QuestActivityPillar, number> = {
    onboarding: 0,
    trade: 0,
    field_industry: 0,
    survey: 0,
  };

  for (const e of entries) {
    const q = e.quest;
    const giverId = (q.npc ?? "").trim();
    if (giverId) {
      giverCounts.set(giverId, (giverCounts.get(giverId) ?? 0) + 1);
      if (!giverPacks.has(giverId)) giverPacks.set(giverId, new Set<string>());
      giverPacks.get(giverId)!.add(e.packId);
    }

    if (!entryIdPacks.has(q.entryId)) entryIdPacks.set(q.entryId, new Set<string>());
    entryIdPacks.get(q.entryId)!.add(e.packId);

    const normTitle = (q.title ?? "").trim().toLowerCase();
    if (normTitle) {
      const list = titleOwners.get(normTitle) ?? [];
      list.push(e.qualifiedId);
      titleOwners.set(normTitle, list);
    }

    touchPortToken(q.destination, e.qualifiedId, giverId);
    touchPortToken(q.turnInDestination, e.qualifiedId, giverId);

    for (const cp of q.checkpoints ?? []) {
      const kind = cp.objective?.kind ?? "observation";
      pillarCounts[classifyQuestObjectivePillar(kind)] += 1;
      touchPortArea(cp.roomPack, e.qualifiedId, giverId);
      if (kind === "trade" || kind === "passenger" || kind === "paid_passage") {
        touchPortToken(cp.objective?.origin, e.qualifiedId, giverId);
        touchPortToken(cp.objective?.destination, e.qualifiedId, giverId);
      } else if (kind === "market_purchase" || kind === "market_sale" || kind === "works_order") {
        touchPortToken(cp.objective?.market, e.qualifiedId, giverId);
      } else if (kind === "ship_refit") {
        touchPortToken(cp.objective?.destination, e.qualifiedId, giverId);
      }
    }
  }

  const findings: QuestSuiteCoverageFinding[] = [];

  if (entries.length === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_QUEST_SUITE",
      targetId: "suite",
      message: "No quests authored across loaded suite packs.",
    });
  }

  // Cross-pack prerequisite graph & cycle detection
  const parentMap = new Map<string, string>();
  let crossPackEdgeCount = 0;

  for (const e of entries) {
    const q = e.quest;
    const opens = opensAfter(q);
    for (const pre of prerequisiteQuests(q)) {
      if (!pre) continue;
      const slashIdx = pre.indexOf("/");
      const prePack = slashIdx >= 0 ? pre.slice(0, slashIdx).trim() : e.packId;
      const preEntry = slashIdx >= 0 ? pre.slice(slashIdx + 1).trim() : pre;
      const targetKey = prePack ? `${prePack}/${preEntry}` : preEntry;
      if (allQualifiedIds.has(targetKey)) {
        // One of several that is missing or goes round in a circle still leaves the others.
        if (opens.length === 1) parentMap.set(e.qualifiedId, targetKey);
        if (opens.includes(pre) && prePack !== e.packId) {
          crossPackEdgeCount += 1;
        }
      } else if (!prePack || packIdsPresent.has(prePack)) {
        findings.push({
          severity: "error",
          code: "BROKEN_SUITE_PREREQUISITE",
          targetId: e.qualifiedId,
          message: `Quest '${e.qualifiedId}' requires missing suite prerequisite '${targetKey}'.`,
        });
      }
    }
  }

  const sortedQualifiedIds = entries.map((e) => e.qualifiedId).sort(compareOrdinalQuest);
  const seenCycleSigs = new Set<string>();
  const cycleNodes = new Set<string>();

  for (const startId of sortedQualifiedIds) {
    if (!parentMap.has(startId)) continue;
    const pathIdx = new Map<string, number>();
    const path: string[] = [];
    let cur: string | undefined = startId;
    while (cur && !pathIdx.has(cur)) {
      pathIdx.set(cur, path.length);
      path.push(cur);
      cur = parentMap.get(cur);
    }
    if (cur && pathIdx.has(cur)) {
      const cycle = path.slice(pathIdx.get(cur)!);
      for (const m of cycle) cycleNodes.add(m);
      const sortedCycle = [...cycle].sort(compareOrdinalQuest);
      const sig = sortedCycle.join(" -> ");
      if (!seenCycleSigs.has(sig)) {
        seenCycleSigs.add(sig);
        findings.push({
          severity: "error",
          code: "SUITE_PREREQ_CYCLE",
          targetId: sortedCycle[0] ?? startId,
          message: `Prerequisite cycle detected across quest suite: ${sig}.`,
        });
      }
    }
  }

  const depthMemo = new Map<string, number>();
  const computeDepth = (id: string, stack: Set<string>): number => {
    if (cycleNodes.has(id) || stack.has(id)) return 0;
    const cached = depthMemo.get(id);
    if (cached !== undefined) return cached;
    const parent = parentMap.get(id);
    if (!parent) {
      depthMemo.set(id, 1);
      return 1;
    }
    if (cycleNodes.has(parent)) {
      depthMemo.set(id, 0);
      return 0;
    }
    stack.add(id);
    const pd = computeDepth(parent, stack);
    stack.delete(id);
    const d = pd > 0 ? pd + 1 : 0;
    depthMemo.set(id, d);
    return d;
  };

  let maxChainDepth = 0;
  for (const qid of sortedQualifiedIds) {
    const d = computeDepth(qid, new Set<string>());
    if (d > maxChainDepth) maxChainDepth = d;
  }

  // Global giver workload
  const giverRows: QuestSuiteGiverCoverageRow[] = [];
  for (const [npcId, questCount] of giverCounts.entries()) {
    const meta = npcMap.get(npcId);
    const pCount = giverPacks.get(npcId)?.size ?? 0;
    const overCap = questCount > QUEST_BOUNDS.maxQuestsPerNpc;
    giverRows.push({
      npcId,
      name: meta?.name ?? npcId,
      questCount,
      packCount: pCount,
      overCap,
      hasQuestInterface: meta ? meta.hasQuestInterface : true,
    });
  }
  giverRows.sort(
    (a, b) => b.questCount - a.questCount || compareOrdinalQuest(a.npcId, b.npcId),
  );

  let overCapGiverCount = 0;
  for (const g of giverRows) {
    if (g.overCap) {
      overCapGiverCount += 1;
      findings.push({
        severity: "error",
        code: "GLOBAL_GIVER_OVER_CAP",
        targetId: g.npcId,
        message: `Quest giver '${g.npcId}' has ${g.questCount} quest(s) across ${g.packCount} pack(s), exceeding cap ${QUEST_BOUNDS.maxQuestsPerNpc}.`,
      });
    }
    if (npcMap.size > 0 && !npcMap.has(g.npcId)) {
      findings.push({
        severity: "error",
        code: "UNKNOWN_QUEST_GIVER",
        targetId: g.npcId,
        message: `Quest giver '${g.npcId}' is not defined in the catalog cast.`,
      });
    }
  }

  // Duplicate cross-pack entry IDs
  const sortedEntryIds = [...entryIdPacks.keys()].sort(compareOrdinalQuest);
  for (const eid of sortedEntryIds) {
    const pSet = entryIdPacks.get(eid)!;
    if (pSet.size > 1) {
      const pNames = [...pSet].sort(compareOrdinalQuest);
      findings.push({
        severity: "warning",
        code: "DUPLICATE_CROSS_PACK_QUEST_ID",
        targetId: eid,
        message: `Quest entry '${eid}' is duplicated across ${pSet.size} pack(s) (${pNames.join(", ")}).`,
      });
    }
  }

  // Duplicate quest titles
  const sortedTitles = [...titleOwners.keys()].sort(compareOrdinalQuest);
  for (const t of sortedTitles) {
    const owners = titleOwners.get(t)!;
    if (owners.length > 1) {
      const sortedOwners = [...owners].sort(compareOrdinalQuest);
      findings.push({
        severity: "warning",
        code: "DUPLICATE_QUEST_TITLE",
        targetId: sortedOwners[0] ?? t,
        message: `Duplicate quest title shared by ${sortedOwners.length} quest(s): ${sortedOwners.join(", ")}.`,
      });
    }
  }

  // Port coverage rows (weakest-first)
  const portRows: QuestSuitePortCoverageRow[] = catalogPorts.map((p) => {
    const qCnt = portQuestSets.get(p.id)?.size ?? 0;
    const gCnt = portGiverSets.get(p.id)?.size ?? 0;
    return {
      portId: p.id,
      venue: p.venue || p.id,
      questCount: qCnt,
      giverCount: gCnt,
      covered: qCnt > 0,
    };
  });
  portRows.sort(
    (a, b) => a.questCount - b.questCount || compareOrdinalQuest(a.portId, b.portId),
  );

  let coveredPortCount = 0;
  for (const pr of portRows) {
    if (pr.covered) {
      coveredPortCount += 1;
    } else {
      findings.push({
        severity: "warning",
        code: "UNCOVERED_PORT_DESTINATION",
        targetId: pr.portId,
        message: `Port '${pr.portId}' (${pr.venue}) has zero quests referencing it.`,
      });
    }
  }

  // 4-Pillar gameplay activity coverage
  const missingPillars: QuestActivityPillar[] = [];
  let coveredPillarCount = 0;
  for (const pillar of QUEST_ACTIVITY_PILLAR_ORDER) {
    if (pillarCounts[pillar] > 0) {
      coveredPillarCount += 1;
    } else {
      missingPillars.push(pillar);
      if (entries.length > 0) {
        findings.push({
          severity: "warning",
          code: "MISSING_ACTIVITY_PILLAR",
          targetId: pillar,
          message: `Activity pillar '${pillar}' has zero quest objectives across the suite.`,
        });
      }
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const score =
    entries.length === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 18 - warningCount * 6));
  const totalPortCount = portRows.length;
  const portCoveragePct = roundPctAwayQuest(coveredPortCount, totalPortCount);
  // The audit sees no other pack. A giver needs no `quest` interface: the server adds it (quest/content.rs).
  const summary = `Open and staged packs only. Quest suite advice score ${score}% · ${sortedPacks.length} pack(s) · ${entries.length} quest(s) · ${coveredPortCount}/${totalPortCount} ports (${portCoveragePct}%) · ${coveredPillarCount}/4 pillars · depth ${maxChainDepth} · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Catalog Quest Suite & Port Coverage Report",
    "",
    "Open and staged packs only.",
    "",
    `- **Advice score:** ${score}% — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Suite:** ${sortedPacks.length} pack(s) · ${entries.length} quest(s) · ${crossPackEdgeCount} cross-pack edge(s) · max chain depth ${maxChainDepth}`,
    `- **Port Coverage:** ${coveredPortCount}/${totalPortCount} (${portCoveragePct}%)`,
    `- **Activity Pillars:** ${coveredPillarCount}/4 covered${missingPillars.length > 0 ? ` (missing: ${missingPillars.join(", ")})` : " (all covered)"}`,
  ];

  if (portRows.length > 0) {
    mdLines.push(
      "",
      "### Port Quest Coverage",
      "",
      "| Port | Venue | Quests | Givers | Status |",
      "| :--- | :--- | :---: | :---: | :---: |",
    );
    for (const pr of portRows) {
      mdLines.push(
        `| \`${pr.portId}\` | ${pr.venue.replace(/\|/g, "/")} | ${pr.questCount} | ${pr.giverCount} | ${pr.covered ? "Covered" : "Uncovered"} |`,
      );
    }
  }

  if (giverRows.length > 0) {
    mdLines.push(
      "",
      "### Global Quest Giver Workload",
      "",
      "| Giver | Name | Quests | Packs | Status |",
      "| :--- | :--- | :---: | :---: | :---: |",
    );
    for (const gr of giverRows) {
      mdLines.push(
        `| \`${gr.npcId}\` | ${gr.name.replace(/\|/g, "/")} | ${gr.questCount}/${QUEST_BOUNDS.maxQuestsPerNpc} | ${gr.packCount} | ${gr.overCap ? "Over Cap" : "OK"} |`,
      );
    }
  }

  if (findings.length > 0) {
    mdLines.push("", "### Findings", "");
    for (const f of findings) {
      mdLines.push(`- **[${f.severity.toUpperCase()} / ${f.code}]** ${f.message}`);
    }
  }

  return {
    packCount: sortedPacks.length,
    totalQuests: entries.length,
    totalPortCount,
    coveredPortCount,
    portCoveragePct,
    coveredPillarCount,
    missingPillars,
    crossPackEdgeCount,
    maxChainDepth,
    overCapGiverCount,
    errorCount,
    warningCount,
    score,
    portRows,
    giverRows,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
