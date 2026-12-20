import { describe, expect, it } from "vitest";
import {
  auditQuestGiverWorkload,
  buildCheckpointFlow,
  buildNpcNetworkGraph,
  buildQuestDagLayout,
  computeNpcByteBudgets,
  rebalanceQuestGiverWorkload,
} from "./quest-npc-graph";
import { emptyCatalog } from "./store";
import type { QuestEditorModel } from "./quest-editor";
import type { LorePoolEditorModel, NpcEditorModel } from "./npc-editor";

function sampleQuest(
  entryId: string,
  overrides: Partial<QuestEditorModel> = {},
): QuestEditorModel {
  return {
    entryId,
    npc: "npc.oduya",
    npcPack: "neighborhood.ceres_freeport",
    prerequisiteKind: "open",
    prerequisiteQuest: "",
    choiceGroup: "",
    choicePath: "",
    title: entryId,
    destination: "ceres",
    introduction: "Intro",
    completion: "Done",
    checkpoints: [
      {
        id: "step_1",
        title: "Check Registry",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Go",
        objective: {
          kind: "coop_enrolment",
          origin: "",
          destination: "",
          commodity: "",
          quantity: 1,
          npcPack: "",
          npc: "",
          mode: "scan",
        },
      },
    ],
    ...overrides,
  };
}

function sampleNpc(
  entryId: string,
  overrides: Partial<NpcEditorModel> = {},
): NpcEditorModel {
  return {
    slug: entryId.replace(/^npc\./, ""),
    entryId,
    name: "Oduya",
    tier: "major",
    roomPack: "neighborhood.ceres_freeport",
    room: "room.c05_registry",
    enabled: true,
    cooldownS: null,
    dailyTokens: null,
    persona: "Steady registrar.",
    background: "Long service on Ceres.",
    speechStyle: "Measured and crisp.",
    goals: [],
    knows: [],
    doesNotKnow: [],
    fallback: [],
    watch: [],
    interfaces: ["quest"],
    commandRefs: ["+quest"],
    tags: ["corridor_trade"],
    lore: [],
    role: "station",
    crewTerms: null,
    passengerTerms: null,
    ...overrides,
  };
}

