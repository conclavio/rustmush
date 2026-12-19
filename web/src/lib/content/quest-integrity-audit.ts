// Pure DOM-free Quest Pack Integrity Auditor, Choice-Group Branch Validator,
// Observation Detail & Trade Commodity Link Checker, and Auto-Repair Helper
// (Content Studio PR 37).
import type { CatalogData } from "./store";
import {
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
