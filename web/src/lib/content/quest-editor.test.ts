import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  applyAssistPatchToQuest,
  applyQuestModelToDoc,
  buildQuestDagEdges,
  extractQuestModels,
} from "./quest-editor";

const SAMPLE_QUEST_DOC = {
  brief: { prose: "Sample quest follow-up" },
  entries: {
    "quest.leila_trade": {
      def: {
        checkpoints: [
          {
            id: "fittings_trade",
            instructions: "Buy 1t of fittings at Stickney and sell at Ceres.",
            objective: {
              commodity: "industrial_parts",
              destination: "ceres",
              kind: "trade",
              origin: "stickney",
              quantity: 1,
            },
            room_entry: "room.c08_chandlery",
            room_pack: "neighborhood.ceres_freeport",
            title: "Account for the fittings trade",
          },
        ],
        choice: { group: "tacsim.leila_next_work", path: "trade" },
        completion: "The captain completed the fittings trade.",
        destination: "ceres",
        introduction: "Try a small fittings run.",
        npc: "npc.leila_mensah_kovacs",
        npc_pack: "tacsim.passengers.stickney",
        prerequisite: {
          completed: {
            quest: "tacsim.passengers.stickney/quest.leila_second_reading",
          },
        },
        title: "A useful consignment",
      },
      kind: "quest",
    },
  },
  manifest: {
    digest: "0000000000000000000000000000000000000000000000000000000000000000",
    id: "tacsim.quests.leila_followup",
    kind: "campaign_seed",
    requires: [],
    version: 1,
  },
};

