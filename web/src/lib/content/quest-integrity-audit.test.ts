import { describe, expect, it } from "vitest";
import { emptyCatalog } from "./store";
import type { QuestEditorModel } from "./quest-editor";
import {
  auditQuestPack,
  repairQuestBrokenRooms,
} from "./quest-integrity-audit";

function makeQuest(overrides: Partial<QuestEditorModel> = {}): QuestEditorModel {
  return {
    entryId: "quest.delivery_1",
    npc: "npc.oduya",
    npcPack: "neighborhood.ceres_freeport",
    prerequisiteKind: "open",
    prerequisiteQuest: "",
    choiceGroup: "branch_a",
    choicePath: "trade",
    title: "Ceres Fittings Run",
    destination: "ceres",
    introduction: "Deliver fittings to Ceres.",
    completion: "Fittings logged.",
    checkpoints: [
      {
        id: "step_1",
        title: "Inspect board",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.deleted_hall",
        detail: "missing_detail",
        instructions: "Check the hull board.",
        objective: {
          kind: "trade",
          origin: "stickney",
          destination: "ceres",
          commodity: "unobtanium",
          quantity: 1,
          npcPack: "neighborhood.ceres_freeport",
          npc: "npc.akintola",
          mode: "scan",
        },
      },
    ],
    ...overrides,
  };
}

describe("quest-integrity-audit", () => {
  it("flags broken rooms, unknown trade goods, single-branch choice groups, and repairs broken rooms", () => {
    const cat = emptyCatalog();
    cat.stations.push({
      pack_id: "neighborhood.ceres_freeport",
      version: 4,
      latched_version: 4,
      rooms: [
        {
          id: "room.c05_registry",
          name: "Registry Desk",
          zone: "public",
          tags: [],
          details: ["hull registry board"],
        },
      ],
    });
    cat.npcs.push({
      pack_id: "tacsim.cast.ceres_freeport",
      entry_id: "npc.oduya",
      name: "Oduya",
      room_pack: "neighborhood.ceres_freeport",
      room: "room.c05_registry",
      tier: "major",
      role: "station",
      interfaces: ["quest"],
      command_refs: ["+quest"],
      tags: [],
      quest_count: 1,
      code_bound: false,
      code_bindings: [],
      latched: true,
    });
    cat.goods.push({
      id: "metals",
      label: "Metals",
      family: "bulk",
      class: "refined",
      ledger_unit: "t",
      quote_unit: "t",
      stowage: "stow.bulk",
      measures: { "si.mass_kg": 1000 },
      reference_major: 200,
    });

    const quest = makeQuest();
    const rep = auditQuestPack([quest], cat);
    expect(rep.findings.some((f) => f.code === "BROKEN_CHECKPOINT_ROOM")).toBe(true);
    expect(rep.findings.some((f) => f.code === "UNKNOWN_TRADE_COMMODITY")).toBe(true);
    expect(rep.findings.some((f) => f.code === "SINGLE_BRANCH_CHOICE_GROUP")).toBe(true);

    const { updated, fixedCount } = repairQuestBrokenRooms(quest, cat);
    expect(fixedCount).toBe(1);
    expect(updated.checkpoints[0]?.roomEntry).toBe("room.c05_registry");
  });
});
