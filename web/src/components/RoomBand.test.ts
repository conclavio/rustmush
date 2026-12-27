// @vitest-environment jsdom
//
// The two strips around the scene, mounted (doc 43 cut TS.19): the room band
// and the vitals strip. They replace the source probes `lib/roomband.test.ts`
// and `stores/unit.test.ts` carried for the halves a node test cannot render.

import { fireEvent, render, screen } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";

import ChannelTabs from "./ChannelTabs.svelte";
import ChannelView from "./ChannelView.svelte";
import RoomBand from "./RoomBand.svelte";
import VitalsStrip from "./VitalsStrip.svelte";
import type { GameApp } from "$lib/game.svelte";
import type { RoomView } from "$lib/proto";
import type { ChannelMeta } from "$lib/stores/channels.svelte";
import { buildFallbackDray, buildFallbackFreeport } from "$lib/tacsim/spatial";

const HALL: RoomView = {
  name: "The Hall",
  id: "#2",
  desc: [],
  contents: [],
  exits: [],
  zone: null,
};

function mountBand(roomView: RoomView): void {
  const app = {
    roomView,
    screens: { exits: new Map() },
    presence: { prune: vi.fn(), thinking: [], composing: [] },
  } as unknown as GameApp;
  render(RoomBand, { props: { app, onCmd: vi.fn() } });
}

describe("the room band's weather chip (I4-C20)", () => {
  it("shows the module's prose when it sent any", () => {
    mountBand({
      ...HALL,
      ambient: { weather: { state: "rain", icon: "rain", line: "Overhead: rain." } },
    });
    expect(screen.getByText(/Overhead: rain\./)).toBeTruthy();
  });

  it("falls back to the bare state, never an empty chip", () => {
    mountBand({ ...HALL, ambient: { weather: { state: "rain" } } });
    const chip = screen.getByTitle("rain");
    expect(chip.textContent?.trim()).toContain("rain");
  });
});

describe("the vitals strip", () => {
  it("names its subject visibly, not only as a tooltip", () => {
    // One feed can follow a viewer from subject to subject; a strip that
    // repoints without saying so reads as the old subject's gauges.
    const app = {
      vitals: {
        list: [
          {
            feed: "wod.vitals",
            frame: { subject: { id: "#9", name: "Mara" }, revision: 1, vitals: [] },
          },
        ],
      },
    } as unknown as GameApp;
    render(VitalsStrip, { props: { app } });
    const name = screen.getByText("Mara");
    expect(name.closest("[title]")?.getAttribute("title")).toBe("Mara");
    expect(name.hasAttribute("title")).toBe(false);
  });
});

