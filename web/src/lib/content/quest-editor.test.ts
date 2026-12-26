import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  applyAssistPatchToQuest,
  applyQuestModelToDoc,
  autoWireQuestCheckpoints,
  buildQuestDagEdges,
  createQuestFromTemplate,
  extractQuestModels,
  questTemplateProblem,
} from "./quest-editor";
import { emptyCatalog, type NpcCatalogEntry, type PackSummary } from "./store";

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

function catalogPack(id: string, version: number, latched_version: number | null = null): PackSummary {
  return { id, repo_path: "", family: "", kind: "", version, entry_count: 1, latched_version, retired: false };
}

function catalogNpc(entry: Partial<NpcCatalogEntry> & { entry_id: string; pack_id: string }): NpcCatalogEntry {
  return {
    name: entry.entry_id,
    room_pack: "neighborhood.ceres_freeport",
    room: "room.c05_registry",
    tier: "minor",
    role: "station",
    interfaces: [],
    command_refs: [],
    tags: [],
    quest_count: 0,
    code_bound: false,
    code_bindings: [],
    latched: false,
    ...entry,
  };
}

describe("quest-editor (Cut CS.2)", () => {
  it("reads a quest without a giver pack or a prerequisite as the server does", () => {
    const doc = {
      manifest: { id: "tacsim.passengers.stickney", version: 2, requires: [] },
      entries: {
        "quest.own": {
          kind: "quest",
          def: { npc: "npc.leila_mensah_kovacs", title: "Own", destination: "stickney", introduction: "a", completion: "b", checkpoints: [] },
        },
      },
    };
    const [quest] = extractQuestModels(doc);
    expect(quest).toMatchObject({ npcPack: "tacsim.passengers.stickney", prerequisiteKind: "paid_passage" });

    const saved = applyQuestModelToDoc(doc, { ...quest!, title: "Edited" }) as typeof doc;
    expect(saved.entries["quest.own"].def).toEqual({ ...doc.entries["quest.own"].def, title: "Edited" });
    expect(saved.manifest.requires).toEqual([]);

    const opened = applyQuestModelToDoc(doc, { ...quest!, prerequisiteKind: "open" }) as typeof doc;
    expect(opened.entries["quest.own"].def).toMatchObject({ prerequisite: "open" });
  });

  it("makes a passenger charter only for a traveler whose route the catalog gives", () => {
    const doc = { manifest: { id: "tacsim.quests.test", version: 1, requires: [] }, entries: {} };
    const catalog = emptyCatalog();
    const nadia = { pack_id: "tacsim.passengers.ceres", entry_id: "npc.nadia", role: "passenger" as const };
    catalog.npcs = [catalogNpc({ pack_id: "tacsim.cast.ceres_freeport", entry_id: "npc.akintola" }), catalogNpc(nadia)];
    const make = () => createQuestFromTemplate(doc, "passenger_charter", "tacsim.quests.test", catalog);

    expect(questTemplateProblem("passenger_charter", "tacsim.quests.test", catalog)).toContain("no traveler");
    expect(questTemplateProblem("station_inspection", "tacsim.quests.test", catalog)).toBeNull();
    expect(make()).toBeNull();

    // A pack cannot name its own traveler, since the server takes one only from a dependency.
    const route = { origin: "stickney", destination: "ceres" };
    catalog.npcs.push(
      catalogNpc({ pack_id: "tacsim.quests.test", entry_id: "npc.own", role: "passenger", origin: "ceres", destination: "stickney" }),
    );
    expect(make()).toBeNull();

    catalog.npcs.push(
      catalogNpc({
        pack_id: "tacsim.passengers.stickney",
        entry_id: "npc.leila",
        role: "passenger",
        room_pack: "neighborhood.stickney_yards",
        room: "room.p06_canteen",
        ...route,
      }),
    );
    catalog.packs = [catalogPack("tacsim.passengers.stickney", 2)];
    const created = make()!;
    expect(created.model.checkpoints).toMatchObject([
      { roomEntry: "room.p06_canteen", objective: { kind: "contact", npc: "npc.leila", npcPack: "tacsim.passengers.stickney" } },
      { objective: { kind: "paid_passage", npc: "npc.leila", npcPack: "tacsim.passengers.stickney", ...route } },
    ]);
    expect(JSON.stringify(created.doc)).toContain('{"id":"tacsim.passengers.stickney","version":2}');
  });

  it("wires a paid passage to a traveler and their own route", () => {
    const catalog = emptyCatalog();
    const leila = { pack_id: "tacsim.passengers.stickney", entry_id: "npc.leila", role: "passenger" as const };
    catalog.npcs = [
      catalogNpc({ pack_id: "tacsim.cast.ceres_freeport", entry_id: "npc.akintola" }),
      catalogNpc({ ...leila, origin: "stickney", destination: "ceres" }),
      catalogNpc({ pack_id: "tacsim.passengers.ceres", entry_id: "npc.nadia", role: "passenger" }),
    ];
    const [quest] = extractQuestModels(SAMPLE_QUEST_DOC);
    const wire = (npc: string) => {
      const step = quest!.checkpoints[0]!;
      const passage = { ...step.objective, kind: "paid_passage" as const, npc, origin: "ceres", destination: "stickney" };
      return autoWireQuestCheckpoints({ ...quest!, checkpoints: [{ ...step, objective: passage }] }, catalog).quest
        .checkpoints[0]!.objective;
    };
    const wired = { npc: "npc.leila", npcPack: leila.pack_id, origin: "stickney", destination: "ceres" };
    expect(wire("npc.akintola")).toMatchObject(wired);
    expect(wire("npc.leila")).toMatchObject(wired);
    // The catalog does not give this route, so the author's own text stays.
    expect(wire("npc.nadia")).toMatchObject({ npc: "npc.nadia", origin: "ceres", destination: "stickney" });
  });

  it("leaves a filled-in detail as the author wrote it, and names one only for a step without its own (B-193)", () => {
    const catalog = emptyCatalog();
    // The names as the server lists them for a running station.
    const room = { id: "room.c07_exchange", name: "Exchange Hall", zone: "", tags: [], markers: [], details: ["price_board", "sample_tap"] };
    catalog.stations = [{ pack_id: "neighborhood.ceres_freeport", version: 1, latched_version: 1, rooms: [room] }];
    const [quest] = extractQuestModels(SAMPLE_QUEST_DOC);
    const wire = (detail: string, roomEntry = room.id) => {
      const step = {
        ...quest!.checkpoints[0]!,
        roomPack: "neighborhood.ceres_freeport",
        roomEntry,
        detail,
        objective: { ...quest!.checkpoints[0]!.objective, kind: "observation" as const },
      };
      const wired = autoWireQuestCheckpoints({ ...quest!, checkpoints: [step] }, catalog);
      return [wired.changedCount, wired.quest.checkpoints[0]!.detail];
    };
    expect(wire("sample tap")).toEqual([0, "sample tap"]);
    // The audit reports an unknown one, and the author mends it.
    expect(wire("sample tab")).toEqual([0, "sample tab"]);
    expect(wire(" ")).toEqual([1, "price_board"]);
    expect(wire("Sample Tap", "room.gone")).toEqual([1, "Sample Tap"]);
    expect(wire("sample tab", "room.gone")).toEqual([1, "price_board"]);
  });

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
    const packs = [
      catalogPack("neighborhood.ceres_freeport", 4, 5),
      catalogPack("tacsim.passengers.stickney", 2),
      catalogPack("tacsim.unused", 1, 1),
    ];
    const pinsOf = (doc: JsonValue) =>
      (doc as { manifest: { requires: Array<{ id: string; version: number }> } }).manifest.requires;
    // A new pin takes the repository's version. The world is ahead of it with a trial.
    expect(pinsOf(applyQuestModelToDoc(SAMPLE_QUEST_DOC, quest!, packs))).toEqual([
      { id: "neighborhood.ceres_freeport", version: 4 },
      { id: "tacsim.passengers.stickney", version: 2 },
    ]);
    // B-443: a pin that the pack has already stands, also one that no quest names.
    const pinned = JSON.parse(JSON.stringify(SAMPLE_QUEST_DOC)) as typeof SAMPLE_QUEST_DOC;
    (pinned.manifest as { requires: unknown[] }).requires = [
      { id: "tacsim.passengers.stickney", version: 7 },
      { id: "tacsim.unused", version: 1 },
    ];
    expect(pinsOf(applyQuestModelToDoc(pinned, quest!, packs))).toEqual([
      { id: "tacsim.passengers.stickney", version: 7 },
      { id: "tacsim.unused", version: 1 },
      { id: "neighborhood.ceres_freeport", version: 4 },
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

  it("writes the fit-out objectives with their kind alone", () => {
    const checkpoint = (id: string, kind: string) => ({
      id,
      title: id,
      room_pack: "neighborhood.ceres_freeport",
      room_entry: "room.c07_exchange",
      instructions: "Do it.",
      objective: { kind },
    });
    const checkpoints = [
      checkpoint("get_license", "prospecting_license"),
      checkpoint("lease_rig", "rig_aboard"),
    ];
    const doc = {
      manifest: {
        id: "tacsim.quests.fit_out",
        version: 1,
        requires: [{ id: "neighborhood.ceres_freeport", version: 1 }],
      },
      entries: {
        "quest.fit_out": {
          kind: "quest",
          def: { npc: "npc.qureshi", npc_pack: "neighborhood.ceres_freeport", prerequisite: "open", checkpoints },
        },
      },
    };
    const [quest] = extractQuestModels(doc);
    // A change of a title must not turn the objectives into others.
    quest!.title = "Fit out";
    const saved = applyQuestModelToDoc(doc, quest!) as typeof doc;
    const written = saved.entries["quest.fit_out"].def.checkpoints;
    expect(written.map((step) => step.objective)).toEqual([
      { kind: "prospecting_license" },
      { kind: "rig_aboard" },
    ]);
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
