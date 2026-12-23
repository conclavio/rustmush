// @vitest-environment jsdom
import { readFileSync } from "node:fs";
import path from "node:path";
import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import { emptyCatalog, type CatalogData } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";
import NpcStudio from "./NpcStudio.svelte";
import QuestStudio from "./QuestStudio.svelte";

const STICKNEY = "neighborhood.stickney_yards";
const shipped = (file: string): JsonValue =>
  JSON.parse(readFileSync(path.resolve(__dirname, "../../../crates/tacsim/content", file), "utf8")) as JsonValue;

function twoStations(): CatalogData {
  const station = (pack_id: string, id: string) => ({
    pack_id, name: pack_id, version: 4, latched_version: null, rooms: [{ id, name: id, zone: "public", tags: [], details: [] }],
  });
  return { ...emptyCatalog(), stations: [station("neighborhood.ceres_freeport", "room.c05_registry"), station(STICKNEY, "room.p01_dock")] };
}

type Entries = Record<string, { def: Record<string, unknown> }>;
/** The entries that a press of the button adds to `doc`. `answer` is what the server says to it. */
async function added(studio: typeof NpcStudio | typeof QuestStudio, doc: JsonValue, button: RegExp, answer?: JsonValue): Promise<Entries> {
  const onChange = vi.fn();
  const view = render(studio as typeof NpcStudio, {
    documentJson: doc, packId: "tacsim.quests.yard", latchedVersion: null, catalog: twoStations(), stagedFiles: [], rpc: answer ? { request: async () => answer } : null, onChange, onStatus: vi.fn(), onError: vi.fn(),
  } as never);
  await fireEvent.click(screen.getByRole("button", { name: button }));
  await waitFor(() => expect(onChange).toHaveBeenCalled());
  view.unmount();
  const old = (doc as { entries: Entries }).entries;
  const next = (onChange.mock.calls[0]![0] as { entries: Entries }).entries;
  return Object.fromEntries(Object.entries(next).filter(([id]) => JSON.stringify(old[id]) !== JSON.stringify(next[id])));
}

describe("what the people and quest editors start a new entry with (B-414)", () => {
  const questPack = { manifest: { id: "tacsim.quests.yard", version: 1, requires: [{ id: STICKNEY, version: 4 }] }, entries: {} };

  it("an NPC of a Stickney pack starts in a room of Stickney", async () => {
    const cast = shipped("cast/stickney_yards.json");
    const [npc] = Object.values(await added(NpcStudio, cast, /New Station NPC/));
    expect(npc!.def.room_pack).toBe(STICKNEY);
    const rooms = Object.values((cast as { entries: Entries }).entries).map((e) => e.def.room);
    expect(rooms).toContain(npc!.def.room);
  });

  it("a drafted NPC whose draft names no room starts in Stickney too", async () => {
    const answer = { status: "assisted", patch: { name: "Ilse Roth", profile: { persona: "Patient." } }, model: "m", prompt_hash: "0123456789" };
    const [npc] = Object.values(await added(NpcStudio, shipped("cast/stickney_yards.json"), /LLM Draft New NPC/, answer));
    expect(npc!.def).toMatchObject({ name: "Ilse Roth", room_pack: STICKNEY });
  });

  it("a quest starts in the station that its pack requires, and with no giver", async () => {
    const [quest] = Object.values(await added(QuestStudio, questPack, /New Quest/));
    expect(quest!.def).toMatchObject({ npc: "", checkpoints: [{ room_pack: STICKNEY, room_entry: "room.p01_dock" }] });
  });

  it("a further step and a further quest follow the quest that the pack has", async () => {
    const one = {
      npc: "npc.yard_boss", npc_pack: STICKNEY, prerequisite: "open", title: "A", destination: "stickney", introduction: "B", completion: "C",
      checkpoints: [{ id: "step_1", title: "One", room_pack: STICKNEY, room_entry: "room.p07_slip", instructions: "Go.", objective: "coop_enrolment" }],
    };
    const doc = { ...questPack, entries: { "quest.one": { kind: "quest", def: one } } };
    const [withStep] = Object.values(await added(QuestStudio, doc, /Add Checkpoint|Add Step/));
    expect((withStep!.def.checkpoints as unknown[])[1]).toMatchObject({ room_pack: STICKNEY, room_entry: "room.p07_slip" });
    const [next] = Object.values(await added(QuestStudio, doc, /New Quest/));
    expect(next!.def).toMatchObject({ npc: "npc.yard_boss", npc_pack: STICKNEY, checkpoints: [{ room_entry: "room.p07_slip" }] });
  });
});
