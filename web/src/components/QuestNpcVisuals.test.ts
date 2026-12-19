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

  it("duplicates and removes unlatched quests/NPCs, reorders checkpoints, and blocks code-bound NPC deletion", async () => {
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
        quest_count: 1,
        code_bound: true,
        code_bindings: ["port/relationships.rs"],
        latched: false,
      },
    ];

    const questDoc = {
      manifest: { id: "tacsim.quests.draft", version: 1, requires: [] },
      entries: {
        "quest.alpha": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            title: "Alpha Run",
            prerequisite: { open: {} },
            checkpoints: [
              { id: "step_1", title: "First Stop", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c05_registry" },
              { id: "step_2", title: "Second Stop", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c05_registry" },
            ],
          },
        },
      },
    };
    const qChange = vi.fn();
    const { unmount } = render(QuestStudio, {
      packId: "tacsim.quests.draft",
      latchedVersion: null,
      documentJson: questDoc,
      catalog,
      rpc: null,
      onChange: qChange,
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    // Move checkpoint #2 up -> swaps step_2 ahead of step_1
    const moveUpBtns = screen.getAllByTitle("Move checkpoint up");
    await fireEvent.click(moveUpBtns[1]!);
    const reordered = qChange.mock.calls[0]![0] as {
      entries: { "quest.alpha": { def: { checkpoints: Array<{ id: string }> } } };
    };
    expect(reordered.entries["quest.alpha"].def.checkpoints.map((c) => c.id)).toEqual([
      "step_2",
      "step_1",
    ]);

    // Duplicate Quest -> creates quest.alpha_copy
    await fireEvent.click(screen.getByRole("button", { name: "Duplicate Quest" }));
    const dupDoc = qChange.mock.calls[1]![0] as { entries: Record<string, unknown> };
    expect(dupDoc.entries["quest.alpha_copy"]).toBeTruthy();

    // Remove Quest on unlatched pack succeeds
    await fireEvent.click(screen.getByRole("button", { name: "Remove Quest" }));
    const removedDoc = qChange.mock.calls[2]![0] as { entries: Record<string, unknown> };
    expect(removedDoc.entries["quest.alpha"]).toBeUndefined();
    unmount();

    // NPC Studio: code-bound NPC cannot be deleted, while crew duplicate + remove cleans companion entry
    const npcDoc = {
      manifest: { id: "tacsim.crew.draft", version: 1, requires: [] },
      entries: {
        "npc.oduya": {
          kind: "npc",
          def: { name: "Oduya", tier: "major", room: "room.c05_registry", room_pack: "neighborhood.ceres_freeport", profile: {} },
        },
        "npc.kessler": {
          kind: "npc",
          def: { name: "Kessler", tier: "minor", room: "room.c10", room_pack: "neighborhood.ceres_freeport", profile: {} },
        },
        "crew_for_hire.kessler": {
          kind: "crew_for_hire",
          def: { npc: "npc.kessler", port: "ceres_port", duties: ["recovery"], fee_minor: 50000, daily_wage_minor: 2500, schema: 1 },
        },
      },
    };
    const nChange = vi.fn();
    render(NpcStudio, {
      documentJson: npcDoc,
      catalog,
      rpc: null,
      onChange: nChange,
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    // Oduya is code_bound -> Remove NPC button is disabled
    expect((screen.getByRole("button", { name: "Remove NPC" }) as HTMLButtonElement).disabled).toBe(true);

    // Select Kessler -> Duplicate NPC creates npc.kessler_copy + crew_for_hire.kessler_copy
    await fireEvent.click(screen.getByRole("button", { name: /npc\.kessler/i }));
    await fireEvent.click(screen.getByRole("button", { name: "Duplicate NPC" }));
    const dupNpcDoc = nChange.mock.calls[0]![0] as { entries: Record<string, unknown> };
    expect(dupNpcDoc.entries["npc.kessler_copy"]).toBeTruthy();
    expect(dupNpcDoc.entries["crew_for_hire.kessler_copy"]).toBeTruthy();

    // Re-select Kessler (duplicate switched selection to the new copy) and remove Kessler + companion entry
    await fireEvent.click(screen.getByRole("button", { name: /npc\.kessler/i }));
    await fireEvent.click(screen.getByRole("button", { name: "Remove NPC" }));
    const remNpcDoc = nChange.mock.calls[1]![0] as { entries: Record<string, unknown> };
    expect(remNpcDoc.entries["npc.kessler"]).toBeUndefined();
    expect(remNpcDoc.entries["crew_for_hire.kessler"]).toBeUndefined();
  });
});
