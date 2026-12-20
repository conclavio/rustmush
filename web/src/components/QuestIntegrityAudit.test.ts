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

describe("QuestStudio Pack Integrity & Auto-Fix Room", () => {
  it("flags broken checkpoint room against live station catalog and repairs it in one click", async () => {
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

    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByText } = render(QuestStudio, {
      props: {
        packId: "tacsim.quests.sample",
        latchedVersion: 1,
        documentJson: SAMPLE_QUEST_PACK,
        catalog: cat,
        rpc: null,
        onChange,
        onStatus,
        onError: vi.fn(),
      },
    });

    expect(getByText(/Quest Pack Integrity:/i)).toBeTruthy();
    expect(getByText(/BROKEN_CHECKPOINT_ROOM/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Auto-Fix Broken Room/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(
      "Rebound 1 broken checkpoint room(s) on quest.broken_room.",
    );

    await fireEvent.click(getByRole("button", { name: /Heal Quest Issues/i }));
    expect(onChange).toHaveBeenCalledTimes(2);
  });

  it("displays campaign readiness summary and heals the entire quest pack in one click", async () => {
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

    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByTestId } = render(QuestStudio, {
      props: {
        packId: "tacsim.quests.sample",
        latchedVersion: 1,
        documentJson: SAMPLE_QUEST_PACK,
        catalog: cat,
        rpc: null,
        onChange,
        onStatus,
        onError: vi.fn(),
      },
    });

    expect(getByTestId("quest-campaign-readiness")).toBeTruthy();
    await fireEvent.click(getByTestId("quest-heal-pack-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(
      expect.stringContaining("Healed quest pack across 1 quest(s)"),
    );
  });

  it("displays Giver Workload summary and rebalances overloaded givers in 1 click (PR 244)", async () => {
    const cat = emptyCatalog();
    cat.npcs.push(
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
    );
    const overloadedDoc = {
      manifest: { id: "tacsim.quests.overloaded", version: 1 },
      entries: {
        "quest.a": { kind: "quest", def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title: "A", checkpoints: [] } },
        "quest.b": { kind: "quest", def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title: "B", checkpoints: [] } },
        "quest.c": { kind: "quest", def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title: "C", checkpoints: [] } },
        "quest.d": { kind: "quest", def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title: "D", checkpoints: [] } },
      },
    };

    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByTestId } = render(QuestStudio, {
      props: {
        packId: "tacsim.quests.overloaded",
        latchedVersion: 1,
        documentJson: overloadedDoc,
        catalog: cat,
        rpc: null,
        onChange,
        onStatus,
        onError: vi.fn(),
      },
    });

    expect(getByTestId("quest-giver-workload-bar").textContent).toContain("max 4 (cap 3)");
    await fireEvent.click(getByTestId("quest-rebalance-givers-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Rebalanced 1 quest(s)"));
  });
});
