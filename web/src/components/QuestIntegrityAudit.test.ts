// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import QuestStudio from "./QuestStudio.svelte";

const SAMPLE_QUEST_PACK: JsonValue = {
  manifest: { id: "tacsim.quests.sample", version: 1, kind: "campaign_seed" },
  entries: {
    "quest.broken_room": {
      kind: "quest",
      def: {
        npc: "npc.oduya",
        npc_pack: "neighborhood.ceres_freeport",
        title: "Registry Check",
        destination: "ceres",
        introduction: "Check the desk.",
        completion: "Done.",
        checkpoints: [
          {
            id: "step_1",
            title: "Visit desk",
            room_pack: "neighborhood.ceres_freeport",
            room_entry: "room.old_deleted",
            detail: "hull registry board",
            instructions: "Go to the registry.",
            objective: { kind: "observation" },
          },
        ],
      },
    },
  },
};

describe("QuestStudio pack audit and heal", () => {
  const props = (documentJson: JsonValue, catalog = emptyCatalog()) => ({
    packId: "tacsim.quests.sample",
    latchedVersion: 1,
    documentJson,
    catalog,
    rpc: null,
    onChange: vi.fn(),
    onStatus: vi.fn(),
    onError: vi.fn(),
  });

  it("reports a missing checkpoint room and offers no heal that would pick another room", () => {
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
    const { getByText, queryByTestId } = render(QuestStudio, { props: props(SAMPLE_QUEST_PACK, cat) });

    expect(getByText(/Quest pack advice score:/i)).toBeTruthy();
    expect(getByText(/BROKEN_CHECKPOINT_ROOM/i)).toBeTruthy();
    expect(queryByTestId("quest-heal-pack-btn")).toBeNull();
  });

  it("shows each change of a heal and makes it only once the author accepts", async () => {
    const doc = JSON.parse(JSON.stringify(SAMPLE_QUEST_PACK));
    doc.entries["quest.broken_room"].def.turn_in_destination = "stickney";
    const p = props(doc);
    const { getByTestId, queryByTestId } = render(QuestStudio, { props: p });

    await fireEvent.click(getByTestId("quest-heal-pack-btn"));
    expect(p.onChange).not.toHaveBeenCalled();
    expect(getByTestId("heal-preview").textContent).toContain("turn_in_destination");

    await fireEvent.click(getByTestId("heal-cancel-btn"));
    expect(queryByTestId("heal-preview")).toBeNull();
    expect(p.onChange).not.toHaveBeenCalled();

    await fireEvent.click(getByTestId("quest-heal-pack-btn"));
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(p.onChange).toHaveBeenCalledTimes(1);
    expect(p.onStatus).toHaveBeenCalledWith("Mended 1 fault(s) in 1 quest(s).");
  });

  it("shows the giver workload and never moves a quest to another giver", () => {
    const quest = (title: string) => ({
      kind: "quest",
      def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title, checkpoints: [] },
    });
    const doc = {
      manifest: { id: "tacsim.quests.sample", version: 1 },
      entries: { "quest.a": quest("A"), "quest.b": quest("B"), "quest.c": quest("C"), "quest.d": quest("D") },
    };
    const { getByTestId, queryByTestId } = render(QuestStudio, { props: props(doc) });

    expect(getByTestId("quest-giver-workload-bar").textContent).toContain("max 4 (cap 3)");
    expect(queryByTestId("quest-rebalance-givers-btn")).toBeNull();
  });
});

describe("QuestStudio route selects (B-461)", () => {
  it("sets a trade step's origin and destination by venue word", async () => {
    const doc = JSON.parse(JSON.stringify(SAMPLE_QUEST_PACK));
    doc.entries["quest.broken_room"].def.checkpoints[0].objective = {
      kind: "trade",
      origin: "stickney",
      destination: "ceres",
      commodity: "industrial_parts",
      quantity: 1,
    };
    const catalog = emptyCatalog();
    for (const venue of ["ceres", "stickney"]) {
      catalog.ports.push({ id: `port.${venue}`, venue, rooms: {}, orgs: [], vendors: [] } as unknown as (typeof catalog.ports)[number]);
    }
    const onChange = vi.fn();
    const props = {
      packId: "tacsim.quests.sample",
      latchedVersion: 1,
      documentJson: doc as JsonValue,
      catalog,
      rpc: null,
      onChange,
      onStatus: vi.fn(),
      onError: vi.fn(),
    };
    const { getByLabelText, rerender } = render(QuestStudio, { props });
    await fireEvent.change(getByLabelText("Route origin"), { target: { value: "ceres" } });
    await rerender({ ...props, documentJson: onChange.mock.lastCall![0] as JsonValue });
    await fireEvent.change(getByLabelText("Route destination"), { target: { value: "stickney" } });
    const objective = (onChange.mock.lastCall![0] as typeof doc).entries["quest.broken_room"].def.checkpoints[0].objective;
    expect([objective.origin, objective.destination]).toEqual(["ceres", "stickney"]);
  });

  it("offers a paid passage only the traveler's own route", () => {
    const doc = JSON.parse(JSON.stringify(SAMPLE_QUEST_PACK));
    doc.entries["quest.broken_room"].def.checkpoints[0].objective = {
      kind: "paid_passage",
      npcPack: "tacsim.cast.sample",
      npc: "traveler",
      origin: "ceres",
      destination: "ceres",
    };
    const catalog = emptyCatalog();
    for (const venue of ["ceres", "stickney", "vesta"]) {
      catalog.ports.push({ id: `port.${venue}`, venue, rooms: {}, orgs: [], vendors: [] } as unknown as (typeof catalog.ports)[number]);
    }
    catalog.npcs.push({ entry_id: "traveler", interfaces: [], name: "Traveler", pack_id: "tacsim.cast.sample", room_pack: "", room_entry: "", dialog_tree: "", origin: "ceres", destination: "stickney" } as unknown as (typeof catalog.npcs)[number]);
    const { getByLabelText } = render(QuestStudio, {
      props: {
        packId: "tacsim.quests.sample",
        latchedVersion: 1,
        documentJson: doc as JsonValue,
        catalog,
        rpc: null,
        onChange: vi.fn(),
        onStatus: vi.fn(),
        onError: vi.fn(),
      },
    });
    const offered = (label: string) => [...(getByLabelText(label) as HTMLSelectElement).options].map((o) => o.value);
    expect(offered("Route origin")).toEqual(["ceres"]);
    expect(offered("Route destination")).toEqual(["ceres", "stickney"]);
  });
});
