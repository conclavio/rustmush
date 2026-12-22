// The two rules of Q-53-21 that hold for every healer of the Content Studio: a healer leaves the
// shipped content as it is, and Heal All keeps a reference to something new in the same workspace.
import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { healQuestPackIntegrity } from "./quest-integrity-audit";
import { buildEffectiveWorkspaceCatalog } from "./staged-catalog-overlay";
import { emptyCatalog, type CatalogData } from "./store";
import { buildNewStationDraft } from "./studio-wizards";
import { detectWorkspacePackDomain, healWorkspaceStagedPacks } from "./workspace-quality-rollup";

const CRATES = path.resolve(__dirname, "../../../../crates");

interface ContentFile {
  id: string;
  repoPath: string;
  baselineDoc: JsonValue | null;
  currentDoc: JsonValue;
}

function readContent(dir: string): ContentFile[] {
  return (readdirSync(dir, { recursive: true }) as string[])
    .filter((name) => name.endsWith(".json"))
    .sort()
    .map((name) => {
      const doc = JSON.parse(readFileSync(path.join(dir, name), "utf8")) as JsonValue;
      const repoPath = name.replaceAll("\\", "/");
      const id = (doc as { manifest?: { id?: string } }).manifest?.id ?? repoPath;
      return { id, repoPath, baselineDoc: doc, currentDoc: doc };
    });
}

const SHIPPED = readContent(path.join(CRATES, "tacsim/content"));
const LOOKS = readContent(path.join(CRATES, "mush-pixel/looks"));
/** What the server's catalog holds when it runs the shipped content. */
const LIVE: CatalogData = buildEffectiveWorkspaceCatalog(SHIPPED, emptyCatalog()).catalog;

/** The space fits heal belongs to the gun and unit tools. It drops five shipped fits of `space/fits.json`. */
const LEFT_TO_THE_UNIT_TOOLS = "space/fits.json";

function shipped(repoPath: string): ContentFile {
  return structuredClone(SHIPPED.find((f) => f.repoPath === repoPath)!);
}

describe("the healers of the Content Studio (Q-53-21)", () => {
  it("find nothing to change in any shipped file", () => {
    const files = [...SHIPPED, ...LOOKS].filter((f) => f.repoPath !== LEFT_TO_THE_UNIT_TOOLS);
    expect(files.length).toBeGreaterThan(130);
    for (const catalog of [null, LIVE]) {
      const changed = files.filter((f) => healWorkspaceStagedPacks([f], catalog).healed);
      expect(changed.map((f) => f.repoPath)).toEqual([]);
      expect(healWorkspaceStagedPacks(files, catalog).healedFiles.map((f) => f.repoPath)).toEqual([]);
    }
    const quests = SHIPPED.filter((f) => detectWorkspacePackDomain(f.currentDoc, f.repoPath) === "quest");
    expect(quests.length).toBeGreaterThan(4);
    for (const f of quests) {
      expect(healQuestPackIntegrity(f.currentDoc, LIVE, f.id).healed, f.repoPath).toBe(false);
    }
  });

  it("Heal All mends a refused field and keeps each reference to something new in the workspace", () => {
    // A new station with its starter cast, a new good and a new tank.
    const station = buildNewStationDraft({
      slug: "vesta_outpost",
      name: "Vesta Outpost",
      archetype: "orbital_hub",
      decks: 2,
      includeStarterCast: true,
    });
    const staged: ContentFile[] = [station.primary, ...(station.companions ?? [])].map((d) => ({
      id: d.id,
      repoPath: d.repoPath,
      baselineDoc: null,
      currentDoc: d.doc,
    }));
    const cast = staged.find((f) => f.repoPath.startsWith("cast/"))!;
    const newNpc = Object.keys((cast.currentDoc as { entries: object }).entries).find((k) => k.startsWith("npc."))!;

    /* eslint-disable @typescript-eslint/no-explicit-any */
    const goods = shipped("market/goods.json") as any;
    goods.currentDoc.goods.push({ ...goods.currentDoc.goods[0], id: "belt_silk", label: "Belt Silk" });
    const unit = shipped("units/line_tank.json") as any;
    unit.id = "tacsim.pack.silk_tank";
    unit.repoPath = "units/silk_tank.json";
    unit.currentDoc.manifest.id = unit.id;
    unit.currentDoc.entries = { "tacsim.unit.silk_tank": Object.values(unit.currentDoc.entries)[0] };

    // Each of these names something new, and has one field that the server refuses.
    const raiders = shipped("field/raiders.json") as any;
    raiders.currentDoc.raiders[0].units[0].unit = "tacsim.unit.silk_tank";
    const raidersMended = structuredClone(raiders.currentDoc);
    raiders.currentDoc.schema = 4;

    const hardware = shipped("hardware/governed_hardware.json") as any;
    const catalogue = hardware.currentDoc.entries["tacsim.hardware.catalogue"].def;
    catalogue.die_chain[0][0].good = "belt_silk";
    catalogue.tank = "tacsim.unit.line_tank";
    const hardwareMended = structuredClone(hardware.currentDoc);
    catalogue.tank = "";

    const quest = shipped("quests/first_steps.json") as any;
    const questId = Object.keys(quest.currentDoc.entries)[0]!;
    const questDef = quest.currentDoc.entries[questId].def;
    questDef.npc = newNpc;
    questDef.npc_pack = cast.id;
    quest.currentDoc.entries["quest.after"] = structuredClone(quest.currentDoc.entries[questId]);
    const after = quest.currentDoc.entries["quest.after"].def;
    after.prerequisite = { completed: { quest: `${quest.id}/${questId}` } };
    const questMended = structuredClone(quest.currentDoc);
    after.prerequisite = { completed: { quest: questId } };
    /* eslint-enable @typescript-eslint/no-explicit-any */

    staged.push(goods, unit, raiders, hardware, quest);
    const healed = healWorkspaceStagedPacks(staged, LIVE);
    const byPath = Object.fromEntries(healed.healedFiles.map((f) => [f.repoPath, f.nextDoc]));
    expect(byPath).toEqual({
      "field/raiders.json": raidersMended,
      "hardware/governed_hardware.json": hardwareMended,
      "quests/first_steps.json": questMended,
    });
  });
});
