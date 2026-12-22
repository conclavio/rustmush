// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { tick } from "svelte";
import { fireEvent, render, screen } from "@testing-library/svelte";
import QuestStudio from "./QuestStudio.svelte";
import NpcStudio from "./NpcStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";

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

  it("edits what the server reads of a crew hire and a passenger", async () => {
    const npc = (name: string): JsonValue => ({
      kind: "npc",
      def: { name, tier: "minor", room_pack: "neighborhood.ceres_freeport", room: "room.c10_slack_line", profile: {} },
    });
    let doc = {
      manifest: { id: "tacsim.crew.test", version: 1, requires: [] },
      entries: {
        "npc.hand": npc("Hand"),
        "crew.hand": {
          kind: "crew_offer",
          def: { npc: "npc.hand", terms: { schema: 1, port: "ceres", mission_scope: "subordinate_operator", duties: ["recovery", "later_duty"] } },
        },
        "npc.rider": npc("Rider"),
        "passenger.rider": {
          kind: "passenger",
          def: { npc: "npc.rider", origin: "ceres", destination: "stickney", opening_fare_minor: 30_000, max_fare_minor: 50_000, funding_minor: 50_000 },
        },
      },
    };
    const reply = vi.fn();
    const [onStatus, onError] = [vi.fn(), vi.fn()];
    const catalog = emptyCatalog();
    catalog.ports = [{ id: "stickney_port", venue: "stickney", location: "stickney", area: "", rooms: {}, orgs: [], vendors: [] }];
    const props = {
      catalog,
      rpc: { request: reply } as never,
      onChange: (next: JsonValue) => void (doc = next as typeof doc),
      onStatus,
      onError,
    };
    const view = render(NpcStudio, { ...props, documentJson: doc });

    expect(view.queryByText(/Sign-On Fee|Daily Wage|Deadline Days/)).toBeNull();
    expect(view.getByLabelText(/later_duty/).closest("label")!.textContent).toContain("not a duty of the game");
    await fireEvent.click(view.getByRole("checkbox", { name: "technician" }));
    expect(doc.entries["crew.hand"].def.terms.duties).toEqual(["recovery", "later_duty", "technician"]);

    await view.rerender({ ...props, documentJson: doc });
    await fireEvent.click(view.getAllByRole("button", { name: /Rider/ })[0]!);
    await fireEvent.change(view.getByLabelText(/^Opening Fare Minor/), { target: { value: "42000" } });
    expect(doc.entries["passenger.rider"].def).toMatchObject({ opening_fare_minor: 42_000, max_fare_minor: 50_000 });

    // The highest fare is never below the opening one, and the field shows what the pack holds.
    await view.rerender({ ...props, documentJson: doc });
    const highest = view.getByLabelText(/^Highest Fare Minor/) as HTMLInputElement;
    await fireEvent.change(highest, { target: { value: "40000" } });
    await view.rerender({ ...props, documentJson: doc });
    expect(doc.entries["passenger.rider"].def.max_fare_minor).toBe(42_000);
    await fireEvent.change(highest, { target: { value: "41000" } });
    await tick();
    expect(highest.value).toBe("42000");

    // A draft with nothing in it is an error, and one with something is not.
    const answer = async (patch: JsonValue): Promise<void> => {
      reply.mockResolvedValueOnce({ status: "assisted", patch, model: "m", prompt_hash: "0".repeat(16) });
      await fireEvent.click(view.getByRole("button", { name: "LLM Draft New NPC" }));
      await new Promise((done) => setTimeout(done, 0));
    };
    onStatus.mockClear();
    await answer({ note: "sorry" });
    expect(onError).toHaveBeenCalledWith(expect.stringContaining("Nothing was changed"));
    expect(onStatus).not.toHaveBeenCalled();
    const draft = { slug: "ito", name: "Ito", profile: { persona: "Counts bolts twice." }, terms: { port: "stickney_port", duties: ["mining"] } };
    await answer(draft);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Assisted"));
    expect(doc.entries).toMatchObject({
      "npc.ito": { def: { name: "Ito", profile: { persona: "Counts bolts twice." } } },
      "crew.ito": { def: { terms: { port: "stickney", duties: ["mining"] } } },
    });

    // The server's draft without a model has one slug for everybody, and a second one is another person.
    await view.rerender({ ...props, documentJson: doc });
    await answer({ ...draft, name: "Second" });
    expect(doc.entries).toMatchObject({
      "npc.ito": { def: { name: "Ito" } },
      "npc.ito_1": { def: { name: "Second" } },
      "crew.ito_1": { def: { npc: "npc.ito_1" } },
    });
  });

  it("offers the passenger charter only when the catalog has a traveler with a route", async () => {
    const catalog = emptyCatalog();
    const props = {
      packId: "tacsim.quests.test",
      latchedVersion: null,
      documentJson: { manifest: { id: "tacsim.quests.test", version: 1, requires: [] }, entries: {} },
      catalog,
      rpc: null,
      onChange: vi.fn(),
      onStatus: vi.fn(),
      onError: vi.fn(),
    };
    const view = render(QuestStudio, props);
    const charter = () => view.getByRole("option", { name: /Passenger Charter/ }) as HTMLOptionElement;
    const add = () => view.getByRole("button", { name: "Add From Template" }) as HTMLButtonElement;
    expect(charter().disabled).toBe(true);
    expect(add().disabled).toBe(false);

    const traveler = {
      pack_id: "tacsim.passengers.ceres", entry_id: "npc.nadia", name: "Nadia", room_pack: "neighborhood.ceres_freeport",
      room: "room.c10_slack_line", tier: "minor", role: "passenger" as const, interfaces: [], command_refs: [], tags: [],
      quest_count: 0, code_bound: false, code_bindings: [], latched: false, origin: "ceres", destination: "stickney",
    };
    await view.rerender({ ...props, catalog: { ...catalog, npcs: [traveler] } });
    expect(charter().disabled).toBe(false);
    await fireEvent.change(view.getByLabelText("Quest template preset"), { target: { value: "passenger_charter" } });
    await fireEvent.click(add());
    expect(JSON.stringify(props.onChange.mock.calls[0]![0])).toContain('"npc":"npc.nadia"');
  });

  it("a slow assist reply goes to its own quest, or nowhere once another pack is open", async () => {
    const quest = (title: string): JsonValue => ({
      kind: "quest",
      def: { npc: "npc.oduya", npc_pack: "neighborhood.ceres_freeport", title, prerequisite: { open: {} }, checkpoints: [] },
    });
    const doc: JsonValue = {
      manifest: { id: "tacsim.quests.survey_work", version: 1, requires: [] },
      entries: { "quest.first": quest("First"), "quest.second": quest("Second") },
    };
    const replies: Array<(r: unknown) => void> = [];
    const [onChange, onError] = [vi.fn(), vi.fn()];
    const props = {
      packId: "tacsim.quests.survey_work",
      latchedVersion: 1,
      documentJson: doc,
      catalog: emptyCatalog(),
      rpc: { request: () => new Promise((done) => replies.push(done)) } as never,
      onChange,
      onStatus: vi.fn(),
      onError,
    };
    const view = render(QuestStudio, props);
    const answer = async (): Promise<void> => {
      replies.pop()!({ status: "assisted", patch: { introduction: "Drafted." }, model: "m", prompt_hash: "0".repeat(16) });
      await new Promise((done) => setTimeout(done, 0));
    };
    const ask = (): Promise<unknown> => fireEvent.click(view.getByRole("button", { name: "LLM Draft into Active Quest" }));

    await ask();
    await fireEvent.click(view.getByLabelText("Select quest Second"));
    await answer();
    const next = onChange.mock.calls[0]![0] as { entries: Record<string, JsonValue> };
    expect(JSON.stringify(next.entries["quest.first"])).toContain("Drafted.");
    expect(next.entries["quest.second"]).toEqual(quest("Second"));

    await ask();
    await view.rerender({ ...props, packId: "tacsim.quests.other" });
    await answer();
    await ask();
    view.unmount();
    await answer();
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onError).toHaveBeenCalledTimes(2);
    expect(onError).toHaveBeenCalledWith(expect.stringContaining("it was dropped"));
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
        "crew.kessler": {
          kind: "crew_offer",
          def: { npc: "npc.kessler", terms: { schema: 1, port: "ceres_port", mission_scope: "patrol", duties: ["recovery"] } },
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

    // Select Kessler -> Duplicate NPC creates npc.kessler_copy + crew.kessler_copy
    await fireEvent.click(screen.getByRole("button", { name: /npc\.kessler/i }));
    await fireEvent.click(screen.getByRole("button", { name: "Duplicate NPC" }));
    const dupNpcDoc = nChange.mock.calls[0]![0] as { entries: Record<string, unknown> };
    expect(dupNpcDoc.entries["npc.kessler_copy"]).toBeTruthy();
    expect(dupNpcDoc.entries["crew.kessler_copy"]).toBeTruthy();

    // Re-select Kessler (duplicate switched selection to the new copy) and remove Kessler + companion entry
    await fireEvent.click(screen.getByRole("button", { name: /npc\.kessler/i }));
    await fireEvent.click(screen.getByRole("button", { name: "Remove NPC" }));
    const remNpcDoc = nChange.mock.calls[1]![0] as { entries: Record<string, unknown> };
    expect(remNpcDoc.entries["npc.kessler"]).toBeUndefined();
    expect(remNpcDoc.entries["crew.kessler"]).toBeUndefined();
  });

  it("adds role-preset NPCs with companion contracts and renders clickable Dialogue QA Battery", async () => {
    const catalog = emptyCatalog();
    const doc = {
      manifest: { id: "tacsim.cast.ceres_freeport", version: 1, requires: [] },
      entries: {
        "npc.merchant_0": {
          kind: "npc",
          def: {
            name: "Starter Factor",
            tier: "minor",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c05_registry",
            profile: {
              persona: "Starter factor.",
              knows: ["Wholesale bids and storage hours."],
              does_not_know: ["Classified military cipher codes."],
              fallback: ["Ask the harbor desk."],
            },
          },
        },
      },
    };
    const onChange = vi.fn();
    render(NpcStudio, {
      documentJson: doc,
      catalog,
      rpc: null,
      onChange,
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    const battery = screen.getByTestId("npc-dialogue-battery");
    expect(battery.textContent).toContain("QA Battery: 3/3 (100%)");
    await fireEvent.click(screen.getByRole("button", { name: /Guardrail Refusal/i }));
    const probeInput = screen.getByLabelText("Dialogue probe question") as HTMLInputElement;
    expect(probeInput.value).toBe("Classified military cipher codes.");

    const presetSelect = screen.getByLabelText("Character role archetype preset") as HTMLSelectElement;
    await fireEvent.change(presetSelect, { target: { value: "dockyard_mechanic" } });
    await fireEvent.click(screen.getByRole("button", { name: "Add From Preset" }));

    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]![0] as {
      entries: Record<string, { kind: string; def: { room?: string } }>;
    };
    expect(updated.entries["npc.mechanic_1"]?.kind).toBe("npc");
    expect(updated.entries["npc.mechanic_1"]?.def.room).toBe("room.c05_registry");
    expect(updated.entries["crew.mechanic_1"]?.kind).toBe("crew_offer");
  });

  it("stamps chained quests from templates and auto-wires broken checkpoints against live catalog", async () => {
    const catalog = emptyCatalog();
    catalog.stations = [
      {
        pack_id: "neighborhood.stickney_yards",
        version: 4,
        latched_version: 4,
        rooms: [
          { id: "room.s01_berth", name: "Berth", zone: "hub", tags: [], details: ["berth plaque"] },
          { id: "room.s02_hall", name: "Hall", zone: "hub", tags: [], details: [] },
        ],
      },
    ];
    catalog.npcs = [
      {
        pack_id: "tacsim.cast.stickney_yards",
        entry_id: "npc.yard_chief",
        name: "Yard Chief",
        room_pack: "neighborhood.stickney_yards",
        room: "room.s01_berth",
        tier: "major",
        role: "station",
        interfaces: ["quest"],
        command_refs: ["+quest"],
        tags: [],
        quest_count: 1,
        code_bound: false,
        code_bindings: [],
        latched: false,
      },
    ];
    const doc = {
      manifest: { id: "tacsim.quests.stickney_ops", version: 1, requires: [] },
      entries: {
        "quest.intro": {
          kind: "quest",
          def: {
            npc: "npc.yard_chief",
            npc_pack: "neighborhood.stickney_yards",
            title: "Intro Run",
            introduction: "Start here.",
            completion: "Done.",
            prerequisite: "open",
            checkpoints: [
              {
                id: "step_1",
                title: "Broken Room",
                room_pack: "neighborhood.missing",
                room_entry: "room.nope",
                detail: "",
                instructions: "Check plaque.",
              },
            ],
          },
        },
      },
    };
    const onChange = vi.fn();
    render(QuestStudio, {
      packId: "tacsim.quests.stickney_ops",
      latchedVersion: null,
      documentJson: doc,
      catalog,
      rpc: null,
      onChange,
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    expect(screen.getByTestId("quest-pacing-pill").textContent).toContain("Pacing: 100%");
    await fireEvent.click(screen.getByRole("button", { name: "Auto-Wire Rooms" }));
    const wired = onChange.mock.calls[0]![0] as {
      entries: {
        "quest.intro": {
          def: { checkpoints: Array<{ room_pack: string; room_entry: string; detail: string }> };
        };
      };
    };
    expect(wired.entries["quest.intro"].def.checkpoints[0]?.room_pack).toBe("neighborhood.stickney_yards");
    expect(wired.entries["quest.intro"].def.checkpoints[0]?.room_entry).toBe("room.s01_berth");
    expect(wired.entries["quest.intro"].def.checkpoints[0]?.detail).toBe("berth plaque");

    const tplSelect = screen.getByLabelText("Quest template preset") as HTMLSelectElement;
    await fireEvent.change(tplSelect, { target: { value: "station_inspection" } });
    await fireEvent.click(screen.getByRole("button", { name: "Chain From Template" }));
    const chained = onChange.mock.calls[1]![0] as {
      entries: Record<
        string,
        { def: { prerequisite?: { completed?: { quest?: string } }; checkpoints: Array<{ room_entry: string }> } }
      >;
    };
    expect(chained.entries["quest.inspection_tour_1"]?.def.prerequisite?.completed?.quest).toBe(
      "tacsim.quests.stickney_ops/quest.intro",
    );
    expect(chained.entries["quest.inspection_tour_1"]?.def.checkpoints[0]?.room_entry).toBe(
      "room.s01_berth",
    );
  });

  it("displays Campaign Progression & Playtime telemetry and qualifies bare prerequisites in one click", async () => {
    const catalog = emptyCatalog();
    const doc = {
      manifest: { id: "tacsim.quests.ceres_arc", version: 1, kind: "quests" },
      entries: {
        "quest.intro": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            title: "Intro",
            destination: "ceres",
            introduction: "Start here.",
            completion: "Done.",
            checkpoints: [
              { id: "s1", title: "Inspect", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c05_registry", detail: "board", instructions: "Inspect board." },
            ],
          },
        },
        "quest.followup": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            prerequisite: { completed: { quest: "quest.intro" } },
            title: "Follow-up",
            destination: "ceres",
            introduction: "Trade goods.",
            completion: "Done.",
            checkpoints: [
              { id: "s2", title: "Trade", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c06_exchange", instructions: "Trade parts.", objective: { kind: "trade", origin: "ceres", destination: "stickney", commodity: "industrial_parts", quantity: 1 } },
            ],
          },
        },
      },
    };
    const onChange = vi.fn();
    render(QuestStudio, {
      packId: "tacsim.quests.ceres_arc",
      latchedVersion: null,
      documentJson: doc,
      catalog,
      rpc: null,
      onChange,
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    const simBar = screen.getByTestId("quest-campaign-sim");
    expect(simBar.textContent).toContain("Campaign 85%");
    expect(simBar.textContent).toContain("Critical Path 2 quests");
    await fireEvent.click(screen.getByRole("button", { name: "Qualify Bare Prereqs (1)" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const fixed = onChange.mock.calls[0]![0] as {
      entries: { "quest.followup": { def: { prerequisite: { completed: { quest: string } } } } };
    };
    expect(fixed.entries["quest.followup"].def.prerequisite.completed.quest).toBe(
      "tacsim.quests.ceres_arc/quest.intro",
    );
  });

  it("displays Charter Duty Coverage & Return Symmetry in NpcStudio and seeds missing duties/returns in one click", async () => {
    const catalog = emptyCatalog();
    let doc: JsonValue = {
      manifest: { id: "tacsim.charters.ceres_mix", version: 1, kind: "campaign_seed" },
      entries: {
        "npc.ilya": {
          kind: "npc",
          def: {
            name: "Ilya Mendes",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: ["+sortie"] },
          },
        },
        "crew.ilya": {
          kind: "crew_offer",
          def: {
            npc: "npc.ilya",
            terms: { schema: 1, port: "ceres", mission_scope: "subordinate_operator", duties: ["mining", "recovery"] },
          },
        },
        "npc.nadia": {
          kind: "npc",
          def: {
            name: "Nadia Okafor",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: ["+passage"] },
          },
        },
        "passenger.nadia": {
          kind: "passenger",
          def: {
            npc: "npc.nadia",
            origin: "ceres",
            destination: "stickney",
            opening_fare_minor: 30000,
            max_fare_minor: 50000,
            funding_minor: 55000,
          },
        },
      },
    };

    const { rerender } = render(NpcStudio, {
      documentJson: doc,
      catalog,
      rpc: null,
      onChange: (next) => {
        doc = next;
      },
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    const yieldBar = screen.getByTestId("charter-coverage-yield");
    expect(yieldBar.textContent).toContain("70% (Grade C)");
    expect(yieldBar.textContent).toContain("Duty Coverage 2/4 (50%)");
    expect(yieldBar.textContent).toContain("Return Symmetry 0%");

    await fireEvent.click(screen.getByRole("button", { name: "Seed Missing Duties & Returns" }));
    await rerender({
      documentJson: doc,
      catalog,
      rpc: null,
      onChange: (next) => {
        doc = next;
      },
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    const yieldAfter = screen.getByTestId("charter-coverage-yield");
    expect(yieldAfter.textContent).toContain("100% (Grade A)");
    expect(yieldAfter.textContent).toContain("Duty Coverage 4/4 (100%)");
    expect(yieldAfter.textContent).toContain("Return Symmetry 100%");
  });

  it("renders Catalog Cast Coverage Matrix strip inside NpcStudio (PR 253)", () => {
    const catalog = {
      ...emptyCatalog(),
      ports: [
        { id: "ceres", venue: "neighborhood.ceres_freeport", location: "ceres", area: "neighborhood.ceres_freeport", rooms: {}, orgs: [], vendors: [] },
        { id: "phobos", venue: "neighborhood.phobos_depot", location: "phobos", area: "neighborhood.phobos_depot", rooms: {}, orgs: [], vendors: [] },
      ],
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          name: "Ceres Freeport",
          version: 4,
          latched_version: 4,
          rooms: [{ id: "room.c01", name: "Berth", zone: "docks", tags: [], details: [] }],
        },
        {
          pack_id: "neighborhood.phobos_depot",
          name: "Phobos Depot",
          version: 1,
          latched_version: null,
          rooms: [{ id: "room.p01", name: "Dock", zone: "docks", tags: [], details: [] }],
        },
      ],
      npcs: [
        {
          pack_id: "tacsim.cast.ceres",
          entry_id: "npc.a",
          name: "Kessler",
          room_pack: "neighborhood.ceres_freeport",
          room: "room.c01",
          tier: "minor",
          role: "station" as const,
          interfaces: [],
          command_refs: [],
          tags: [],
          quest_count: 0,
          code_bound: false,
          code_bindings: [],
          latched: false,
        },
      ],
    };
    const doc: JsonValue = {
      manifest: { id: "tacsim.cast.ceres", version: 1, kind: "campaign_seed" },
      entries: {
        "npc.a": {
          kind: "npc",
          def: {
            name: "Kessler",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c01",
            tier: "minor",
            profile: { persona: "Harbor veteran keeping shift watch.", speech_style: "Dry.", fallback: ["Ready."] },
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

    const bar = screen.getByTestId("catalog-cast-coverage-bar");
    expect(bar.textContent).toContain("Catalog Cast Coverage:");
    expect(bar.textContent).toContain("1/2 stations staffed");
    expect(bar.textContent).toContain("1 unstaffed port(s)");
  });

  it("renders Catalog Quest Suite & Port Coverage bar inside QuestStudio across active and staged packs", () => {
    const catalog = {
      ...emptyCatalog(),
      ports: [
        { id: "ceres", venue: "Ceres Freeport", location: "ceres", area: "neighborhood.ceres_freeport", rooms: {}, orgs: [], vendors: ["v.c"] },
        { id: "vesta", venue: "Vesta Crucible", location: "vesta", area: "neighborhood.vesta", rooms: {}, orgs: [], vendors: [] },
      ],
      npcs: [
        {
          pack_id: "tacsim.cast.ceres",
          entry_id: "npc.oduya",
          name: "Oduya",
          room_pack: "neighborhood.ceres_freeport",
          room: "room.c01",
          tier: "major",
          role: "station" as const,
          interfaces: ["quest"],
          command_refs: ["+quest"],
          tags: [],
          quest_count: 1,
          code_bound: false,
          code_bindings: [],
          latched: false,
        },
      ],
    };
    const doc: JsonValue = {
      manifest: { id: "tacsim.quests.ceres_ops", version: 1, kind: "campaign_seed" },
      entries: {
        "quest.intro": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            prerequisite: "open",
            title: "Ceres Berth Intro",
            destination: "ceres",
            introduction: "Check in at Ceres.",
            completion: "Checked in.",
            checkpoints: [
              {
                id: "s1",
                title: "Check Registry",
                room_pack: "neighborhood.ceres_freeport",
                room_entry: "room.c01",
                instructions: "Visit registry.",
                objective: { kind: "observation" },
              },
            ],
          },
        },
      },
    };

    render(QuestStudio, {
      packId: "tacsim.quests.ceres_ops",
      latchedVersion: null,
      documentJson: doc,
      catalog,
      rpc: null,
      onChange: vi.fn(),
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    const bar = screen.getByTestId("catalog-quest-coverage-bar");
    expect(bar.textContent).toContain("Quest Suite Grade");
    expect(bar.textContent).toContain("1/2 ports (50%)");
    expect(bar.textContent).toContain("Missing pillars: trade, field_industry, survey");
  });
});
