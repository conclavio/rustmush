import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { emptyCatalog } from "./store";
import { extractQuestModels, type QuestEditorModel } from "./quest-editor";
import {
  analyzeQuestPackCampaignReadiness,
  auditCatalogQuestCoverage,
  auditQuestPack,
  foldDetailKeyword,
  healQuestPackIntegrity,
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
  it("flags broken rooms, unknown trade goods, and single-branch choice groups", () => {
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
  });

  it("enforces canonical Rust engine quest bounds, catches structural errors, and mends only those with one right answer", () => {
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

    const healed = repairQuestIntegrity(broken, "tacsim.quests.test", new Set([broken.entryId]));
    expect(healed.fixedCount).toBe(2);
    expect(healed.updated).toEqual({
      ...broken,
      turnInDestination: "",
      checkpoints: broken.checkpoints.map((cp, i) => (i === 1 ? { ...cp, id: "dup_step_2" } : cp)),
    });
  });

  it("detects multi-hop prerequisite cycles, missing intra-pack prereqs, paid_passage choice conflicts, and invalid survey modes, and guesses at none", () => {
    const qA = makeQuest({
      entryId: "quest.alpha",
      title: "Alpha",
      choiceGroup: "",
      prerequisiteKind: "completed",
      prerequisiteQuest: "tacsim.quests.chain/quest.beta",
      checkpoints: [
        {
          id: "s1",
          title: "Survey",
          roomPack: "neighborhood.ceres_freeport",
          roomEntry: "room.c05_registry",
          detail: "",
          instructions: "Survey target.",
          objective: {
            kind: "survey",
            origin: "ceres",
            destination: "stickney",
            commodity: "metals",
            quantity: 1,
            npcPack: "neighborhood.ceres_freeport",
            npc: "npc.oduya",
            mode: "invalid_mode" as "scan" | "sound",
          },
        },
      ],
    });
    const qB = makeQuest({
      entryId: "quest.beta",
      title: "Beta",
      choiceGroup: "grp_bad",
      choicePath: "a",
      prerequisiteKind: "completed",
      prerequisiteQuest: "tacsim.quests.chain/quest.alpha",
      checkpoints: [
        {
          id: "s1",
          title: "Trade",
          roomPack: "neighborhood.ceres_freeport",
          roomEntry: "room.c05_registry",
          detail: "",
          instructions: "Deliver metals.",
          objective: {
            kind: "trade",
            origin: "ceres",
            destination: "ceres",
            commodity: "metals",
            quantity: 2,
            npcPack: "neighborhood.ceres_freeport",
            npc: "npc.oduya",
            mode: "scan",
          },
        },
      ],
    });
    const qC = makeQuest({
      entryId: "quest.gamma",
      title: "Gamma",
      choiceGroup: "grp_bad",
      choicePath: "b",
      prerequisiteKind: "paid_passage",
      prerequisiteQuest: "",
      checkpoints: qA.checkpoints,
    });
    const qMissing = makeQuest({
      entryId: "quest.orphan_pre",
      title: "Orphan",
      choiceGroup: "",
      prerequisiteKind: "completed",
      prerequisiteQuest: "tacsim.quests.chain/quest.nonexistent",
      checkpoints: qA.checkpoints,
    });

    const rep = auditQuestPack([qA, qB, qC, qMissing], null, "tacsim.quests.chain");
    expect(rep.findings.some((f) => f.code === "PREREQUISITE_CYCLE" && f.questId === "quest.alpha")).toBe(true);
    expect(rep.findings.some((f) => f.code === "PREREQUISITE_CYCLE" && f.questId === "quest.beta")).toBe(true);
    expect(rep.findings.some((f) => f.code === "MISSING_PREREQUISITE_QUEST" && f.questId === "quest.orphan_pre")).toBe(true);
    expect(rep.findings.some((f) => f.code === "CHOICE_WITH_PAID_PASSAGE" && f.questId === "quest.gamma")).toBe(true);
    expect(rep.findings.some((f) => f.code === "INVALID_SURVEY_MODE" && f.questId === "quest.alpha")).toBe(true);
    expect(rep.findings.some((f) => f.code === "SAME_ORIGIN_DEST" && f.questId === "quest.beta")).toBe(true);

    const ids = new Set([qA, qB, qC, qMissing].map((q) => q.entryId));
    for (const quest of [qA, qB, qC, qMissing]) {
      expect(repairQuestIntegrity(quest, "tacsim.quests.chain", ids).fixedCount).toBe(0);
    }
  });

  it("avoids false cross-pack cycles and accepts pack-prefixed room refs", () => {
    const cat = emptyCatalog();
    cat.stations.push({
      pack_id: "neighborhood.ceres_freeport",
      version: 4,
      latched_version: 4,
      rooms: [{ id: "room.c05_registry", name: "Registry Desk", zone: "public", tags: [], details: [] }],
    });
    const crossA = makeQuest({
      entryId: "quest.intro",
      choiceGroup: "",
      prerequisiteKind: "completed",
      prerequisiteQuest: "tacsim.quests.other_pack/quest.intro",
      checkpoints: [
        {
          id: "s1",
          title: "Survey",
          roomPack: "neighborhood.ceres_freeport",
          roomEntry: "neighborhood.ceres_freeport.room.c05_registry",
          detail: "",
          instructions: "Sound scan.",
          objective: {
            kind: "survey",
            origin: "ceres",
            destination: "stickney",
            commodity: "",
            quantity: 1,
            npcPack: "neighborhood.ceres_freeport",
            npc: "npc.oduya",
            mode: "sound",
          },
        },
      ],
    });
    const crossB = makeQuest({
      entryId: "quest.second",
      choiceGroup: "",
      prerequisiteKind: "completed",
      prerequisiteQuest: "tacsim.quests.other_pack/quest.second",
      checkpoints: crossA.checkpoints,
    });
    const rep = auditQuestPack([crossA, crossB], cat, "tacsim.quests.this_pack");
    expect(rep.findings.some((f) => f.code === "SELF_PREREQUISITE_CYCLE")).toBe(false);
    expect(rep.findings.some((f) => f.code === "PREREQUISITE_CYCLE")).toBe(false);
    expect(rep.findings.some((f) => f.code === "BROKEN_CHECKPOINT_ROOM")).toBe(false);

    const healed = repairQuestIntegrity(crossA, "tacsim.quests.this_pack", new Set(["quest.intro"]));
    expect(healed.updated.prerequisiteKind).toBe("completed");
    expect(healed.updated.checkpoints[0]?.roomEntry).toBe("neighborhood.ceres_freeport.room.c05_registry");
  });

  it("finds a room detail that is written with a space, as the game does (B-193)", () => {
    expect(foldDetailKeyword("  Hull   Registry Board ")).toBe("hull_registry_board");
    const cat = emptyCatalog();
    cat.stations.push({
      pack_id: "neighborhood.ceres_freeport",
      version: 4,
      latched_version: 4,
      rooms: [
        { id: "room.c05_registry", name: "Registry", zone: "public", tags: [], details: ["hull_registry_board"] },
      ],
    });
    const observe = (detail: string): QuestEditorModel => {
      const cp = makeQuest().checkpoints[0]!;
      const objective = { ...cp.objective, kind: "observation" as const };
      return makeQuest({ checkpoints: [{ ...cp, roomEntry: "room.c05_registry", detail, objective }] });
    };
    const codes = (detail: string) => auditQuestPack([observe(detail)], cat).findings.map((f) => f.code);
    expect(codes("Hull registry board")).not.toContain("MISSING_OBSERVATION_DETAIL");
    expect(codes("cargo scale")).toContain("MISSING_OBSERVATION_DETAIL");
  });

  it("mends a pack once, adds the pack id to a bare prerequisite, and leaves givers and prose alone", () => {
    const quest = (title: string, prerequisite: JsonValue): JsonValue => ({
      kind: "quest",
      def: {
        npc: "npc.gone",
        npc_pack: "neighborhood.ceres_freeport",
        prerequisite,
        title,
        destination: "ceres",
        introduction: "Go.",
        completion: "Done.",
        checkpoints: [],
      },
    });
    const doc: JsonValue = {
      manifest: { id: "tacsim.quests.pair", version: 1, kind: "campaign_seed" },
      entries: {
        "quest.first": quest("x".repeat(200), "open"),
        "quest.second": quest("Second", { completed: { quest: "quest.first" } }),
      },
    };
    const readiness = (d: JsonValue) =>
      analyzeQuestPackCampaignReadiness(extractQuestModels(d), null, "tacsim.quests.pair");
    expect(readiness(doc).needsHealing).toBe(true);

    const res = healQuestPackIntegrity(doc, null);
    expect([res.healed, res.questsTouched, res.totalFixes]).toEqual([true, 1, 1]);
    const [first, second] = extractQuestModels(res.doc);
    expect(first).toEqual(extractQuestModels(doc)[0]);
    expect(second?.prerequisiteQuest).toBe("tacsim.quests.pair/quest.first");
    expect(readiness(res.doc).needsHealing).toBe(false);
    expect(healQuestPackIntegrity(res.doc, null).doc).toBe(res.doc);
  });

  it("asks no 'quest' interface of a giver, and names what the suite score counts (B-404)", () => {
    const quests = extractQuestModels(
      JSON.parse(readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/quests/guided_onboarding.json"), "utf8")) as JsonValue,
    );
    const cat = emptyCatalog();
    cat.npcs = quests.map((q) => ({ entry_id: q.npc, name: q.npc, interfaces: [] })) as unknown as typeof cat.npcs;
    expect(auditQuestPack(quests, cat).findings.map((f) => f.code)).not.toContain("GIVER_MISSING_QUEST_INTERFACE");
    const suite = auditCatalogQuestCoverage([{ packId: "tacsim.quests.guided_onboarding", quests }], cat);
    expect(suite.summary.startsWith("Open and staged packs only. ")).toBe(true);
    expect(suite.markdownReport).toContain("Open and staged packs only.");
  });

  it("audits multi-pack catalog quest coverage, cross-pack cycles, global giver caps, and uncovered ports", () => {
    const cat = emptyCatalog();
    cat.ports.push(
      { id: "ceres", venue: "Ceres Freeport", location: "ceres", area: "neighborhood.ceres_freeport", rooms: {}, orgs: [], vendors: ["v.c"] },
      { id: "vesta", venue: "Vesta Crucible", location: "vesta", area: "neighborhood.vesta", rooms: {}, orgs: [], vendors: [] },
    );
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
      quest_count: 0,
      code_bound: false,
      code_bindings: [],
      latched: false,
    });

    const emptyRep = auditCatalogQuestCoverage([], cat);
    expect(emptyRep.score).toBe(0);
    expect(emptyRep.grade).toBe("F");
    expect(emptyRep.findings.some((f) => f.code === "EMPTY_QUEST_SUITE")).toBe(true);
    expect(emptyRep.portCoveragePct).toBe(0);

    const makeDoc = (packId: string, prefix: string, count: number): JsonValue => {
      const entries: Record<string, JsonValue> = {};
      for (let i = 0; i < count; i++) {
        entries[`quest.${prefix}_${i}`] = {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            prerequisite: "open",
            title: `${prefix} Job ${i}`,
            destination: "ceres",
            introduction: "Go.",
            completion: "Done.",
            checkpoints: [
              {
                id: "s1",
                title: "Step",
                room_pack: "neighborhood.ceres_freeport",
                room_entry: "room.c05_registry",
                instructions: "Check.",
                objective: { kind: i === 0 ? "trade" : "observation", origin: "ceres", destination: "ceres", commodity: "water", quantity: 1 },
              },
            ],
          },
        };
      }
      return { manifest: { id: packId, version: 1, kind: "campaign_seed" }, entries };
    };

    const rep = auditCatalogQuestCoverage(
      [
        { packId: "tacsim.quests.p1", quests: extractQuestModels(makeDoc("tacsim.quests.p1", "a", 5)) },
        { packId: "tacsim.quests.p2", quests: extractQuestModels(makeDoc("tacsim.quests.p2", "b", 4)) },
      ],
      cat,
    );
    expect(rep.overCapGiverCount).toBe(1);
    expect(rep.findings.some((f) => f.code === "GLOBAL_GIVER_OVER_CAP")).toBe(true);
    expect(rep.findings.some((f) => f.code === "UNCOVERED_PORT_DESTINATION" && f.targetId === "vesta")).toBe(true);
    expect(rep.missingPillars).toEqual(["field_industry", "survey"]);
    expect(rep.markdownReport).toContain("## Catalog Quest Suite & Port Coverage Report");
  });
});