describe("room band exit buttons submit safe goto commands", () => {
  it("prefixes goto on click and refuses control-character exit names", async () => {
    const onCmd = vi.fn();
    const roomView: RoomView = {
      ...HALL,
      exits: [
        { name: "North", aliases: ["n"] },
        { name: "@destroy me", aliases: [] },
        { name: "Bad\nQUIT", aliases: [] },
      ],
    };
    const app = {
      roomView,
      screens: { exits: new Map([["n", "North"]]) },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
    } as unknown as GameApp;
    render(RoomBand, { props: { app, onCmd } });

    await fireEvent.click(screen.getByRole("button", { name: /North/ }));
    await fireEvent.click(screen.getByRole("button", { name: "@destroy me" }));
    await fireEvent.click(screen.getByRole("button", { name: /Bad/ }));

    expect(onCmd.mock.calls).toEqual([["goto North"], ["goto @destroy me"]]);
  });

  it("P2-CLIENT-7: renders duplicate room exit names without each_key_duplicate crash", async () => {
    const onCmd = vi.fn();
    const roomView: RoomView = {
      ...HALL,
      exits: [
        { name: "North", aliases: ["n"] },
        { name: "North", aliases: [] },
        { name: "North", aliases: [] },
      ],
    };
    const app = {
      roomView,
      screens: { exits: new Map([["n", "North"]]) },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
    } as unknown as GameApp;

    render(RoomBand, { props: { app, onCmd } });
    const buttons = screen.getAllByRole("button", { name: /North/ });
    expect(buttons).toHaveLength(3);
    await fireEvent.click(buttons[1]!);
    expect(onCmd).toHaveBeenCalledWith("goto North");
  });

  it("highlights the exact next exit along the tracked quest shortest path", () => {
    const pack = buildFallbackFreeport();
    const rooms = [...pack.rooms.keys()];
    const startEntry = rooms[0]!;
    const targetEntry = rooms[rooms.length - 1]!;
    const firstOut = pack.exits.find((ex) => ex.fromRoom === startEntry || ex.toRoom === startEntry);
    expect(firstOut).toBeDefined();
    const onPathLabel =
      firstOut!.fromRoom === startEntry ? firstOut!.forwardLabel : firstOut!.reverseLabel;
    const onPathCmd =
      firstOut!.fromRoom === startEntry ? firstOut!.forwardCommand : firstOut!.reverseCommand;

    const roomView: RoomView = {
      ...HALL,
      name: pack.rooms.get(startEntry)!.name,
      exits: [
        { name: onPathLabel, aliases: [onPathCmd] },
        { name: "Side Closet", aliases: ["closet"] },
      ],
    };
    const app = {
      roomView,
      screens: { exits: new Map() },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
      quests: {
        roomMarkers: [],
        trackedKey: "q.walk",
        get trackedQuest() {
          return this.active[0] ?? null;
        },
        active: [
          {
            key: "q.walk",
            title: "Walk to Objective",
            nextRoomEntry: targetEntry,
            checkpoints: [],
          },
        ],
      },
      tacsim: {
        isAboardShip: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: startEntry,
        stationPack: pack,
      },
    } as unknown as GameApp;

    const { container } = render(RoomBand, { props: { app, onCmd: vi.fn() } });
    const highlighted = Array.from(container.querySelectorAll("button.exit.quest-exit"));
    expect(highlighted.length).toBeGreaterThanOrEqual(1);
    expect(highlighted[0]!.getAttribute("data-quest-exit")).toBe("true");
    expect(highlighted[0]!.getAttribute("title")).toContain("Quest route");
    const sideBtn = screen.getByRole("button", { name: "Side Closet" });
    expect(sideBtn.getAttribute("data-quest-exit")).toBeNull();
  });

  it("highlights the aboard-ship hatch leading to the Bridge when a destination quest is active", () => {
    const dray = buildFallbackDray("tacsim.unit.dray");
    const airlockEx = dray.exits.find((e) => e.from === "airlock" || e.to === "airlock");
    expect(airlockEx).toBeDefined();
    const hatchLabel =
      airlockEx!.from === "airlock" ? airlockEx!.forwardLabel : airlockEx!.reverseLabel;
    const hatchCmd =
      airlockEx!.from === "airlock" ? airlockEx!.forwardCommand : airlockEx!.reverseCommand;

    const roomView: RoomView = {
      ...HALL,
      name: "M/V Starling - Airlock",
      exits: [
        { name: hatchLabel, aliases: [hatchCmd] },
        { name: "Cycle Ashore", aliases: ["out"] },
      ],
    };
    const app = {
      roomView,
      screens: { exits: new Map() },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
      quests: {
        roomMarkers: [],
        trackedKey: "q.stickney",
        get trackedQuest() {
          return this.active[0] ?? null;
        },
        active: [
          {
            key: "q.stickney",
            title: "Run Metals to Stickney Yards",
            checkpoints: [
              {
                id: "sail_stickney",
                title: "Sail to Stickney Yards",
                instructions: "Run +ship/plan stickney",
                checked: false,
                liveReady: false,
              },
            ],
          },
        ],
      },
      tacsim: {
        isAboardShip: true,
        seatedAtBridgeHelm: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverShipCompartment: "airlock",
        shipTemplate: dray,
      },
    } as unknown as GameApp;

    const { container } = render(RoomBand, { props: { app, onCmd: vi.fn() } });
    const highlighted = Array.from(container.querySelectorAll("button.exit.quest-exit"));
    expect(highlighted).toHaveLength(1);
    expect(highlighted[0]!.getAttribute("title")).toContain("Quest route");
    expect(screen.getByRole("button", { name: "Cycle Ashore" }).getAttribute("data-quest-exit")).toBeNull();
  });

  it("prioritizes room NPC quest markers (turn-in -> offer -> in-progress) with role cues and opens NPC dialog", async () => {
    const openNpcDialog = vi.fn();
    const app = {
      roomView: HALL,
      screens: { exits: new Map() },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
      quests: {
        roomMarkers: [
          {
            npcId: "#31",
            npcName: "Silver Clerk",
            marker: "in_progress",
            symbol: "?",
            questKey: "q.wip",
            questTitle: "In Progress Job",
            category: "optional",
            questCount: 1,
          },
          {
            npcId: "#11",
            npcName: "Maren Halvorsen",
            marker: "available",
            symbol: "!",
            questKey: "q.offer",
            questTitle: "First Papers",
            category: "guided",
            questCount: 2,
          },
          {
            npcId: "#22",
            npcName: "Ilse Oduya-Brandt",
            marker: "turn_in",
            symbol: "?",
            questKey: "q.turnin",
            questTitle: "Stock the Locker",
            category: "guided",
            questCount: 1,
          },
        ],
        active: [],
        trackedKey: null,
        openNpcDialog,
      },
    } as unknown as GameApp;

    const { container } = render(RoomBand, { props: { app, onCmd: vi.fn() } });
    const btns = Array.from(container.querySelectorAll("button.qmarker"));
    expect(btns.map((b) => b.getAttribute("data-marker"))).toEqual([
      "turn_in",
      "available",
      "in_progress",
    ]);
    expect(btns[0]!.textContent).toContain("Ilse Oduya-Brandt");
    expect(btns[0]!.textContent).toContain("Turn In");
    expect(btns[1]!.textContent).toContain("Maren Halvorsen");
    expect(btns[1]!.textContent).toContain("Offer");
    expect(btns[1]!.textContent).toContain("×2");

    await fireEvent.click(btns[0]!);
    expect(openNpcDialog).toHaveBeenCalledWith("#22");
  });

  it("coalesces duplicate per-NPC room markers into one highest-priority pill with aggregated count and shows Board Ship exit chip at Berth Gallery", async () => {
    const onCmd = vi.fn();
    const ceres = buildFallbackFreeport();
    const berthView: RoomView = {
      id: "#19",
      name: "Visiting Berth Gallery",
      zone: null,
      desc: [],
      exits: [{ name: "Concourse", aliases: ["concourse", "out"] }],
      contents: [],
      ambient: {},
    };
    const app = {
      roomView: berthView,
      screens: { exits: new Map() },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
      quests: {
        roomMarkers: [
          {
            npcId: "#50",
            npcName: "Ilse Oduya-Brandt",
            marker: "in_progress",
            symbol: "?",
            questKey: "q.active",
            questTitle: "Active Check",
            category: "optional",
            questCount: 1,
          },
          {
            npcId: "#50",
            npcName: "Ilse Oduya-Brandt",
            marker: "available",
            symbol: "!",
            questKey: "q.offer",
            questTitle: "Locker & Tanks",
            category: "guided",
            questCount: 1,
          },
          {
            npcId: "#50",
            npcName: "Ilse Oduya-Brandt",
            marker: "turn_in",
            symbol: "?",
            questKey: "q.turnin",
            questTitle: "First Papers at the Registry",
            category: "guided",
            questCount: 1,
          },
        ],
        get trackedQuest() {
          return this.active[0] ?? null;
        },
        active: [
          {
            key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
            title: "Metals Down the Corridor",
            nextRoomEntry: "room.p07_receiving",
            checkpoints: [
              {
                id: "deliver_metals",
                title: "Buy 5 tonnes of metals at Ceres and deliver to Stickney",
                instructions: "Buy 5t metals and sell at Stickney.",
                roomEntry: "room.p07_receiving",
                checked: false,
                liveReady: false,
              },
            ],
          },
        ],
        trackedKey: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
        openNpcDialog: vi.fn(),
      },
      tacsim: {
        isAboardShip: false,
        seatedAtBridgeHelm: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: "room.c01_berth_gallery",
        stationPack: ceres,
        ambient: null,
        trade: {
          hullId: "#99",
          stowage: {
            cargoKg: 5000,
            cargoMaxKg: 100_000,
            cargoL: 1000,
            cargoMaxL: 120_000,
            propellantKg: 10_000,
            propellantMaxKg: 80_000,
            provisionsCrewDays: 10,
            provisionsMaxCrewDays: 120,
            cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5, unit: "u", massKg: 5000 }],
          },
        },
      },
    } as unknown as GameApp;

    const { container } = render(RoomBand, { props: { app, onCmd } });
    // Duplicate #50 markers coalesce cleanly into a single Turn In pill with ×3 count (no each_key_duplicate!)
    const markerBtns = Array.from(container.querySelectorAll("button.qmarker"));
    expect(markerBtns).toHaveLength(1);
    expect(markerBtns[0]!.getAttribute("data-marker")).toBe("turn_in");
    expect(markerBtns[0]!.textContent).toContain("Turn In");
    expect(markerBtns[0]!.textContent).toContain("×3");

    // Standing in Berth Gallery with 5/5t metals loaded renders a clickable ★ Board Ship exit pill
    const boardBtn = screen.getByRole("button", { name: /Board Ship/i });
    expect(boardBtn.getAttribute("data-quest-exit")).toBe("true");
    await fireEvent.click(boardBtn);
    expect(onCmd).toHaveBeenCalledWith("+ship/board");
    expect(markerBtns[0]!.getAttribute("title")).toContain("(+2 more)");
  });

  it("renders a clickable ★ Enter Vehicle Bay (+tv/bay in) exit chip when in Hold on Step 3 surface mining", async () => {
    const onCmd = vi.fn();
    const holdView: RoomView = {
      id: "#70",
      name: "Cargo Hold",
      zone: null,
      desc: [],
      exits: [{ name: "Passage", aliases: ["passage", "up"] }],
      contents: [],
      ambient: {},
    };
    const app = {
      roomView: holdView,
      screens: { exits: new Map() },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
      quests: {
        roomMarkers: [],
        get trackedQuest() {
          return this.active[0] ?? null;
        },
        active: [
          {
            key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
            title: "Scan, Sound, and Mine a Landing Site",
            nextRoomEntry: "room.c07_exchange",
            checkpoints: [
              {
                id: "scan_landing_site",
                title: "Surface scan",
                instructions: "Run +tv/1 scan go.",
                roomEntry: "",
                checked: false,
                liveReady: false,
              },
            ],
          },
        ],
        trackedKey: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
        openNpcDialog: vi.fn(),
      },
      tacsim: {
        isAboardShip: true,
        seatedAtBridgeHelm: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverShipCompartment: "hold",
        ambient: { docked: false, port: "", settledPad: true },
        shipTemplate: {
          compartments: new Map([
            ["hold", { id: "hold", name: "Cargo Hold" }],
            ["bay", { id: "bay", name: "Vehicle Bay" }],
          ]),
          exits: [
            {
              from: "hold",
              to: "bay",
              forwardCommand: "+tv/bay in",
              reverseCommand: "+tv/bay out",
              isStaticAction: true,
            },
          ],
        },
      },
    } as unknown as GameApp;

    render(RoomBand, { props: { app, onCmd } });
    const bayBtn = screen.getByRole("button", { name: /Enter Vehicle Bay/i });
    expect(bayBtn.getAttribute("data-quest-exit")).toBe("true");
    await fireEvent.click(bayBtn);
    expect(onCmd).toHaveBeenCalledWith("+tv/bay in");
  });

  it("tie-breaks guided tour markers ahead of optional markers at equal urgency and shows Step n/8 badges", () => {
    const onCmd = vi.fn();
    const view: RoomView = {
      id: "#12",
      name: "Arrivals Deck",
      zone: null,
      desc: [],
      exits: [],
      contents: [],
      ambient: {},
    };
    const app = {
      roomView: view,
      screens: { exits: new Map() },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
      quests: {
        roomMarkers: [
          {
            npcId: "#88",
            npcName: "Dockside Broker",
            marker: "available",
            symbol: "!",
            questKey: "tacsim.quests.side/quest.side_errand",
            questTitle: "Optional Dockside Errand",
            category: "optional",
            questCount: 1,
          },
          {
            npcId: "#42",
            npcName: "Maren Halvorsen",
            marker: "available",
            symbol: "!",
            questKey: "tacsim.quests.side/quest.extra_shift",
            questTitle: "Extra Shift",
            category: "optional",
            questCount: 1,
          },
          {
            npcId: "#42",
            npcName: "Maren Halvorsen",
            marker: "available",
            symbol: "!",
            questKey: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
            questTitle: "First Papers at the Registry",
            category: "guided",
            questCount: 1,
          },
        ],
        active: [],
        trackedKey: null,
        openNpcDialog: vi.fn(),
      },
      tacsim: null,
    } as unknown as GameApp;

    const { container } = render(RoomBand, { props: { app, onCmd } });
    const markerBtns = Array.from(container.querySelectorAll("button.qmarker"));
    expect(markerBtns).toHaveLength(2);
    // Guided Step 1/8 offer sorts ahead of optional Dockside Broker at equal 'available' urgency
    // and wins the per-NPC tie-break on Maren Halvorsen (#42) with ×2 count.
    expect(markerBtns[0]!.textContent).toContain("Maren Halvorsen");
    expect(markerBtns[0]!.textContent).toContain("Offer");
    expect(markerBtns[0]!.textContent).toContain("Step 1/8");
    expect(markerBtns[0]!.textContent).toContain("×2");
    expect(markerBtns[0]!.getAttribute("title")).toContain("First Papers at the Registry");
    expect(markerBtns[0]!.getAttribute("title")).toContain("[Step 1/8]");
    expect(markerBtns[0]!.getAttribute("title")).toContain("(+1 more)");

    expect(markerBtns[1]!.textContent).toContain("Dockside Broker");
    expect(markerBtns[1]!.textContent).not.toContain("Step ");
  });

  it("renders a clickable between-steps Next Guided pill or Corridor Captain 8/8 mastery pill when no room markers are present", async () => {
    const openLog = vi.fn();
    const betweenApp = {
      roomView: HALL,
      screens: { exits: new Map() },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
      quests: {
        roomMarkers: [],
        active: [],
        trackedKey: null,
        nextGuidedOffer: {
          step: 2,
          key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
          shortLabel: "Stock Locker & Tanks",
          giverLabel: "Ilse",
          giverRoomEntry: "room.c05_registry",
          giverRoomName: "Registry & Co-op Desk",
          locationLabel: "Ceres Freeport",
          status: "available",
        },
        guidedTourProgress: { completed: 1, total: 8, currentStep: 2, allDone: false },
        openLog,
      },
      tacsim: null,
    } as unknown as GameApp;

    const first = render(RoomBand, { props: { app: betweenApp, onCmd: vi.fn() } });
    const nextBtn = screen.getByRole("button", { name: "next guided quest step" });
    expect(nextBtn.textContent).toContain("Next: Ilse");
    expect(nextBtn.textContent).toContain("Registry & Co-op Desk");
    expect(nextBtn.textContent).toContain("Step 2/8");
    await fireEvent.click(nextBtn);
    expect(openLog).toHaveBeenCalledWith("completed");
    first.unmount();

    // B-340: a passenger or a hand for hire in the room is no quest, and the tour comes before another offer.
    const marked = (marker: string, symbol: string) =>
      ({
        ...betweenApp,
        quests: {
          ...betweenApp.quests,
          roomMarkers: [{ npcId: "#31", npcName: "Leila", marker, symbol, questKey: "", questTitle: "", category: "service", questCount: 1 }],
        },
      }) as unknown as GameApp;
    for (const [marker, symbol] of [
      ["passenger", "$"],
      ["crew_hire", "#"],
      ["available", "!"],
    ] as const) {
      const room = render(RoomBand, { props: { app: marked(marker, symbol), onCmd: vi.fn() } });
      expect(screen.queryByRole("button", { name: "next guided quest step" }), marker).not.toBeNull();
      room.unmount();
    }

    const masterApp = {
      ...betweenApp,
      quests: {
        roomMarkers: [],
        active: [],
        trackedKey: null,
        nextGuidedOffer: null,
        guidedTourProgress: { completed: 8, total: 8, currentStep: null, allDone: true },
        openLog,
      },
    } as unknown as GameApp;
    const second = render(RoomBand, { props: { app: masterApp, onCmd: vi.fn() } });
    const masterBtn = screen.getByRole("button", { name: "guided tour mastered" });
    expect(masterBtn.textContent).toContain("Corridor Captain");
    expect(masterBtn.textContent).toContain("8/8");
    await fireEvent.click(masterBtn);
    expect(openLog).toHaveBeenCalledTimes(2);
    second.unmount();

    const cleanApp = {
      ...betweenApp,
      quests: {
        roomMarkers: [],
        active: [],
        trackedKey: null,
        nextGuidedOffer: null,
        guidedTourProgress: null,
        openLog,
      },
    } as unknown as GameApp;
    const third = render(RoomBand, { props: { app: cleanApp, onCmd: vi.fn() } });
    expect(third.container.querySelectorAll("button.qmarker")).toHaveLength(0);
    third.unmount();
  });
});

