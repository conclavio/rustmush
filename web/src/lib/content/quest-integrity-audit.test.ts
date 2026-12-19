import { describe, expect, it } from "vitest";
import { emptyCatalog } from "./store";
import type { QuestEditorModel } from "./quest-editor";
import {
  auditQuestPack,
  repairQuestBrokenRooms,
  repairQuestIntegrity,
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

  it("enforces canonical Rust engine quest bounds, catches structural errors, and heals them in one click", () => {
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
    cat.units.push({
      pack_id: "tacsim.pack.dray_p",
      repo_path: "units/dray_p.json",
      unit_id: "tacsim.unit.dray_p",
      label: "Dray-P",
      class: "hauler",
      is_ship: true,
      total_armor: 100,
      total_internals: 100,
      section_count: 1,
      weapon_count: 0,
      interior_room_count: 1,
      dry_mass_t: 240,
    });

    const broken = makeQuest({
      entryId: "quest.broken_full",
      prerequisiteKind: "completed",
      prerequisiteQuest: "tacsim.quests.test/quest.broken_full",
      turnInDestination: "stickney",
      turnInNpc: "",
      completion: "x".repeat(520), // exceeds canonical 512 B
      checkpoints: [
        {
          id: "dup_step",
          title: "Obs",
          roomPack: "neighborhood.ceres_freeport",
          roomEntry: "room.missing",
          detail: "",
          instructions: "a".repeat(700), // valid under canonical 1024 B!
          objective: {
            kind: "observation",
            origin: "ceres",
            destination: "ceres",
            commodity: "metals",
            quantity: 1,
            npcPack: "neighborhood.ceres_freeport",
            npc: "npc.oduya",
            mode: "scan",
          },
        },
        {
          id: "dup_step",
          title: "Refit",
          roomPack: "neighborhood.ceres_freeport",
          roomEntry: "room.c05_registry",
          detail: "",
          instructions: "Refit ship.",
          objective: {
            kind: "ship_refit",
            origin: "ceres",
            destination: "stickney",
            unit: "tacsim.unit.nonexistent",
            commodity: "metals",
            quantity: 1,
            npcPack: "neighborhood.ceres_freeport",
            npc: "npc.oduya",
            mode: "scan",
          },
        },
        {
          id: "mine_zero",
          title: "Mine",
          roomPack: "neighborhood.ceres_freeport",
          roomEntry: "room.c05_registry",
          detail: "",
          instructions: "Mine ore.",
          objective: {
            kind: "surface_mine",
            origin: "ceres",
            destination: "ceres",
            commodity: "carbon_ore",
            quantity: 0,
            npcPack: "neighborhood.ceres_freeport",
            npc: "npc.oduya",
            mode: "scan",
          },
        },
      ],
    });

    const rep = auditQuestPack([broken], cat);
    expect(rep.findings.some((f) => f.code === "INSTRUCTIONS_TOO_LONG")).toBe(false);
    expect(rep.findings.some((f) => f.code === "COMPLETION_TOO_LONG")).toBe(true);
    expect(rep.findings.some((f) => f.code === "SELF_PREREQUISITE_CYCLE")).toBe(true);
    expect(rep.findings.some((f) => f.code === "ORPHAN_TURN_IN_DEST")).toBe(true);
    expect(rep.findings.some((f) => f.code === "DUPLICATE_CHECKPOINT_ID")).toBe(true);
    expect(rep.findings.some((f) => f.code === "EMPTY_OBSERVATION_DETAIL")).toBe(true);
    expect(rep.findings.some((f) => f.code === "UNKNOWN_REFIT_UNIT")).toBe(true);
    expect(rep.findings.some((f) => f.code === "INVALID_TRADE_QTY")).toBe(true);

    const healed = repairQuestIntegrity(broken, cat);
    expect(healed.fixedCount).toBeGreaterThanOrEqual(6);
    expect(healed.updated.prerequisiteKind).toBe("open");
    expect(healed.updated.turnInDestination).toBe("");
    expect(healed.updated.checkpoints[0]?.roomEntry).toBe("room.c05_registry");
    expect(healed.updated.checkpoints[0]?.detail).toBe("hull registry board");
    expect(healed.updated.checkpoints[1]?.id).toBe("dup_step_2");
    expect(healed.updated.checkpoints[2]?.objective.quantity).toBe(1);
  });
});
