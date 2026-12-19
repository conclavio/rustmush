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
): QuestPackIntegrityReport {
  const findings: QuestIntegrityFinding[] = [];
  const giverCounts = new Map<string, number>();
  const choiceMap = new Map<string, { paths: string[]; questIds: string[] }>();

  const npcByEntry = new Map(
    (catalog?.npcs ?? []).map((n) => [n.entry_id, n]),
  );
  const stationByPack = new Map(
    (catalog?.stations ?? []).map((s) => [s.pack_id, s]),
  );
  const goodIds = new Set((catalog?.goods ?? []).map((g) => g.id));

  for (const q of quests) {
    giverCounts.set(q.npc, (giverCounts.get(q.npc) ?? 0) + 1);

    if (q.choiceGroup.trim()) {
      const grp = q.choiceGroup.trim();
      const rec = choiceMap.get(grp) ?? { paths: [], questIds: [] };
      rec.paths.push(q.choicePath.trim() || "(unnamed)");
      rec.questIds.push(q.entryId);
      choiceMap.set(grp, rec);
    }

    // UTF-8 byte budget checks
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
    }

    for (const cp of q.checkpoints) {
      if (utf8ByteLength(cp.instructions) > QUEST_BOUNDS.maxInstructionsBytes) {
        findings.push({
          severity: "error",
          code: "INSTRUCTIONS_TOO_LONG",
          questId: q.entryId,
          checkpointId: cp.id,
          message: `Checkpoint '${cp.id}' instructions exceed ${QUEST_BOUNDS.maxInstructionsBytes} bytes.`,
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
          const room = station.rooms.find((r) => r.id === cp.roomEntry);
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

      if (cp.objective.kind === "trade") {
        if (goodIds.size > 0 && !goodIds.has(cp.objective.commodity)) {
          findings.push({
            severity: "error",
            code: "UNKNOWN_TRADE_COMMODITY",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Trade objective references unknown commodity '${cp.objective.commodity}'.`,
          });
        }
        if (cp.objective.quantity <= 0) {
          findings.push({
            severity: "error",
            code: "INVALID_TRADE_QTY",
            questId: q.entryId,
            checkpointId: cp.id,
            message: `Trade objective on '${cp.id}' requires positive quantity.`,
          });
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
    const balanced = rec.questIds.length >= 2 && distinctPaths.size === rec.questIds.length;
    if (rec.questIds.length < 2) {
      findings.push({
        severity: "warning",
        code: "SINGLE_BRANCH_CHOICE_GROUP",
        questId: rec.questIds[0] ?? "",
        message: `Choice group '${group}' only has 1 branch; players need at least 2 mutually exclusive options.`,
      });
    } else if (distinctPaths.size < rec.questIds.length) {
      findings.push({
        severity: "error",
        code: "DUPLICATE_CHOICE_PATH",
        questId: rec.questIds[0] ?? "",
        message: `Choice group '${group}' contains duplicate choice_path labels.`,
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
    if (st.rooms.some((r) => r.id === cp.roomEntry)) return cp;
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