describe("channel colorHex inline style sanitization", () => {
  function makeChan(name: string, colorHex: string | null): ChannelMeta {
    return {
      name,
      alias: name.toLowerCase(),
      title: null,
      gagged: false,
      colorHex,
      seq: 0,
      readSeq: 0,
      loud: false,
      logged: false,
      ic: false,
      epoch: null,
    };
  }

  it("ChannelTabs allows valid hex colors and strips CSS injection payloads", () => {
    const valid = makeChan("Public", "#d1a458");
    const shortHex = makeChan("Short", "#0fa");
    const hostile = makeChan("Evil", "#ff0; background-image: url(https://evil.example)");
    const app = {
      channels: {
        active: null,
        totalUnread: 0,
        channelsWhere: (ic: boolean) => (ic ? [] : [valid, shortHex, hostile]),
        unreadOf: () => 0,
        activate: vi.fn(),
      },
      openChannelTab: vi.fn(),
    } as unknown as GameApp;

    const { container } = render(ChannelTabs, { props: { app } });
    const chips = Array.from(container.querySelectorAll(".chip"));
    expect(chips).toHaveLength(3);
    expect(chips[0]!.getAttribute("style")).toContain("background");
    expect(chips[1]!.getAttribute("style")).toContain("background");
    expect(chips[2]!.getAttribute("style") ?? "").toBe("");
  });

  it("ChannelView allows valid hex colors and strips CSS injection payloads", () => {
    const hostile = makeChan("Evil", "red; position:fixed");
    const app = {
      channels: {
        byName: () => hostile,
        messagesOf: () => [],
      },
      loadOlderChannel: vi.fn(),
      channelSend: vi.fn(),
    } as unknown as GameApp;

    const { container, unmount } = render(ChannelView, {
      props: { app, channel: "Evil", onCmd: vi.fn() },
    });
    const heading = container.querySelector(".head strong");
    expect(heading?.getAttribute("style") ?? "").toBe("");
    unmount();

    const safe = makeChan("Safe", "#8cc265");
    const appSafe = {
      channels: {
        byName: () => safe,
        messagesOf: () => [],
      },
      loadOlderChannel: vi.fn(),
      channelSend: vi.fn(),
    } as unknown as GameApp;
    const res = render(ChannelView, {
      props: { app: appSafe, channel: "Safe", onCmd: vi.fn() },
    });
    expect(res.container.querySelector(".head strong")?.getAttribute("style")).toContain("color");
  });
});

