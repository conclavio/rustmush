// Pure DOM-free Quest Pack Integrity Auditor, Choice-Group Branch Validator,
// Observation Detail & Trade Commodity Link Checker, and Auto-Repair Helper
// (Content Studio PR 37).
import type { JsonValue } from "../proto";
import type { CatalogData } from "./store";
import {
  applyQuestModelToDoc,
  extractQuestModels,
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
    if (q.prerequisiteKind === "completed") {
      const pre = q.prerequisiteQuest.trim();
      if (!pre) {
        findings.push({
          severity: "error",
          code: "EMPTY_PREREQUISITE_QUEST",
          questId: q.entryId,
          message: `Quest '${q.title}' has prerequisite kind 'completed' with no target quest.`,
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
          } else if (localTarget && localQuestIds.has(localTarget)) {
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
      } else if (!giver.interfaces.includes("quest")) {
        findings.push({
          severity: "warning",
          code: "GIVER_MISSING_QUEST_INTERFACE",
          questId: q.entryId,
          message: `Quest giver '${giver.name}' does not list the 'quest' interface.`,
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
            !room.details.includes(cp.detail.trim())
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

export function repairQuestBrokenRooms(
  quest: QuestEditorModel,
  catalog: CatalogData | null,
): { updated: QuestEditorModel; fixedCount: number } {
  if (!catalog || catalog.stations.length === 0) {
    return { updated: quest, fixedCount: 0 };
  }
  const stationByPack = new Map(catalog.stations.map((s) => [s.pack_id, s]));
  let fixedCount = 0;

  const checkpoints = quest.checkpoints.map((cp) => {
    const st = stationByPack.get(cp.roomPack);
    if (!st || st.rooms.length === 0) return cp;
    const roomNorm =
      cp.roomPack && cp.roomEntry.startsWith(`${cp.roomPack}.`)
        ? cp.roomEntry.slice(cp.roomPack.length + 1)
        : cp.roomEntry;
    if (st.rooms.some((r) => r.id === cp.roomEntry || r.id === roomNorm)) return cp;
    const fallback = st.rooms[0];
    if (!fallback) return cp;
    fixedCount += 1;
    return {
      ...cp,
      roomEntry: fallback.id,
    };
  });

  return {
    updated: { ...quest, checkpoints },
    fixedCount,
  };
}

/**
 * One-click quest structural healer: rebinds broken checkpoint rooms,
 * deduplicates checkpoint IDs, repairs missing observation details from room
 * catalog, clamps non-positive quantities, clears self-prerequisite cycles, and
 * clears orphan turn_in_destination values.
 */
export function repairQuestIntegrity(
  quest: QuestEditorModel,
  catalog: CatalogData | null,
  packId = "",
): { updated: QuestEditorModel; fixedCount: number } {
  const stationByPack = new Map((catalog?.stations ?? []).map((s) => [s.pack_id, s]));
  const normalizedPackId = packId.trim();
  let fixedCount = 0;
  let prerequisiteKind = quest.prerequisiteKind;
  let prerequisiteQuest = quest.prerequisiteQuest;
  let turnInDestination = quest.turnInDestination;

  if (prerequisiteKind === "completed") {
    const pre = prerequisiteQuest.trim();
    const slashIdx = pre.indexOf("/");
    const prePack = slashIdx >= 0 ? pre.slice(0, slashIdx) : "";
    const preEntry = slashIdx >= 0 ? pre.slice(slashIdx + 1) : pre;
    const isSelfCycle =
      preEntry === quest.entryId && (slashIdx < 0 || !normalizedPackId || prePack === normalizedPackId);
    if (!pre || isSelfCycle) {
      prerequisiteKind = "open";
      prerequisiteQuest = "";
      fixedCount += 1;
    }
  }
  if (quest.choiceGroup.trim() && prerequisiteKind === "paid_passage") {
    prerequisiteKind = "open";
    fixedCount += 1;
  }
  if (turnInDestination?.trim() && !quest.turnInNpc?.trim()) {
    turnInDestination = "";
    fixedCount += 1;
  }

  const usedIds = new Set<string>();
  const checkpoints = quest.checkpoints.slice(0, QUEST_BOUNDS.maxCheckpoints).map((cp, idx) => {
    let nextCp = { ...cp, objective: { ...cp.objective } };

    // Deduplicate or fill blank checkpoint IDs
    const baseId = nextCp.id.trim() || `step_${idx + 1}`;
    let uniqueId = baseId;
    let suffix = 2;
    while (usedIds.has(uniqueId)) {
      uniqueId = `${baseId}_${suffix++}`;
    }
    if (uniqueId !== nextCp.id) {
      nextCp.id = uniqueId;
      fixedCount += 1;
    }
    usedIds.add(uniqueId);

    // Rebind broken checkpoint room & repair observation detail
    const st = stationByPack.get(nextCp.roomPack);
    if (st && st.rooms.length > 0) {
      const roomNorm =
        nextCp.roomPack && nextCp.roomEntry.startsWith(`${nextCp.roomPack}.`)
          ? nextCp.roomEntry.slice(nextCp.roomPack.length + 1)
          : nextCp.roomEntry;
      let room = st.rooms.find((r) => r.id === nextCp.roomEntry || r.id === roomNorm);
      if (!room) {
        room = st.rooms[0]!;
        nextCp.roomEntry = room.id;
        fixedCount += 1;
      }
      if (
        nextCp.objective.kind === "observation" &&
        room.details.length > 0 &&
        (!nextCp.detail.trim() || !room.details.includes(nextCp.detail.trim()))
      ) {
        nextCp.detail = room.details[0]!;
        fixedCount += 1;
      }
    }

    // Clamp <= 0 commodity quantity
    if (
      (nextCp.objective.kind === "trade" ||
        nextCp.objective.kind === "market_purchase" ||
        nextCp.objective.kind === "market_sale" ||
        nextCp.objective.kind === "surface_mine") &&
      nextCp.objective.quantity <= 0
    ) {
      nextCp.objective.quantity = 1;
      fixedCount += 1;
    }

    // Separate identical origin and destination on trade / paid_passage
    if (
      (nextCp.objective.kind === "trade" || nextCp.objective.kind === "paid_passage") &&
      nextCp.objective.origin.trim() &&
      nextCp.objective.origin.trim() === nextCp.objective.destination.trim()
    ) {
      nextCp.objective.destination =
        nextCp.objective.origin.trim() === "ceres" ? "stickney" : "ceres";
      fixedCount += 1;
    }

    // Normalize invalid or whitespace-padded survey mode
    if (nextCp.objective.kind === "survey") {
      const trimmedMode = (nextCp.objective.mode ?? "").trim();
      const normalizedMode: "scan" | "sound" = trimmedMode === "sound" ? "sound" : "scan";
      if (nextCp.objective.mode !== normalizedMode) {
        nextCp.objective.mode = normalizedMode;
        fixedCount += 1;
      }
    }

    return nextCp;
  });

  if (quest.checkpoints.length > QUEST_BOUNDS.maxCheckpoints) {
    fixedCount += quest.checkpoints.length - QUEST_BOUNDS.maxCheckpoints;
  }

  return {
    updated: {
      ...quest,
      prerequisiteKind,
      prerequisiteQuest,
      turnInDestination,
      checkpoints,
    },
    fixedCount,
  };
}

export type QuestCampaignReadinessGrade = "A" | "B" | "C" | "D" | "F";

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
  campaignReadinessGrade: QuestCampaignReadinessGrade;
  needsHealing: boolean;
}

export interface QuestPackHealResult {
  doc: JsonValue;
  healed: boolean;
  questsTouched: number;
  structuralFixes: number;
  refsRepaired: number;
  proseClamped: number;
  prereqsRepaired: number;
  cyclesBroken: number;
  giversRebalanced: number;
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

function truncateQuestUtf8(text: string, maxBytes: number): { text: string; truncated: boolean } {
  if (!text || utf8ByteLength(text) <= maxBytes) return { text, truncated: false };
  const enc = new TextEncoder();
  let out = "";
  let used = 0;
  for (const ch of text) {
    const b = enc.encode(ch).length;
    if (used + b > maxBytes) break;
    out += ch;
    used += b;
  }
  return { text: out, truncated: true };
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
    if (q.prerequisiteKind === "open") rootQuestCount++;
    else if (q.prerequisiteKind === "completed") chainedQuestCount++;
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
  let hasMissingObsDetail = false;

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
    if (f.code === "MISSING_OBSERVATION_DETAIL") hasMissingObsDetail = true;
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
  const campaignReadinessGrade: QuestCampaignReadinessGrade =
    campaignReadinessScore >= 90
      ? "A"
      : campaignReadinessScore >= 75
        ? "B"
        : campaignReadinessScore >= 60
          ? "C"
          : campaignReadinessScore >= 40
            ? "D"
            : "F";

  const needsHealing = audit.errorCount > 0 || hasMissingObsDetail;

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
    campaignReadinessGrade,
    needsHealing,
  };
}

/**
 * 1-click idempotent Pack-Wide Quest Integrity & Prerequisite Cycle Auto-Healer:
 * heals per-quest structural issues, rebinds broken catalog NPC/commodity/refit refs,
 * clamps over-budget UTF-8 prose fields, qualifies bare prerequisites, prunes missing
 * intra-pack prerequisites, breaks multi-hop prerequisite cycles deterministically, and
 * rebalances over-cap quest givers across available catalog NPCs.
 */
export function healQuestPackIntegrity(
  doc: JsonValue,
  catalog: CatalogData | null,
  packId = "",
): QuestPackHealResult {
  const rootObj =
    doc && typeof doc === "object" && !Array.isArray(doc)
      ? (doc as Record<string, unknown>)
      : null;
  const manifestObj =
    rootObj?.manifest && typeof rootObj.manifest === "object" && !Array.isArray(rootObj.manifest)
      ? (rootObj.manifest as Record<string, unknown>)
      : null;
  const resolvedPackId =
    packId.trim() || (typeof manifestObj?.id === "string" ? manifestObj.id.trim() : "");

  const working: QuestEditorModel[] = extractQuestModels(doc)
    .map((q) => ({
      ...q,
      checkpoints: q.checkpoints.map((cp) => ({ ...cp, objective: { ...cp.objective } })),
    }))
    .sort((a, b) => compareOrdinalQuest(a.entryId, b.entryId));

  const before = analyzeQuestPackCampaignReadiness(working, catalog, resolvedPackId);
  if (!before.needsHealing || working.length === 0) {
    return {
      doc,
      healed: false,
      questsTouched: 0,
      structuralFixes: 0,
      refsRepaired: 0,
      proseClamped: 0,
      prereqsRepaired: 0,
      cyclesBroken: 0,
      giversRebalanced: 0,
      totalFixes: 0,
      scoreBefore: before.campaignReadinessScore,
      scoreAfter: before.campaignReadinessScore,
      summary: "Quest pack prerequisite graph and catalog links are already healthy.",
    };
  }

  const npcList = catalog?.npcs ?? [];
  const npcByEntry = new Map(npcList.map((n) => [n.entry_id, n]));
  const defaultGiver = npcList.find((n) => n.interfaces.includes("quest")) ?? npcList[0] ?? null;
  const defaultNpcId = npcList[0]?.entry_id ?? "";

  const goodsList = catalog?.goods ?? [];
  const goodIds = new Set(goodsList.map((g) => g.id));
  const defaultGoodId = goodIds.has("metals") ? "metals" : (goodsList[0]?.id ?? "");

  const unitsList = catalog?.units ?? [];
  const unitIds = new Set(unitsList.map((u) => u.unit_id));
  const defaultRefitUnit =
    unitsList.find((u) => u.is_ship)?.unit_id ?? unitsList[0]?.unit_id ?? "";

  const defaultStation = catalog?.stations[0] ?? null;
  const defaultRoomPack = defaultStation?.pack_id ?? "neighborhood.ceres_freeport";
  const defaultRoomEntry = defaultStation?.rooms[0]?.id ?? "room.c05_registry";

  const dirtyIds = new Set<string>();
  let structuralFixes = 0;
  let refsRepaired = 0;
  let proseClamped = 0;
  let prereqsRepaired = 0;
  let cyclesBroken = 0;
  let giversRebalanced = 0;

  // Step 1: Per-quest structural, catalog ref, and UTF-8 prose repair
  for (let i = 0; i < working.length; i++) {
    let q = working[i]!;
    const rep = repairQuestIntegrity(q, catalog, resolvedPackId);
    if (rep.fixedCount > 0) {
      q = rep.updated;
      structuralFixes += rep.fixedCount;
      dirtyIds.add(q.entryId);
    }

    if (!q.title.trim()) {
      q.title = q.entryId;
      structuralFixes++;
      dirtyIds.add(q.entryId);
    }

    if (q.checkpoints.length === 0) {
      q.checkpoints = [
        {
          id: "step_1",
          title: "Report in",
          roomPack: defaultRoomPack,
          roomEntry: defaultRoomEntry,
          detail: "",
          instructions: "Check in at the station desk.",
          objective: {
            kind: "contact",
            origin: "ceres",
            destination: "stickney",
            commodity: defaultGoodId || "metals",
            quantity: 1,
            npcPack: defaultRoomPack,
            npc: defaultNpcId || q.npc || "npc.oduya",
            mode: "scan",
          },
        },
      ];
      structuralFixes++;
      dirtyIds.add(q.entryId);
    }

    // Catalog refs
    if (npcByEntry.size > 0) {
      if (!npcByEntry.has(q.npc) && defaultGiver) {
        q.npc = defaultGiver.entry_id;
        refsRepaired++;
        dirtyIds.add(q.entryId);
      }
      if (q.turnInNpc?.trim() && !npcByEntry.has(q.turnInNpc.trim())) {
        q.turnInNpc = "";
        q.turnInDestination = "";
        refsRepaired++;
        dirtyIds.add(q.entryId);
      }
    }

    for (const cp of q.checkpoints) {
      const k = cp.objective.kind;
      if (
        (k === "contact" || k === "passenger" || k === "paid_passage") &&
        npcByEntry.size > 0 &&
        !npcByEntry.has(cp.objective.npc) &&
        defaultNpcId
      ) {
        cp.objective.npc = defaultNpcId;
        refsRepaired++;
        dirtyIds.add(q.entryId);
      }
      if (
        (k === "trade" || k === "market_purchase" || k === "market_sale" || k === "surface_mine") &&
        goodIds.size > 0 &&
        !goodIds.has(cp.objective.commodity) &&
        defaultGoodId
      ) {
        cp.objective.commodity = defaultGoodId;
        refsRepaired++;
        dirtyIds.add(q.entryId);
      }
      if (
        k === "ship_refit" &&
        unitIds.size > 0 &&
        (!cp.objective.unit?.trim() || !unitIds.has(cp.objective.unit.trim())) &&
        defaultRefitUnit
      ) {
        cp.objective.unit = defaultRefitUnit;
        refsRepaired++;
        dirtyIds.add(q.entryId);
      }
      const trInst = truncateQuestUtf8(cp.instructions, QUEST_BOUNDS.maxInstructionsBytes);
      if (trInst.truncated) {
        cp.instructions = trInst.text;
        proseClamped++;
        dirtyIds.add(q.entryId);
      }
    }

    const trTitle = truncateQuestUtf8(q.title, QUEST_BOUNDS.maxTitleBytes);
    if (trTitle.truncated) {
      q.title = trTitle.text;
      proseClamped++;
      dirtyIds.add(q.entryId);
    }
    const trIntro = truncateQuestUtf8(q.introduction, QUEST_BOUNDS.maxIntroductionBytes);
    if (trIntro.truncated) {
      q.introduction = trIntro.text;
      proseClamped++;
      dirtyIds.add(q.entryId);
    }
    const trComp = truncateQuestUtf8(q.completion, QUEST_BOUNDS.maxCompletionBytes);
    if (trComp.truncated) {
      q.completion = trComp.text;
      proseClamped++;
      dirtyIds.add(q.entryId);
    }
    if (q.rewardSummary) {
      const trRew = truncateQuestUtf8(q.rewardSummary, QUEST_BOUNDS.maxRewardSummaryBytes);
      if (trRew.truncated) {
        q.rewardSummary = trRew.text;
        proseClamped++;
        dirtyIds.add(q.entryId);
      }
    }

    working[i] = q;
  }

  // Step 2a: Qualify bare prerequisites & clear missing intra-pack prerequisites
  const localQuestIds = new Set(working.map((q) => q.entryId));
  for (const q of working) {
    if (q.prerequisiteKind !== "completed") continue;
    const pre = q.prerequisiteQuest.trim();
    const slashIdx = pre.indexOf("/");
    if (slashIdx < 0) {
      if (localQuestIds.has(pre) && pre !== q.entryId && resolvedPackId) {
        q.prerequisiteQuest = `${resolvedPackId}/${pre}`;
        prereqsRepaired++;
        dirtyIds.add(q.entryId);
      } else {
        q.prerequisiteKind = "open";
        q.prerequisiteQuest = "";
        prereqsRepaired++;
        dirtyIds.add(q.entryId);
      }
    } else {
      const prePack = pre.slice(0, slashIdx).trim();
      const preEntry = pre.slice(slashIdx + 1).trim();
      const isMissingIntra =
        !prePack ||
        !preEntry ||
        (resolvedPackId && prePack === resolvedPackId && !localQuestIds.has(preEntry));
      if (isMissingIntra) {
        q.prerequisiteKind = "open";
        q.prerequisiteQuest = "";
        prereqsRepaired++;
        dirtyIds.add(q.entryId);
      }
    }
  }

  // Step 2b: Deterministic multi-hop prerequisite cycle breaking
  for (let guard = 0; guard < working.length + 1; guard++) {
    const parentMap = new Map<string, string>();
    for (const q of working) {
      if (q.prerequisiteKind !== "completed") continue;
      const pre = q.prerequisiteQuest.trim();
      const slashIdx = pre.indexOf("/");
      const prePack = slashIdx >= 0 ? pre.slice(0, slashIdx) : "";
      const preEntry = slashIdx >= 0 ? pre.slice(slashIdx + 1) : pre;
      let localTarget = "";
      if (slashIdx < 0) localTarget = pre;
      else if (resolvedPackId && prePack === resolvedPackId) localTarget = preEntry;
      else if (!resolvedPackId && localQuestIds.has(preEntry)) localTarget = preEntry;
      if (localTarget && localQuestIds.has(localTarget)) {
        parentMap.set(q.entryId, localTarget);
      }
    }

    let victimId = "";
    for (const q of working) {
      if (!parentMap.has(q.entryId)) continue;
      const pathIndex = new Map<string, number>();
      const path: string[] = [];
      let cur: string | undefined = q.entryId;
      while (cur && !pathIndex.has(cur)) {
        pathIndex.set(cur, path.length);
        path.push(cur);
        cur = parentMap.get(cur);
      }
      if (cur && pathIndex.has(cur)) {
        const members = path.slice(pathIndex.get(cur)!);
        if (members.length >= 2) {
          members.sort(compareOrdinalQuest);
          victimId = members[members.length - 1]!;
          break;
        }
      }
    }
    if (!victimId) break;
    const victim = working.find((q) => q.entryId === victimId);
    if (!victim) break;
    victim.prerequisiteKind = "open";
    victim.prerequisiteQuest = "";
    cyclesBroken++;
    dirtyIds.add(victim.entryId);
  }

  // Step 3: Rebalance over-cap quest givers across available catalog NPCs
  if (npcList.length > 1) {
    const counts = new Map<string, number>();
    for (const q of working) counts.set(q.npc, (counts.get(q.npc) ?? 0) + 1);
    const questNpcs = npcList.filter((n) => n.interfaces.includes("quest"));
    const pool = (questNpcs.length >= 2 ? questNpcs : npcList)
      .map((n) => n.entry_id)
      .sort(compareOrdinalQuest);
    for (const q of working) {
      if ((counts.get(q.npc) ?? 0) <= QUEST_BOUNDS.maxQuestsPerNpc) continue;
      let bestCand = "";
      let bestCount: number = QUEST_BOUNDS.maxQuestsPerNpc;
      for (const cand of pool) {
        const c = counts.get(cand) ?? 0;
        if (c < bestCount) {
          bestCount = c;
          bestCand = cand;
        }
      }
      if (bestCand && bestCand !== q.npc) {
        counts.set(q.npc, (counts.get(q.npc) ?? 1) - 1);
        counts.set(bestCand, (counts.get(bestCand) ?? 0) + 1);
        q.npc = bestCand;
        giversRebalanced++;
        dirtyIds.add(q.entryId);
      }
    }
  }

  let nextDoc = doc;
  for (const q of working) {
    if (dirtyIds.has(q.entryId)) {
      nextDoc = applyQuestModelToDoc(nextDoc, q);
    }
  }

  const totalFixes =
    structuralFixes +
    refsRepaired +
    proseClamped +
    prereqsRepaired +
    cyclesBroken +
    giversRebalanced;
  const healed = totalFixes > 0;
  const after = healed
    ? analyzeQuestPackCampaignReadiness(working, catalog, resolvedPackId)
    : before;
  const summary = healed
    ? `Healed quest pack across ${dirtyIds.size} quest(s) (${totalFixes} fix(es): cycles -${cyclesBroken}, prereqs ${prereqsRepaired}, refs ${refsRepaired}, struct ${structuralFixes}, prose ${proseClamped}; score ${before.campaignReadinessScore}% -> ${after.campaignReadinessScore}%).`
    : "Quest pack prerequisite graph and catalog links are already healthy.";

  return {
    doc: healed ? nextDoc : doc,
    healed,
    questsTouched: dirtyIds.size,
    structuralFixes,
    refsRepaired,
    proseClamped,
    prereqsRepaired,
    cyclesBroken,
    giversRebalanced,
    totalFixes,
    scoreBefore: before.campaignReadinessScore,
    scoreAfter: after.campaignReadinessScore,
    summary,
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

export type QuestSuiteCoverageGrade = "A" | "B" | "C" | "D" | "F";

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
  grade: QuestSuiteCoverageGrade;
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
  if (kind === "surface_mine" || kind === "ship_refit") {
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
      } else if (kind === "market_purchase" || kind === "market_sale") {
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
    if (q.prerequisiteKind !== "completed") continue;
    const pre = (q.prerequisiteQuest ?? "").trim();
    if (!pre) continue;
    const slashIdx = pre.indexOf("/");
    const prePack = slashIdx >= 0 ? pre.slice(0, slashIdx).trim() : e.packId;
    const preEntry = slashIdx >= 0 ? pre.slice(slashIdx + 1).trim() : pre;
    const targetKey = prePack ? `${prePack}/${preEntry}` : preEntry;
    if (allQualifiedIds.has(targetKey)) {
      parentMap.set(e.qualifiedId, targetKey);
      if (prePack !== e.packId) {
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
  const grade: QuestSuiteCoverageGrade =
    score >= 90 ? "A" : score >= 80 ? "B" : score >= 70 ? "C" : score >= 60 ? "D" : "F";
  const totalPortCount = portRows.length;
  const portCoveragePct = roundPctAwayQuest(coveredPortCount, totalPortCount);
  const summary = `Quest Suite Grade ${grade} (${score}%) · ${sortedPacks.length} pack(s) · ${entries.length} quest(s) · ${coveredPortCount}/${totalPortCount} ports (${portCoveragePct}%) · ${coveredPillarCount}/4 pillars · depth ${maxChainDepth} · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Catalog Quest Suite & Port Coverage Report",
    "",
    `- **Score:** Grade ${grade} (${score}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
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
    grade,
    portRows,
    giverRows,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
