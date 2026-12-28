// An order at the works in a quest pack, and a prerequisite that the editor has no form for (plan PT9).
import { describe, expect, it } from "vitest";

import { analyzeQuestPacing, simulateQuestCampaign } from "./npc-dialogue-sim";
import { applyQuestModelToDoc, extractQuestModels } from "./quest-editor";
import { auditCatalogQuestCoverage, auditQuestPack } from "./quest-integrity-audit";
import { emptyCatalog } from "./store";

const PACK = "tacsim.quests.ore";
const FREEPORT = "neighborhood.ceres_freeport";
const TOUR = "tacsim.quests.guided_onboarding";
const objective = { kind: "works_order", market: "ceres", recipe: "metals", runs: 5 };

function pack(over: Record<string, unknown> = {}, asks: unknown = objective) {
  const step = { id: "mill", title: "Mill it", room_pack: FREEPORT, room_entry: "room.c05_registry", instructions: "Order it.", objective: asks };
  const def = {
    npc: "npc.akintola", npc_pack: FREEPORT, prerequisite: "open", title: "Mill", destination: "ceres", introduction: "A", completion: "B",
    checkpoints: [step], ...over,
  };
  return { manifest: { id: PACK, version: 1, requires: [] as { id: string }[] }, entries: { "quest.mill": { kind: "quest", def } } };
}

/** The pack after a change of the quest's title. */
function renamed(doc: ReturnType<typeof pack>, over: object = {}): ReturnType<typeof pack> {
  const [quest] = extractQuestModels(doc);
  return applyQuestModelToDoc(doc, { ...quest!, title: "Another", ...over }) as ReturnType<typeof pack>;
}
const codes = (doc: ReturnType<typeof pack>): string[] =>
  auditQuestPack(extractQuestModels(doc), null, PACK).findings.map(({ code }) => code);

describe("an order at the works", () => {
  it("stays as it is when something else changes", () => {
    const saved = renamed(pack()).entries["quest.mill"].def;
    expect([saved.title, saved.checkpoints[0]!.objective]).toEqual(["Another", objective]);
  });

  it("names a recipe of the works, and some runs of it", () => {
    expect(codes(pack())).toEqual([]);
    for (const recipe of ["line_tank", "nothing"]) expect(codes(pack({}, { ...objective, recipe }))).toEqual(["UNKNOWN_WORKS_RECIPE"]);
    expect(codes(pack({}, { ...objective, runs: 0 }))).toEqual(["INVALID_WORKS_RUNS"]);
  });

  it("counts for its port, for industry and for the time that the quest takes", () => {
    const quests = extractQuestModels(pack({ destination: "" }));
    const port = { id: "ceres", venue: "ceres", location: "", area: "", rooms: {}, orgs: [], vendors: [] };
    const report = auditCatalogQuestCoverage([{ packId: PACK, quests }], { ...emptyCatalog(), ports: [port] });
    expect(report.portCoveragePct).toBe(100);
    expect(JSON.stringify(report)).not.toContain("Activity pillar 'field_industry' has zero");
    expect(simulateQuestCampaign(PACK, quests).activityMix.trade).toBe(1);
    expect(analyzeQuestPacing(quests[0]!).objectiveMix).toEqual({ works_order: 1 });
  });
});

describe("a prerequisite that the editor only shows", () => {
  const readings = "tacsim.quests.first_steps/quest.qureshi_first_readings";
  const either = { either: { quests: [readings, `${TOUR}/quest.guide_06_surface_mining`] } };

  it("stays as the file has it, and its packs are required", () => {
    const [quest] = extractQuestModels(pack({ prerequisite: either }));
    expect([quest!.prerequisiteKind, quest!.prerequisiteQuest]).toEqual(["either", either.either.quests.join(", ")]);
    const saved = renamed(pack({ prerequisite: either }));
    expect(saved.entries["quest.mill"].def.prerequisite).toEqual(either);
    expect(saved.manifest.requires.map(({ id }) => id).sort()).toEqual([FREEPORT, "tacsim.quests.first_steps", TOUR].sort());
    // Until the author picks another.
    expect(renamed(pack({ prerequisite: either }), { prerequisiteKind: "open" }).entries["quest.mill"].def.prerequisite).toBe("open");
  });

  it("is checked for the quests that it names", () => {
    const naming = (quest: string) => codes(pack({ prerequisite: { without: { quest } } }));
    expect(naming(readings)).toEqual([]);
    expect(naming(`${PACK}/quest.gone`)).toEqual(["MISSING_PREREQUISITE_QUEST"]);
    expect(naming("quest.gone")).toEqual(["UNQUALIFIED_PREREQUISITE_QUEST", "MISSING_PREREQUISITE_QUEST"]);
  });
});