describe("RoomBand Step 3 rig-recovery guard", () => {
  it("shows a turn-in as the server marks it and flips the bay exit chip to recover until mined ore is stowed", () => {
    const ownStowage = {
      cargoKg: 0,
      propellantKg: 10_000,
      provisionsCrewDays: 10,
      cargoLines: [] as Array<{ good: string; label: string; qty: number }>,
    };
    const app = {
      roomView: HALL,
      screens: { exits: new Map() },
      presence: { prune: vi.fn(), thinking: [], composing: [] },
      quests: {
        trackedKey: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
        roomMarkers: [
          {
            npcId: "#31",
            npcName: "Rosalind Qureshi-Mbeki",
            marker: "turn_in" as const,
            symbol: "?" as const,
            questKey: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
            questTitle: "Scan, Sound, and Mine a Landing Site",
            category: "guided",
            questCount: 1,
          },
        ],
        get trackedQuest() {
          return this.active[0] ?? null;
        },
        active: [
          {
            key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
            title: "Scan, Sound, and Mine a Landing Site",
            readyToFinish: true,
            canFinishNow: false,
            rigOut: 1,
            checkpoints: [
              { id: "scan_landing_site", title: "Scan", instructions: "", checked: true, liveReady: true },
              { id: "sound_mineral_pocket", title: "Sound", instructions: "", checked: true, liveReady: true },
              { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "", checked: true, liveReady: true },
            ],
          },
        ],
        openNpcDialog: vi.fn(),
      },
      tacsim: {
        isAboardShip: false,
        seatedAtBridgeHelm: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: "room.c07_exchange",
        serverShipCompartment: "hold",
        stationPack: buildFallbackFreeport(),
        shipTemplate: {
          compartments: new Map([
            ["hold", { id: "hold", name: "Cargo Hold" }],
            ["bay", { id: "bay", name: "Vehicle Bay" }],
          ]),
          exits: [
            {
              from: "hold",
              to: "bay",
              forwardCommand: "+tv/bay in",
              reverseCommand: "+tv/bay out",
              isStaticAction: true,
            },
          ],
        },
        ambient: { ownStowage, stowage: null, docked: true, settledPad: false, port: "ceres" },
        trade: { hullId: "#99", stowage: ownStowage },
      },
    } as unknown as GameApp;

    // 1. Aboard ship in Cargo Hold with 0t ore -> Enter Vehicle Bay chip renders crimson data-recover="true"
    (app.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = true;
    (app.tacsim as unknown as { ambient: { settledPad: boolean; docked: boolean } }).ambient.settledPad = true;
    (app.tacsim as unknown as { ambient: { settledPad: boolean; docked: boolean } }).ambient.docked = false;
    const holdView = render(RoomBand, { props: { app, onCmd: vi.fn() } });
    const bayChip = holdView.container.querySelector('button.exit.quest-exit[data-recover="true"]') as HTMLButtonElement;
    expect(bayChip).toBeTruthy();
    expect(bayChip.textContent).toContain("Enter Vehicle Bay (Recover)");
    holdView.unmount();

    // 2. At the Exchange with an empty hold, Rosalind still takes the quest
    (app.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = false;
    const ready = render(RoomBand, { props: { app, onCmd: vi.fn() } });
    const turnInBtn = ready.container.querySelector("button.qmarker") as HTMLButtonElement;
    expect(turnInBtn.getAttribute("data-marker")).toBe("turn_in");
    expect(turnInBtn.textContent).toContain("Turn In");
    ready.unmount();
  });

  it("Wave KN: disables ship compartment exits during active 6-DOF docking and hides Cycle Ashore when wrecked or under way", async () => {
    const onCmd = vi.fn();
    const bridgeView: RoomView = {
      id: "#71",
      name: "Drift Kestrel — Bridge",
      zone: null,
      desc: [],
      exits: [{ name: "Aft", aliases: ["aft"] }],
      contents: [],
      ambient: {},
    };
    const makeShipApp = (opts: { docking?: boolean; hullPct?: number; underway?: boolean }) =>
      ({
        roomView: bridgeView,
        screens: { exits: new Map() },
        presence: { prune: vi.fn(), thinking: [], composing: [] },
        picture: {
          spaceMode: opts.docking ? "docking" : null,
          spaceDockingData: opts.docking ? { active: true } : null,
        },
        quests: {
          roomMarkers: [],
          get trackedQuest() {
            return this.active[0] ?? null;
          },
          active: [
            {
              key: "tacsim.quests.guided_onboarding/quest.guide_01_first_berth",
              title: "First Berth",
              nextRoomEntry: "room.c07_exchange",
              checkpoints: [],
            },
          ],
          trackedKey: "tacsim.quests.guided_onboarding/quest.guide_01_first_berth",
          openNpcDialog: vi.fn(),
        },
        tacsim: {
          isAboardShip: true,
          seatedAtBridgeHelm: false,
          view3dOpen: false,
          physicalLocationKey: null,
          serverShipCompartment: "airlock",
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          trade: {
            hullId: "#99",
            voyage: opts.underway ? { status: "under_way", destination: "Stickney Yards" } : null,
          },
          ambient: { docked: !opts.underway, port: "ceres", settledPad: false },
          shipTemplate: {
            compartments: new Map([
              ["bridge", { id: "bridge", name: "Bridge" }],
              ["airlock", { id: "airlock", name: "Airlock" }],
            ]),
            exits: [],
          },
        },
      }) as unknown as GameApp;

    // 1. Active 6-DOF docking disables ship exits and suppresses Cycle Ashore
    const rDock = render(RoomBand, { props: { app: makeShipApp({ docking: true }), onCmd } });
    const aftBtn = screen.getByRole("button", { name: "Aft" }) as HTMLButtonElement;
    expect(aftBtn.disabled).toBe(true);
    expect(aftBtn.title).toContain("6-DOF docking approach active");
    await fireEvent.click(aftBtn);
    expect(onCmd).not.toHaveBeenCalled();
    expect(screen.queryByRole("button", { name: /Cycle Ashore/i })).toBeNull();
    rDock.unmount();

    // 2. Wrecked hull suppresses Cycle Ashore while outside docking
    const rWreck = render(RoomBand, { props: { app: makeShipApp({ hullPct: 0 }), onCmd } });
    expect(screen.queryByRole("button", { name: /Cycle Ashore/i })).toBeNull();
    expect((screen.getByRole("button", { name: "Aft" }) as HTMLButtonElement).disabled).toBe(false);
    rWreck.unmount();

    // 3. Under way suppresses Cycle Ashore
    const rWay = render(RoomBand, { props: { app: makeShipApp({ underway: true }), onCmd } });
    expect(screen.queryByRole("button", { name: /Cycle Ashore/i })).toBeNull();
    rWay.unmount();
  });
});
