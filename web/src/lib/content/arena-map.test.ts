import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

import type { JsonValue } from "../proto";
import { cloneEditorMap, exportGroundDraftJson, importGroundDraftJson, type GroundDraftJson } from "../map-editor";
import { arenaFileOf, arenaGroundId, flatMapOf, layGround, readArena, takeArenaEdit, writeArena } from "./arena-map";
import { applyArenaScenarioPreset } from "./arena-studio";
import { buildNewArenaDraft } from "./studio-wizards";

const content = (path: string): JsonValue =>
  JSON.parse(readFileSync(new URL(`../../../../crates/tacsim/content/${path}`, import.meta.url), "utf8")) as JsonValue;
const ARENAS = ["proving_ground", "winter_valley", "mars_canyon"];
const draftOf = (id: string): GroundDraftJson => content(`ground/${id}.draft.json`) as unknown as GroundDraftJson;

type ArenaDef = Record<string, JsonValue> & { key_spots: Array<Record<string, JsonValue>> };
const defOf = (doc: JsonValue): ArenaDef =>
  Object.values((doc as unknown as { entries: Record<string, { def: ArenaDef }> }).entries)[0]!.def;

describe("an arena's file on the map", () => {
  it.each(ARENAS)("opens %s and writes back what it read", (id) => {
    const doc = content(`arenas/${id}.json`);
    const state = flatMapOf(doc)!;
    expect(state).toMatchObject({ id, width: 256, height: 256 });
    expect(arenaGroundId(doc)).toBe(id);
    // The order of the fields too: the file is compared with the repository's text.
    expect(JSON.stringify(writeArena(doc, state))).toBe(JSON.stringify(doc));
  });

  it("changes in the file only what changed on the map, and keeps a field it does not know", () => {
    const doc = content("arenas/proving_ground.json");
    const def = defOf(doc);
    def.weather = "dust";
    def.key_spots[1]!.lit = true;
    const state = flatMapOf(doc)!;
    state.keySpots[1]!.x += 3;
    state.keySpots.splice(2, 1);
    const want = JSON.parse(JSON.stringify(doc)) as JsonValue;
    defOf(want).key_spots[1]!.x = Number(def.key_spots[1]!.x) + 3;
    defOf(want).key_spots.splice(2, 1);
    expect(writeArena(doc, state)).toEqual(want);
  });

  it("writes no empty list of modes, as the server does not", () => {
    const doc = content("arenas/proving_ground.json");
    const state = flatMapOf(doc)!;
    state.modes = [];
    expect("modes" in defOf(writeArena(doc, state))).toBe(false);
  });

  it("lays the server's ground under the arena, and refuses ground with another window", () => {
    const state = flatMapOf(content("arenas/mars_canyon.json"))!;
    const spots = JSON.stringify(state.keySpots);
    expect(layGround(state, draftOf("proving_ground")), "its corner is elsewhere").toBe(false);
    expect(new Set(state.classes)).toEqual(new Set([3]));
    expect(layGround(state, draftOf("mars_canyon"))).toBe(true);
    expect(state.biome).toBe("mars");
    expect(new Set(state.classes).size).toBeGreaterThan(1);
    expect(JSON.stringify(state.keySpots)).toBe(spots);
  });

  it.each(ARENAS)("exports %s as the draft that the repository builds it from", (id) => {
    const state = flatMapOf(content(`arenas/${id}.json`))!;
    layGround(state, draftOf(id));
    const shipped = exportGroundDraftJson(importGroundDraftJson(draftOf(id)));
    // The note of a draft is the note of its arena.
    expect(exportGroundDraftJson(state)).toEqual({ ...shipped, note: defOf(content(`arenas/${id}.json`)).note });
  });

  it("opens a new arena of the wizard, which stands on the ground of another", () => {
    const { doc } = buildNewArenaDraft({ slug: "red_gate", label: "Red Gate", archetype: "crossroads_skirmish", unitId: "tacsim.unit.line_tank", holdSeconds: 120 }).primary;
    const state = flatMapOf(doc)!;
    expect(state.id).toBe("red_gate");
    expect(layGround(state, draftOf(arenaGroundId(doc)))).toBe(true);
    // Its draft would make ground of its own, at the first version.
    expect(exportGroundDraftJson(state)).toMatchObject({ id: "red_gate", atlas_version: 1 });
  });

  it("does not take the browser's memory for a size that the server refuses", () => {
    const doc = content("arenas/proving_ground.json");
    defOf(doc).cols = 60_000;
    defOf(doc).rows = 60_000;
    expect(flatMapOf(doc)).toMatchObject({ width: 512, height: 512 });
    expect(defOf(writeArena(doc, flatMapOf(doc)!)).cols).toBe(60_000);
  });
});

describe("the arena of a ground draft", () => {
  it("takes the edits that work on an arena's file, and marks the draft as edited", () => {
    const state = importGroundDraftJson(draftOf("proving_ground"));
    const ground = cloneEditorMap(state);
    expect(defOf(arenaFileOf(state))).toEqual({
      ...defOf(content("arenas/proving_ground.json")),
      tiles: undefined,
      note: state.note,
    });
    takeArenaEdit(state, applyArenaScenarioPreset(arenaFileOf(state), "citadel_siege"));
    expect(state.keySpots[0]!.name).toBe("Citadel Plaza");
    expect(state.tanks).toHaveLength(10);
    expect(state.classes).toEqual(ground.classes);
    expect(state.provenance.source).toBe("studio");
  });

  it("reads an arena over the map without touching the ground", () => {
    const state = importGroundDraftJson(draftOf("mars_canyon"));
    readArena(state, content("arenas/proving_ground.json"));
    expect(state.label).toBe("The Proving Ground");
    expect(state.biome).toBe("mars");
  });
});
