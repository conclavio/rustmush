// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import QuestStudio from "./QuestStudio.svelte";
import NpcStudio from "./NpcStudio.svelte";
import { emptyCatalog } from "$lib/content/store";

describe("QuestStudio & NpcStudio visual DAG and network graphs", () => {
  it("renders interactive Quest Prerequisite DAG SVG and selects quest on click", async () => {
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
    const doc = {
      manifest: { id: "tacsim.quests.survey_work", version: 1, requires: [] },
      entries: {
        "quest.first_core": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            title: "First Core",
            prerequisite: { open: {} },
            checkpoints: [
              { id: "step_1", title: "Scan site", room_pack: "neighborhood.ceres_freeport", room: "room.c05_registry" },
            ],
          },
        },
        "quest.second_core": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            title: "Second Core",
            prerequisite: { completed: { quest: "quest.first_core" } },
            checkpoints: [
              { id: "step_1", title: "Deliver ore", room_pack: "neighborhood.ceres_freeport", room: "room.c05_registry" },
            ],
          },
        },
      },
    };

    render(QuestStudio, {
      packId: "tacsim.quests.survey_work",
      latchedVersion: 1,
      documentJson: doc,
      catalog,
      rpc: null,
      onChange: vi.fn(),
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    expect(screen.getByLabelText("Quest prerequisite and choice graph")).toBeTruthy();
    expect(screen.getByLabelText("Active quest checkpoint flow")).toBeTruthy();
    const secondNode = screen.getByLabelText("Select quest Second Core");
    await fireEvent.click(secondNode);
    expect(screen.getAllByText(/Deliver ore/i).length).toBeGreaterThanOrEqual(1);
  });

  it("renders NPC Station Roster & Lore-Pool Network SVG and UTF-8 byte budget gauges", () => {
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
    const doc = {
      manifest: { id: "tacsim.cast.ceres_freeport", version: 1, requires: [] },
      entries: {
        "npc.oduya": {
          kind: "npc",
          def: {
            name: "Oduya",
            tier: "major",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c05_registry",
            tags: ["corridor_trade"],
            profile: {
              persona: "Registrar at Ceres Freeport.",
              background: "Thirty years in the corridor.",
              speech_style: "Crisp.",
            },
          },
        },
        "lore.corridor_trade": {
          kind: "lore_pool",
          def: {
            tag: "corridor_trade",
            entries: [{ tier: "public", subject: "Berths", fact: "Berths log mass." }],
          },
        },
      },
    };

    render(NpcStudio, {
      documentJson: doc,
      catalog,
      rpc: null,
      onChange: vi.fn(),
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    expect(screen.getByLabelText("Station roster and lore-pool network")).toBeTruthy();
    expect(screen.getByLabelText("Character profile byte budget gauges")).toBeTruthy();
  });
});