describe("quest-editor (Cut CS.2)", () => {
  it("extracts quest models, choice groups, and cross-pack DAG edges", () => {
    const quests = extractQuestModels(SAMPLE_QUEST_DOC);
    expect(quests).toHaveLength(1);
    expect(quests[0]?.title).toBe("A useful consignment");
    expect(quests[0]?.choiceGroup).toBe("tacsim.leila_next_work");
    expect(quests[0]?.checkpoints[0]?.objective.kind).toBe("trade");

    const edges = buildQuestDagEdges("tacsim.quests.leila_followup", quests);
    expect(edges).toEqual([
      {
        from: "tacsim.passengers.stickney/quest.leila_second_reading",
        to: "tacsim.quests.leila_followup/quest.leila_trade",
        crossPack: true,
        choiceGroup: "tacsim.leila_next_work",
      },
    ]);
  });

  it("reconciles manifest.requires across npc_pack, room_pack, and prerequisite quests", () => {
    const [quest] = extractQuestModels(SAMPLE_QUEST_DOC);
    expect(quest).toBeDefined();
    const updatedDoc = applyQuestModelToDoc(SAMPLE_QUEST_DOC, quest!) as Record<
      string,
      unknown
    >;
    const manifest = updatedDoc.manifest as {
      requires: Array<{ id: string; version: number }>;
    };
    expect(manifest.requires).toEqual([
      { id: "neighborhood.ceres_freeport", version: 4 },
      { id: "tacsim.passengers.stickney", version: 2 },
    ]);
  });

  it("applies LLM assist patches for introduction and completion fields", () => {
    const [quest] = extractQuestModels(SAMPLE_QUEST_DOC);
    const patched = applyAssistPatchToQuest(quest!, "introduction", {
      introduction: "Updated introduction in Leila's voice.",
    });
    expect(patched.introduction).toBe("Updated introduction in Leila's voice.");
    expect(patched.completion).toBe("The captain completed the fittings trade.");
  });

  it("round-trips guided metadata, turn-in fields, and all 4 shipped market/refit/mine objectives without data loss", () => {
    const guidedDoc: JsonValue = {
      manifest: { id: "tacsim.quests.guided_onboarding", version: 3, kind: "campaign_seed", requires: [] },
      entries: {
        "quest.guide_full": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            turn_in_npc: "npc.achterberg",
            turn_in_npc_pack: "neighborhood.stickney_yards",
            turn_in_destination: "stickney",
            prerequisite: "open",
            category: "guided",
            allow_restart: true,
            reward_summary: "Guided Tour Step +10 trust",
            title: "Guided Full Loop",
            destination: "ceres",
            introduction: "Walk through buying, refitting, mining, and selling.",
            completion: "Full guided loop complete.",
            checkpoints: [
              {
                id: "buy_fuel",
                title: "Buy fuel",
                room_pack: "neighborhood.ceres_freeport",
                room_entry: "room.c07_exchange",
                instructions: "Buy 70t propellant.",
                objective: { kind: "market_purchase", market: "ceres", commodity: "propellant", quantity: 70 },
              },
              {
                id: "refit_hull",
                title: "Refit to Dray-P",
                room_pack: "neighborhood.ceres_freeport",
                room_entry: "room.c14_dockmaster",
                instructions: "Refit hull to Dray-P.",
                objective: { kind: "ship_refit", unit: "tacsim.unit.dray_p" },
              },
              {
                id: "mine_carbon",
                title: "Mine carbon ore",
                room_pack: "neighborhood.ceres_freeport",
                room_entry: "room.c01_berth_gallery",
                instructions: "Mine 10t carbon ore.",
                objective: { kind: "surface_mine", commodity: "carbon_ore", quantity: 10 },
              },
              {
                id: "sell_ore",
                title: "Sell carbon ore",
                room_pack: "neighborhood.stickney_yards",
                room_entry: "room.p07_receiving",
                instructions: "Sell 10t carbon ore at Stickney.",
                objective: { kind: "market_sale", market: "stickney", commodity: "carbon_ore", quantity: 10 },
              },
            ],
          },
        },
      },
    };

    const [extracted] = extractQuestModels(guidedDoc);
    expect(extracted?.category).toBe("guided");
    expect(extracted?.allowRestart).toBe(true);
    expect(extracted?.rewardSummary).toBe("Guided Tour Step +10 trust");
    expect(extracted?.turnInNpc).toBe("npc.achterberg");
    expect(extracted?.turnInNpcPack).toBe("neighborhood.stickney_yards");
    expect(extracted?.turnInDestination).toBe("stickney");
    expect(extracted?.checkpoints.map((c) => c.objective.kind)).toEqual([
      "market_purchase",
      "ship_refit",
      "surface_mine",
      "market_sale",
    ]);

    const saved = applyQuestModelToDoc(guidedDoc, extracted!) as {
      manifest: { requires: Array<{ id: string; version: number }> };
    };
    const [reloaded] = extractQuestModels(saved);
    expect(reloaded?.category).toBe("guided");
    expect(reloaded?.allowRestart).toBe(true);
    expect(reloaded?.turnInNpc).toBe("npc.achterberg");
    expect(reloaded?.checkpoints[0]?.objective.market).toBe("ceres");
    expect(reloaded?.checkpoints[1]?.objective.unit).toBe("tacsim.unit.dray_p");
    expect(reloaded?.checkpoints[2]?.objective.commodity).toBe("carbon_ore");
    expect(reloaded?.checkpoints[3]?.objective.market).toBe("stickney");
    expect(saved.manifest.requires.some((r) => r.id === "neighborhood.stickney_yards")).toBe(true);
  });

  it("clamps non-finite or sub-1 objective quantities to >= 1 on parse and serialize", () => {
    const [q] = extractQuestModels(SAMPLE_QUEST_DOC);
    expect(q).toBeDefined();
    q!.checkpoints[0]!.objective.quantity = Number.NaN;
    const saved = applyQuestModelToDoc(SAMPLE_QUEST_DOC, q!);
    const [reloaded] = extractQuestModels(saved);
    expect(reloaded?.checkpoints[0]?.objective.quantity).toBe(1);
  });

  it("reads a giver without a pack as one of the quest's own pack, as the server does", () => {
    const doc = structuredClone(SAMPLE_QUEST_DOC) as { manifest: { id: string }; entries: Record<string, { def: object }> };
    const def = doc.entries["quest.leila_trade"]!.def as { npc_pack?: string };
    delete def.npc_pack;
    const [q] = extractQuestModels(doc as unknown as JsonValue);
    expect(q!.npcPack).toBe(doc.manifest.id);
    const saved = applyQuestModelToDoc(doc as unknown as JsonValue, q!) as typeof doc;
    expect(saved.entries["quest.leila_trade"]!.def).not.toHaveProperty("npc_pack");
  });
});
