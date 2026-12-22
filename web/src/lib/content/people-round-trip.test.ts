import { readFileSync, readdirSync } from "node:fs";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  applyLorePoolToDoc,
  applyNpcModelToDoc,
  extractLorePools,
  extractNpcModels,
} from "./npc-editor";
import { applyQuestModelToDoc, extractQuestModels } from "./quest-editor";

const CONTENT = new URL("../../../../crates/tacsim/content/", import.meta.url);

type Pack = { manifest: { id: string }; entries: Record<string, { kind: string; def: Record<string, unknown> }> };

function shippedPacks(): Array<{ name: string; doc: Pack }> {
  return ["cast", "crew", "passengers", "quests"].flatMap((dir) =>
    readdirSync(new URL(`${dir}/`, CONTENT))
      .filter((file) => file.endsWith(".json"))
      .map((file) => ({
        name: `${dir}/${file}`,
        doc: JSON.parse(readFileSync(new URL(`${dir}/${file}`, CONTENT), "utf8")) as Pack,
      })),
  );
}

/** Each entry of `doc` written back as the editors read it, after `edit` has changed the models. */
function writeBack(doc: Pack, edit: (model: { entryId: string }) => void): Pack {
  let next = doc as unknown as JsonValue;
  for (const npc of extractNpcModels(next)) {
    edit(npc);
    next = applyNpcModelToDoc(next, npc);
  }
  for (const pool of extractLorePools(next)) {
    edit(pool);
    next = applyLorePoolToDoc(next, pool);
  }
  for (const quest of extractQuestModels(next)) {
    edit(quest);
    next = applyQuestModelToDoc(next, quest);
  }
  return next as unknown as Pack;
}

describe("the people and quest editors on the shipped packs", () => {
  it("change nothing when nothing was edited", () => {
    let entries = 0;
    for (const { name, doc } of shippedPacks()) {
      entries += Object.keys(doc.entries).length;
      // The text, so that the order of the keys stays too and a diff shows the edit alone.
      expect(JSON.stringify(writeBack(doc, () => {})), name).toBe(JSON.stringify(doc));
    }
    expect(entries).toBeGreaterThan(70);
  });

  it("keep every field that they do not know, and change only the edited one", () => {
    for (const { name, doc } of shippedPacks()) {
      for (const entry of Object.values(doc.entries)) {
        entry.def.later_field = { kept: [1, 2] };
        const lists = [entry.def.checkpoints, entry.def.lore, entry.def.entries, [entry.def.profile]];
        for (const item of lists.flatMap((list) => (Array.isArray(list) ? list : []))) {
          if (item) (item as Record<string, unknown>).later_field = "kept";
        }
      }
      const expected = structuredClone(doc);
      for (const entry of Object.values(expected.entries)) {
        if (entry.kind === "npc") entry.def.name = "Edited";
        if (entry.kind === "quest") {
          entry.def.title = "Edited";
          (entry.def.checkpoints as Array<{ title: string }>)[0]!.title = "Edited step";
        }
      }
      const edited = writeBack(doc, (model) => {
        if ("name" in model) model.name = "Edited";
        if ("checkpoints" in model) {
          const quest = model as ReturnType<typeof extractQuestModels>[number];
          quest.title = "Edited";
          quest.checkpoints[0]!.title = "Edited step";
        }
      });
      expect(edited, name).toEqual(expected);
    }
  });
});