describe("quest-npc-graph", () => {
  it("computes layered topological ranks, cross-pack anchors, and cycle/dangling detection", () => {
    const catalog = emptyCatalog();
    catalog.npcs = [
      {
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
        quest_count: 2,
        code_bound: true,
        code_bindings: [],
        latched: true,
      },
    ];
    catalog.stations = [
      {
        pack_id: "neighborhood.ceres_freeport",
        version: 4,
        latched_version: 4,
        rooms: [
          { id: "room.c05_registry", name: "Registry", zone: "hub", tags: [], details: [] },
        ],
      },
    ];

    const q1 = sampleQuest("quest.first_core", {
      prerequisiteKind: "completed",
      prerequisiteQuest: "tacsim.quests.first_steps/quest.harbour_walk",
    });
    const q2 = sampleQuest("quest.second_core", {
      prerequisiteKind: "completed",
      prerequisiteQuest: "quest.first_core",
      choiceGroup: "branch_a",
      choicePath: "survey",
    });
    const q3 = sampleQuest("quest.orphan", {
      prerequisiteKind: "completed",
      prerequisiteQuest: "quest.does_not_exist",
    });

    const layout = buildQuestDagLayout("tacsim.quests.survey_work", [q1, q2, q3], catalog);
    expect(layout.nodes).toHaveLength(4); // 1 external anchor + 3 local quests
    expect(layout.edges).toHaveLength(2);
    expect(layout.edges[0]?.crossPack).toBe(true);
    expect(layout.edges[1]?.crossPack).toBe(false);
    expect(layout.danglingPrereqs).toEqual(["quest.orphan -> quest.does_not_exist"]);

    const ext = layout.nodes.find((n) => n.external);
    const n1 = layout.nodes.find((n) => n.id === "quest.first_core");
    const n2 = layout.nodes.find((n) => n.id === "quest.second_core");
    expect(ext?.rank).toBe(0);
    expect(n1?.rank).toBe(1);
    expect(n2?.rank).toBe(2);

    const flow = buildCheckpointFlow(q1, catalog);
    expect(flow).toHaveLength(1);
    expect(flow[0]?.roomValid).toBe(true);
  });

  it("detects prerequisite cycles cleanly without infinite recursion", () => {
    const qa = sampleQuest("quest.a", {
      prerequisiteKind: "completed",
      prerequisiteQuest: "quest.b",
    });
    const qb = sampleQuest("quest.b", {
      prerequisiteKind: "completed",
      prerequisiteQuest: "quest.a",
    });
    const layout = buildQuestDagLayout("tacsim.quests.loop", [qa, qb]);
    expect(layout.cycles).toEqual(["quest.a", "quest.b"]);
    expect(layout.nodes.find((n) => n.id === "quest.a")?.warnings).toContain("Cycle in prerequisite chain");
    expect(layout.nodes.find((n) => n.id === "quest.b")?.warnings).toContain("Cycle in prerequisite chain");
    expect(layout.edges.every((e) => e.isCycle)).toBe(true);
    expect(layout.warnings.some((w) => w.includes("cycle"))).toBe(true);
  });

  it("builds 3-column NPC station roster & lore-pool network and UTF-8 byte budgets", () => {
    const catalog = emptyCatalog();
    catalog.stations = [
      {
        pack_id: "neighborhood.ceres_freeport",
        version: 4,
        latched_version: 4,
        rooms: [
          { id: "room.c05_registry", name: "Registry Desk", zone: "hub", tags: [], details: [] },
        ],
      },
    ];
    const npc = sampleNpc("npc.oduya");
    const badRoomNpc = sampleNpc("npc.ghost", {
      name: "Ghost",
      room: "room.missing_bay",
      tags: ["corridor_trade"],
    });
    const pools: LorePoolEditorModel[] = [
      {
        entryId: "lore.corridor_trade",
        tag: "corridor_trade",
        entries: [{ tier: "public", subject: "Trade", fact: "Dray hauls 100 t.", source: "" }],
      },
    ];

    const graph = buildNpcNetworkGraph([npc, badRoomNpc], pools, catalog);
    expect(graph.nodes.filter((n) => n.kind === "room")).toHaveLength(2);
    expect(graph.nodes.filter((n) => n.kind === "npc")).toHaveLength(2);
    expect(graph.nodes.filter((n) => n.kind === "lore")).toHaveLength(1);
    expect(graph.edges.filter((e) => e.kind === "room")).toHaveLength(2);
    expect(graph.edges.filter((e) => e.kind === "lore")).toHaveLength(2);
    expect(graph.warnings).toHaveLength(1);

    const budgets = computeNpcByteBudgets(npc);
    expect(budgets).toHaveLength(3);
    expect(budgets[0]?.over).toBe(false);
  });

  it("audits overloaded quest givers and rebalances excess quests idempotently across quest-capable cast (PR 244)", () => {
    const catalog = emptyCatalog();
    catalog.npcs = [
      {
        pack_id: "tacsim.cast.ceres",
        entry_id: "npc.oduya",
        name: "Oduya",
        room_pack: "neighborhood.ceres_freeport",
        room: "room.c05_registry",
        tier: "major",
        role: "station",
        interfaces: ["quest"],
        command_refs: ["+quest"],
        tags: [],
        quest_count: 4,
        code_bound: false,
        code_bindings: [],
        latched: false,
      },
      {
        pack_id: "tacsim.cast.ceres",
        entry_id: "npc.akintola",
        name: "Akintola",
        room_pack: "neighborhood.ceres_freeport",
        room: "room.c08_chandlery",
        tier: "major",
        role: "station",
        interfaces: ["quest"],
        command_refs: ["+quest"],
        tags: [],
        quest_count: 0,
        code_bound: false,
        code_bindings: [],
        latched: false,
      },
    ];
    const doc = {
      manifest: { id: "tacsim.quests.load", version: 1 },
      entries: {
        "quest.a": { kind: "quest", def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title: "A", checkpoints: [] } },
        "quest.b": { kind: "quest", def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title: "B", checkpoints: [] } },
        "quest.c": { kind: "quest", def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title: "C", checkpoints: [] } },
        "quest.d": { kind: "quest", def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title: "D", checkpoints: [] } },
      },
    };
    const reb1 = rebalanceQuestGiverWorkload(doc, catalog, 3);
    expect(reb1.changed).toBe(true);
    expect(reb1.reassignedCount).toBe(1);
    expect(reb1.moves[0]?.toNpcId).toBe("npc.akintola");
    expect(reb1.afterReport.balanced).toBe(true);
    expect(reb1.afterReport.grade).toBe("A");
    expect(auditQuestGiverWorkload([sampleQuest("quest.a")], catalog).balanced).toBe(true);
    expect(rebalanceQuestGiverWorkload(reb1.doc, catalog, 3).changed).toBe(false);
  });
});
