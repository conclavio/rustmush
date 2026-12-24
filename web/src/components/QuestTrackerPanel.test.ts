// @vitest-environment jsdom

import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

import QuestTrackerPanel from "./QuestTrackerPanel.svelte";
import type { GameApp } from "$lib/game.svelte";
import { GUIDED_TOUR_KEYS, QuestsStore } from "$lib/stores/quests.svelte";
import { buildFallbackDray, buildFallbackFreeport } from "$lib/tacsim/spatial";

describe("QuestTrackerPanel route step, guided tour pill, and quick-accept", () => {
  it("shows Tour progress pill and 1-click Walk route button along shortest station path", async () => {
    const quests = new QuestsStore();
    const pack = buildFallbackFreeport();
    const rooms = [...pack.rooms.keys()];
    const startEntry = rooms[0]!;
    const destEntry = rooms[rooms.length - 1]!;

    quests.applyFrame({
      schema: 1,
      room_id: "#10",
      room_name: pack.rooms.get(startEntry)!.name,
      room_markers: [],
      available: [],
      completed: [
        { key: GUIDED_TOUR_KEYS[0], title: "First Papers" },
      ],
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          next_step: "Walk to Exchange to buy provisions",
          next_room_entry: destEntry,
          next_room_name: pack.rooms.get(destEntry)!.name,
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy 10 provisions",
              room_entry: destEntry,
              room_name: pack.rooms.get(destEntry)!.name,
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const onCmd = vi.fn();
    const app = {
      quests,
      tacsim: {
        isAboardShip: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: startEntry,
        stationPack: pack,
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    render(QuestTrackerPanel, { props: { app, onCmd } });

    expect(screen.getByRole("button", { name: "Tour 1/7" })).toBeTruthy();
    const walkBtn = screen.getByRole("button", { name: /^Walk → / });
    await fireEvent.click(walkBtn);
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(String(onCmd.mock.calls[0]![0]).toLowerCase().startsWith("goto ")).toBe(true);
  });

  it("offers 1-click Accept Quest alongside Open Quest Dialog for room offers", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#10",
      room_name: "Port Watch Arrivals",
      room_markers: [],
      active: [],
      completed: [],
      available: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers",
          giver_id: "#99",
          giver_name: "Maren Halvorsen",
          accept_cmd: "+quest/accept #99 tok123",
          checkpoints: [],
        },
      ],
    });

    const onCmd = vi.fn();
    const app = { quests, tacsim: null } as unknown as GameApp;
    render(QuestTrackerPanel, { props: { app, onCmd } });

    expect(screen.getByText("Tour 0/7")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Accept Quest" }));
    expect(onCmd).toHaveBeenCalledWith("+quest/accept #99 tok123");
  });

  it("renders Corridor Captain mastery strip once all 7 guided quests are complete", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#22",
      room_name: "Service Counter",
      room_markers: [],
      active: [],
      available: [],
      completed: GUIDED_TOUR_KEYS.map((key, i) => ({ key, title: `Step ${i + 1}` })),
    });

    const app = { quests, tacsim: null } as unknown as GameApp;
    render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });

    const section = screen.getByLabelText("Guided tour complete");
    expect(section.textContent).toContain("Corridor Captain");
    expect(section.textContent).toContain("(7/7)");
    await fireEvent.click(screen.getByRole("button", { name: "Completed (7)" }));
    expect(quests.logOpen).toBe(true);
    expect(quests.logTab).toBe("completed");
  });

  it("guides aboard-ship players from airlock to bridge for flight quests and hold to vehicle bay for mining", async () => {
    const quests = new QuestsStore();
    const drayP = buildFallbackDray("tacsim.unit.dray_p");
    if (!drayP.compartments.has("bay")) {
      drayP.compartments.set("bay", {
        id: "bay",
        name: "Vehicle Bay",
        shortDesc: "Two-rig bay",
        desc: "",
        localCenter: { x: 0, y: -3.6, z: -20 },
        localSize: { x: 9, y: 3.6, z: 11 },
        details: {},
      });
      drayP.exits.push({
        from: "hold",
        to: "bay",
        forwardLabel: "Vehicle Bay",
        forwardCommand: "+tv/bay in",
        reverseLabel: "Cargo Hold",
        reverseCommand: "+tv/bay out",
        isStaticAction: true,
      });
    }

    // 1. Flight destination quest aboard ship in airlock -> guides toward Bridge (2 hops via Passage)
    quests.applyFrame({
      schema: 1,
      room_id: "#50",
      room_name: "M/V Starling - Airlock",
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_step: "Sail to Stickney Yards (+ship/plan stickney)",
          checkpoints: [
            {
              id: "sail_stickney",
              title: "Sail to Stickney Yards",
              instructions: "Run +ship/plan stickney and depart.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const onCmd = vi.fn();
    const appFlight = {
      quests,
      tacsim: {
        isAboardShip: true,
        seatedAtBridgeHelm: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverShipCompartment: "airlock",
        shipTemplate: drayP,
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    const first = render(QuestTrackerPanel, { props: { app: appFlight, onCmd } });
    const bridgeWalk = screen.getByRole("button", { name: /^Walk → / });
    await fireEvent.click(bridgeWalk);
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(String(onCmd.mock.calls[0]![0]).toLowerCase().startsWith("goto ")).toBe(true);
    first.unmount();

    // 2. Surface mining quest aboard Dray-P in cargo hold -> guides directly into Vehicle Bay (+tv/bay in)
    quests.applyFrame({
      schema: 1,
      room_id: "#54",
      room_name: "M/V Starling - Cargo Hold",
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan and Mine Carbon Ore",
          next_step: "Launch rig and run +tv/1 scan go",
          checkpoints: [
            {
              id: "scan_site",
              title: "Run surface scan",
              instructions: "Run +tv/1 scan go.",
              checked: false,
              live_ready: false,
            },
            {
              id: "mine_carbon_ore",
              title: "Mine 1t carbon ore",
              instructions: "Run +tv/1 mine go.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const onCmdMine = vi.fn();
    const appMine = {
      quests,
      tacsim: {
        isAboardShip: true,
        seatedAtBridgeHelm: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverShipCompartment: "hold",
        shipTemplate: drayP,
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    render(QuestTrackerPanel, { props: { app: appMine, onCmd: onCmdMine } });
    expect(screen.getByText("Step 6/7")).toBeTruthy();
    const bayBtn = screen.getByRole("button", { name: /^Enter Vehicle Bay$/i });
    await fireEvent.click(bayBtn);
    expect(onCmdMine).toHaveBeenCalledWith("+tv/bay in");
  });

  it("guides cross-port quests to Berth Gallery (+ship/board) and docked ships to Airlock (+ship/leave)", async () => {
    const quests = new QuestsStore();
    const ceres = buildFallbackFreeport();
    const dray = buildFallbackDray("tacsim.unit.dray");
    const berthEntry = [...ceres.rooms.keys()].find((k) => k.includes("berth_gallery"))!;
    const otherEntry = [...ceres.rooms.keys()].find((k) => k !== berthEntry)!;

    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: ceres.rooms.get(otherEntry)!.name,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_step: "Sell 5t metals at Stickney Yards",
          next_room_entry: "room.p07_receiving",
          next_room_name: "Receiving & Customs",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney Yards",
              instructions: "Fly to Stickney (+ship/plan stickney) and sell metals.",
              room_entry: "room.p07_receiving",
              room_name: "Receiving & Customs",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    // 1. Ashore on Ceres outside Berth Gallery -> walks toward Berth Gallery
    const onCmdWalk = vi.fn();
    const r1 = render(QuestTrackerPanel, {
      props: {
        app: {
          quests,
          tacsim: {
            isAboardShip: false,
            view3dOpen: false,
            physicalLocationKey: null,
            serverStationRoomEntry: otherEntry,
            stationPack: ceres,
          },
          focusComposer: vi.fn(),
        } as unknown as GameApp,
        onCmd: onCmdWalk,
      },
    });
    const walkToBerth = screen.getByRole("button", { name: /^Walk → / });
    await fireEvent.click(walkToBerth);
    expect(String(onCmdWalk.mock.calls[0]![0]).toLowerCase().startsWith("goto ")).toBe(true);
    r1.unmount();

    // 2. Ashore at Ceres Berth Gallery -> 1-click Board Ship (+ship/board)
    const onCmdBoard = vi.fn();
    const r2 = render(QuestTrackerPanel, {
      props: {
        app: {
          quests,
          tacsim: {
            isAboardShip: false,
            view3dOpen: false,
            physicalLocationKey: null,
            serverStationRoomEntry: berthEntry,
            stationPack: ceres,
          },
          focusComposer: vi.fn(),
        } as unknown as GameApp,
        onCmd: onCmdBoard,
      },
    });
    await fireEvent.click(screen.getByRole("button", { name: /Board Ship/i }));
    expect(onCmdBoard).toHaveBeenCalledWith("+ship/board");
    r2.unmount();

    // 3. Aboard ship docked at Stickney on Bridge -> routes toward Airlock
    const onCmdToLock = vi.fn();
    const r3 = render(QuestTrackerPanel, {
      props: {
        app: {
          quests,
          tacsim: {
            isAboardShip: true,
            seatedAtBridgeHelm: false,
            view3dOpen: false,
            physicalLocationKey: null,
            serverShipCompartment: "bridge",
            shipTemplate: dray,
            ambient: { docked: true, port: "stickney" },
          },
          focusComposer: vi.fn(),
        } as unknown as GameApp,
        onCmd: onCmdToLock,
      },
    });
    const walkLock = screen.getByRole("button", { name: /^Walk → / });
    await fireEvent.click(walkLock);
    expect(String(onCmdToLock.mock.calls[0]![0]).toLowerCase().startsWith("goto ")).toBe(true);
    r3.unmount();

    // 4. Aboard ship docked at Stickney in Airlock -> 1-click Cycle Ashore (+ship/leave)
    const onCmdLeave = vi.fn();
    render(QuestTrackerPanel, {
      props: {
        app: {
          quests,
          tacsim: {
            isAboardShip: true,
            seatedAtBridgeHelm: false,
            view3dOpen: false,
            physicalLocationKey: null,
            serverShipCompartment: "airlock",
            shipTemplate: dray,
            ambient: { docked: true, port: "stickney" },
          },
          focusComposer: vi.fn(),
        } as unknown as GameApp,
        onCmd: onCmdLeave,
      },
    });
    await fireEvent.click(screen.getByRole("button", { name: /Cycle Ashore/i }));
    expect(onCmdLeave).toHaveBeenCalledWith("+ship/leave");
  });

  it("cycles multiple active quests directly on the HUD tracker and shows simultaneous room offers", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#18",
      room_name: "Registry & Co-op Desk",
      room_markers: [
        {
          npc_id: "#42",
          npc_name: "Ilse Oduya-Brandt",
          marker: "available",
          symbol: "!",
          quest_key: GUIDED_TOUR_KEYS[1],
          quest_title: "Stock the Locker and Tanks",
        },
      ],
      active: [
        {
          key: "q.first",
          title: "First Active Quest",
          next_step: "Finish step A",
          checkpoints: [],
        },
        {
          key: "q.second",
          title: "Second Active Quest",
          next_step: "Finish step B",
          checkpoints: [],
        },
      ],
      available: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          giver_id: "#42",
          giver_name: "Ilse Oduya-Brandt",
          accept_cmd: "+quest/accept #42 tok",
          checkpoints: [],
        },
      ],
    });

    const app = { quests, tacsim: null } as unknown as GameApp;
    render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });

    expect(screen.getByRole("button", { name: "First Active Quest" })).toBeTruthy();
    const cycleBtn = screen.getByRole("button", { name: "1/2 ▸" });
    await fireEvent.click(cycleBtn);
    expect(quests.trackedKey).toBe("q.second");
    expect(screen.getByRole("button", { name: "Second Active Quest" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "2/2 ▸" })).toBeTruthy();

    const offerPill = screen.getByRole("button", { name: "[!] 1 offer here" });
    await fireEvent.click(offerPill);
    expect(quests.dialogOpen).toBe(true);
    expect(quests.dialogNpcId).toBe("#42");
  });

  it("shows Next Guided Step locator and 1-click Walk breadcrumb between completed steps", async () => {
    const quests = new QuestsStore();
    const pack = buildFallbackFreeport();
    quests.applyFrame({
      schema: 1,
      room_id: "#12",
      room_name: "Port Watch Arrivals",
      room_markers: [],
      completed: [
        { key: GUIDED_TOUR_KEYS[0], title: "First Papers at the Registry" },
      ],
      active: [],
      available: [],
    });

    const onCmd = vi.fn();
    const app = {
      quests,
      tacsim: {
        isAboardShip: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: "room.c03_arrivals",
        stationPack: pack,
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    render(QuestTrackerPanel, { props: { app, onCmd } });

    expect(screen.getByText(/Next Guided \(2\/7\):/)).toBeTruthy();
    expect(screen.getByText(/Ilse Oduya-Brandt/)).toBeTruthy();
    const walkBtn = screen.getByRole("button", { name: /Walk →/i });
    await fireEvent.click(walkBtn);
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(onCmd.mock.calls[0]![0]).toMatch(/^goto /i);
  });

  it("displays live multi-item Step 2 hold progress and Step 5 refit check directly on the HUD tracker", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#17",
      room_name: "Exchange Hall",
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          next_step: "Buy 5t propellant at Exchange",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy 10 provisions",
              instructions: "Buy 10 provisions at the Chandlery.",
              checked: false,
              live_ready: false,
            },
            {
              id: "buy_propellant",
              title: "Buy 5t propellant",
              instructions: "Buy 5 tonnes of propellant at the Exchange.",
              checked: false,
              live_ready: false,
            },
          ],
        },
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          next_step: "Run +coop/refit prospector",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit your Dray into a Dray-P prospector",
              instructions: "Empty hold and run +coop/refit prospector.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const app = {
      quests,
      tacsim: {
        isAboardShip: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: "room.c07_exchange",
        stationPack: buildFallbackFreeport(),
        ambient: {
          ownStowage: {
            cargoKg: 0,
            propellantKg: 2000,
            provisionsCrewDays: 10,
            cargoLines: [],
          },
        },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    const first = render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });
    const holdStrip = screen.getByLabelText("Tracked quest hold readiness");
    expect(holdStrip.textContent).toContain("[HOLD]");
    expect(holdStrip.textContent).toContain("PROPELLANT: 2/5 t");
    expect(holdStrip.textContent).toContain("PROVISIONS 10/10d OK");
    first.unmount();

    // Switch tracked quest to Step 5 refit with provisions still loaded -> [READY] (stores & tank stay aboard)
    quests.track(GUIDED_TOUR_KEYS[4]!);
    const rReady = render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });
    const refitStrip = screen.getByLabelText("Tracked quest hold readiness");
    expect(refitStrip.textContent).toContain("[READY]");
    expect(refitStrip.textContent).toContain("Stores 10d OK");
    rReady.unmount();

    // With leftover cargo -> [REFIT CHECK]
    app.tacsim.ambient.ownStowage = {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 2000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2, unit: "t", massKg: 2000 }],
    };
    render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });
    const blockedStrip = screen.getByLabelText("Tracked quest hold readiness");
    expect(blockedStrip.textContent).toContain("[REFIT CHECK]");
    expect(blockedStrip.textContent).toContain("Cargo 2.0t");
  });

  it("alerts when a non-tracked active quest is ready to turn in here with 1-click completion", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Co-op Registry",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Run Metals to Stickney",
          next_step: "Buy 5t metals at Exchange",
          can_finish_now: false,
          checkpoints: [],
        },
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          next_step: "Turn in to Ilse",
          can_finish_now: true,
          ready_to_finish: true,
          turn_in_here: true,
          finish_cmd: "+quest/complete #41 tok_done",
          checkpoints: [],
        },
      ],
    });

    const onCmd = vi.fn();
    const app = { quests, tacsim: null } as unknown as GameApp;
    render(QuestTrackerPanel, { props: { app, onCmd } });

    const readyPill = screen.getByRole("button", {
      name: "[?] Turn In: Stock the Locker and Tanks",
    });
    await fireEvent.click(readyPill);
    expect(onCmd).toHaveBeenCalledWith("+quest/complete #41 tok_done");
  });

  it("prioritizes guided offers ahead of optional offers and shows (+N more) and All Offers", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#10",
      room_name: "Port Watch Arrivals",
      room_markers: [],
      active: [],
      completed: [],
      available: [
        {
          key: "quest.side_patrol",
          title: "Optional Dock Sweep",
          category: "optional",
          giver_id: "#88",
          giver_name: "Harbor Clerk",
          accept_cmd: "+quest/accept #88 side_tok",
          checkpoints: [],
        },
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers",
          category: "guided",
          giver_id: "#99",
          giver_name: "Maren Halvorsen",
          accept_cmd: "+quest/accept #99 guided_tok",
          checkpoints: [],
        },
      ],
    });

    const onCmd = vi.fn();
    const app = { quests, tacsim: null } as unknown as GameApp;
    render(QuestTrackerPanel, { props: { app, onCmd } });

    const offerBanner = screen.getByLabelText("Available quest");
    expect(offerBanner.textContent).toContain("Step 1/7");
    expect(offerBanner.textContent).toContain("Maren Halvorsen");
    expect(offerBanner.textContent).toContain("First Papers");
    expect(offerBanner.textContent).toContain("(+1 more)");
    await fireEvent.click(screen.getByRole("button", { name: "Accept Quest" }));
    expect(onCmd).toHaveBeenCalledWith("+quest/accept #99 guided_tok");
    await fireEvent.click(screen.getByRole("button", { name: "All Offers (2)" }));
    expect(quests.logOpen).toBe(true);
    expect(quests.logTab).toBe("available");
  });

  it("shows Sail shortcut for between-steps Next Guided Offer at an off-port station", async () => {
    const quests = new QuestsStore();
    const pack = buildFallbackFreeport();
    // Completed Steps 1-3 -> Next Guided is Step 4 (Jonas at Stickney Yards, room.p07_receiving)
    quests.applyFrame({
      schema: 1,
      room_id: "#12",
      room_name: "Port Watch Arrivals",
      room_markers: [],
      completed: GUIDED_TOUR_KEYS.slice(0, 3).map((key, i) => ({
        key,
        title: `Step ${i + 1}`,
      })),
      active: [],
      available: [],
    });

    const onCmd = vi.fn();
    const focusComposer = vi.fn();
    const app = {
      quests,
      tacsim: {
        isAboardShip: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: "room.c03_arrivals",
        stationPack: pack,
      },
      focusComposer,
    } as unknown as GameApp;

    render(QuestTrackerPanel, { props: { app, onCmd } });

    const sailBtn = screen.getByRole("button", { name: "Sail → Stickney Yards" });
    await fireEvent.click(sailBtn);
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan stickney");
  });

  it("surfaces Step 7 cross-port pre-flight check and Corridor Captain (7/7) Jobs Board shortcut in HUD Quest Tracker", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#19",
      room_name: "Exchange Hall",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          next_step: "Sail to Stickney Yards and sell carbon_ore",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell 1t carbon_ore at Stickney Yards",
              instructions: "Fly to Stickney Yards (+ship/plan stickney) and +market/sell carbon_ore.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const app = {
      quests,
      tacsim: {
        isAboardShip: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: "room.c07_exchange",
        stationPack: buildFallbackFreeport(),
        ambient: {
          ownStowage: {
            cargoKg: 2000,
            propellantKg: 12_000,
            provisionsCrewDays: 0,
            cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 2 }],
          },
        },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    const onCmd = vi.fn();
    const first = render(QuestTrackerPanel, { props: { app, onCmd } });
    const pfStrip = screen.getByLabelText("Tracked quest sailing preflight");
    expect(pfStrip.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(pfStrip.textContent).toContain("Propellant 12t");
    expect(pfStrip.textContent).toContain("✗ Provisions 0d");
    expect(pfStrip.textContent).toContain("→ Stickney Yards");
    first.unmount();

    // All 7 steps completed -> Corridor Captain bar includes 1-click Jobs Board (+market/jobs)
    quests.applyFrame({
      schema: 1,
      room_id: "#22",
      room_name: "Service Counter",
      room_markers: [],
      active: [],
      available: [],
      completed: GUIDED_TOUR_KEYS.map((key, i) => ({ key, title: `Step ${i + 1}` })),
    });
    render(QuestTrackerPanel, { props: { app, onCmd } });
    const jobsBtn = screen.getByRole("button", { name: "Jobs Board (+market/jobs)" });
    await fireEvent.click(jobsBtn);
    expect(onCmd).toHaveBeenCalledWith("+market/jobs");
  });

  it("renders Step 6 prospecting prep chips on the HUD Quest Tracker and prefills composer commands", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#19",
      room_name: "Exchange Hall",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_step: "Get license, lease rig, and pick a landing site.",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Complete a surface scan at a Ceres landing site",
              instructions: "Run +tv/1 scan go",
              checked: false,
              live_ready: false,
            },
            {
              id: "mine_carbon_ore",
              title: "Mine at least 1 tonne of carbon ore on the surface",
              instructions: "Run +tv/1 mine go",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const focusComposer = vi.fn();
    const app = { quests, tacsim: null, focusComposer } as unknown as GameApp;
    const first = render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });
    const prep = screen.getByLabelText("Tracked quest prospecting prep");
    expect(prep.textContent).toContain("[PREP]");
    await fireEvent.click(screen.getByRole("button", { name: "License (+license)" }));
    await fireEvent.click(screen.getByRole("button", { name: "Lease Rig (+tv/lease)" }));
    await fireEvent.click(screen.getByRole("button", { name: "Ground Chart (+chart/ground)" }));
    expect(focusComposer).toHaveBeenNthCalledWith(1, "+license");
    expect(focusComposer).toHaveBeenNthCalledWith(2, "+tv/lease");
    expect(focusComposer).toHaveBeenNthCalledWith(3, "+chart/ground");
    first.unmount();

    // After scan completes (still mining) -> switches to Ground Chart + Recover Rig
    quests.applyFrame({
      schema: 1,
      room_id: "#19",
      room_name: "Freeport Commons",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_step: "Mine carbon_ore and recover rig.",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Complete a surface scan at a Ceres landing site",
              instructions: "Run +tv/1 scan go",
              checked: true,
              live_ready: true,
            },
            {
              id: "mine_carbon_ore",
              title: "Mine at least 1 tonne of carbon ore on the surface",
              instructions: "Run +tv/1 mine go",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const second = render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });
    await fireEvent.click(screen.getByRole("button", { name: "Recover Rig (+tv/1 recover go)" }));
    expect(focusComposer).toHaveBeenLastCalledWith("+tv/1 recover go");
    second.unmount();

    // Once ready_to_finish -> prep strip hides
    quests.applyFrame({
      schema: 1,
      room_id: "#19",
      room_name: "Exchange Hall",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          ready_to_finish: true,
          can_finish_now: true,
          checkpoints: [
            { id: "scan_landing_site", title: "Scan", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine", checked: true, live_ready: true },
          ],
        },
      ],
    });
    render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });
    expect(screen.queryByLabelText("Tracked quest prospecting prep")).toBeNull();
  });

  it("routes Step 5 Refit dynamically from Registry to Exchange/Chandlery while hold has cargo or stores, then clears back to Registry", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Registry & Co-op Desk",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          next_room_entry: "room.c05_registry",
          next_step: "Empty cargo and provisions, then run +coop/refit prospector.",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit your Dray into a Dray-P prospector",
              instructions: "Run +coop/refit prospector at Registry.",
              room_entry: "room.c05_registry",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const makeRegistryApp = (cargoKg: number, provisionsCrewDays: number, cargoLines: Array<{ good: string; label: string; qty: number }>) =>
      ({
        quests,
        tacsim: {
          isAboardShip: false,
          view3dOpen: false,
          physicalLocationKey: null,
          serverStationRoomEntry: "room.c05_registry",
          stationPack: buildFallbackFreeport(),
          ambient: {
            ownStowage: {
              cargoKg,
              propellantKg: 15_000,
              provisionsCrewDays,
              cargoLines,
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // 1. Standing at Registry with 2t cargo -> routes out toward Exchange Hall
    const rCargo = render(QuestTrackerPanel, {
      props: {
        app: makeRegistryApp(2000, 8, [{ good: "tacsim:metals", label: "Metals", qty: 2 }]),
        onCmd: vi.fn(),
      },
    });
    const cargoRouteBtn = screen.getByRole("button", { name: /Walk →/i });
    expect(cargoRouteBtn.getAttribute("title")).toContain("Exchange Hall");
    rCargo.unmount();

    // 2. Cargo sold, 8d provisions & propellant stay aboard -> already at Registry, offers Refit Dray-P action
    const focusComposer = vi.fn();
    const clearApp = makeRegistryApp(0, 8, []);
    clearApp.focusComposer = focusComposer;
    render(QuestTrackerPanel, { props: { app: clearApp, onCmd: vi.fn() } });
    expect(screen.queryByRole("button", { name: /Walk →/i })).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: "Refit Dray-P" }));
    expect(focusComposer).toHaveBeenCalledWith("+coop/refit prospector");
  });

  it("advances Step 2 live stowage wayfinding from Chandlery -> Exchange Hall -> Co-op Registry", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#18",
      room_name: "Co-op Chandlery",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          next_room_entry: "room.c08_chandlery",
          next_step: "Buy 10 provisions at Chandlery and 5t propellant at Exchange.",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy at least 10 provisions at Ceres Co-op Chandlery",
              instructions: "Buy 10 provisions.",
              room_entry: "room.c08_chandlery",
              room_name: "Co-op Chandlery",
              checked: false,
              live_ready: false,
            },
            {
              id: "buy_propellant",
              title: "Buy at least 5 tonnes of propellant at Ceres Exchange Hall",
              instructions: "Buy 5 tonnes of propellant.",
              room_entry: "room.c07_exchange",
              room_name: "Exchange Hall",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const makeChandleryApp = (provisionsCrewDays: number, propellantKg: number) =>
      ({
        quests,
        tacsim: {
          isAboardShip: false,
          view3dOpen: false,
          physicalLocationKey: null,
          serverStationRoomEntry: "room.c06_chandlery",
          stationPack: buildFallbackFreeport(),
          ambient: {
            ownStowage: {
              cargoKg: 0,
              propellantKg,
              provisionsCrewDays,
              cargoLines: [],
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // 1. 0 provisions & 0 fuel while standing at Chandlery -> already at first objective room
    const r0 = render(QuestTrackerPanel, { props: { app: makeChandleryApp(0, 0), onCmd: vi.fn() } });
    expect(screen.queryByRole("button", { name: /Walk →/i })).toBeNull();
    r0.unmount();

    // 2. Bought 10d provisions (0t fuel) -> immediately routes to Exchange Hall
    const r1 = render(QuestTrackerPanel, { props: { app: makeChandleryApp(10, 0), onCmd: vi.fn() } });
    const routeToExchange = screen.getByRole("button", { name: /Walk →/i });
    expect(routeToExchange.getAttribute("title")).toContain("Exchange Hall");
    r1.unmount();

    // 3. Bought 5t propellant too (10d provisions & 5t fuel) -> immediately routes to Co-op Registry for Ilse
    render(QuestTrackerPanel, { props: { app: makeChandleryApp(10, 5_000), onCmd: vi.fn() } });
    const routeToRegistry = screen.getByRole("button", { name: /Walk →/i });
    expect(routeToRegistry.getAttribute("title")).toContain("Registry");
  });

  it("renders per-checkpoint live [STOWED] and partial progress badges in the expanded Quest Tracker", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#18",
      room_name: "Co-op Chandlery",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          next_room_entry: "room.c08_chandlery",
          next_step: "Buy provisions and propellant.",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy 10 provisions",
              instructions: "Buy 10 provisions at Chandlery.",
              room_name: "Co-op Chandlery",
              checked: false,
              live_ready: false,
            },
            {
              id: "buy_propellant",
              title: "Buy 5t propellant",
              instructions: "Buy 5t propellant at Exchange.",
              room_name: "Exchange Hall",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const app = {
      quests,
      tacsim: {
        isAboardShip: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: "room.c08_chandlery",
        stationPack: buildFallbackFreeport(),
        ambient: {
          ownStowage: {
            cargoKg: 0,
            propellantKg: 3_000,
            provisionsCrewDays: 10,
            cargoLines: [],
          },
        },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    const view = render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });
    expect(view.container.textContent).toContain("[STOWED]");
    expect(view.container.textContent).toContain("[3/5t]");
  });

  it("shows cargo status in tracker preflight, suppresses premature preflight during Step 6 rig recovery, and hides Recover Rig prep once ore is stowed", () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      room_id: "#19",
      room_name: "Exchange Hall",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          next_step: "Buy 5t metals and sail to Stickney Yards.",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5t metals and deliver to Stickney Yards",
              instructions: "Buy 5t metals then +ship/plan stickney and sell.",
              checked: false,
              live_ready: false,
            },
          ],
        },
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          ready_to_finish: true,
          next_room_entry: "room.c07_exchange",
          next_step: "Recover rig and return to Ceres Freeport.",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
    });

    const makeApp = (cargoLines: Array<{ good: string; label: string; qty: number }>) =>
      ({
        quests,
        tacsim: {
          isAboardShip: false,
          view3dOpen: false,
          physicalLocationKey: null,
          serverStationRoomEntry: "room.c07_exchange",
          stationPack: buildFallbackFreeport(),
          ambient: {
            ownStowage: {
              cargoKg: cargoLines.reduce((acc, l) => acc + l.qty * 1000, 0),
              propellantKg: 10_000,
              provisionsCrewDays: 12,
              cargoLines,
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // 1. Step 3 expanded + collapsed show cargo shortfall (✗ metals 0/5)
    quests.track(GUIDED_TOUR_KEYS[2]!);
    quests.trackerCollapsed = false;
    const r3Exp = render(QuestTrackerPanel, { props: { app: makeApp([]), onCmd: vi.fn() } });
    expect(screen.getByLabelText("Tracked quest sailing preflight").textContent).toContain("✗ metals 0/5");
    r3Exp.unmount();

    quests.trackerCollapsed = true;
    const r3Col = render(QuestTrackerPanel, { props: { app: makeApp([]), onCmd: vi.fn() } });
    expect(screen.getByLabelText("Tracked quest sailing preflight").textContent).toContain("✗ metals 0/5");
    r3Col.unmount();

    // 2. Step 6 post-mine with 0t ore -> crimson .recover alert, suppresses premature turn_in badge & preflight, keeps [PREP] Recover Rig
    quests.track(GUIDED_TOUR_KEYS[5]!);
    quests.trackerCollapsed = false;
    const r6Rec = render(QuestTrackerPanel, { props: { app: makeApp([]), onCmd: vi.fn() } });
    const holdRec = screen.getByLabelText("Tracked quest hold readiness");
    expect(holdRec.textContent).toContain("[RECOVER RIG FIRST]");
    expect(holdRec.classList.contains("recover")).toBe(true);
    expect(r6Rec.container.querySelector(".qmark")?.getAttribute("data-marker")).toBe("in_progress");
    expect(r6Rec.container.textContent).toContain("recover rig in Vehicle Bay (+tv/1 recover go)");
    expect(r6Rec.container.textContent).not.toContain("speak with Rosalind Qureshi-Mbeki");
    expect(screen.queryByLabelText("Tracked quest sailing preflight")).toBeNull();
    expect(screen.getByLabelText("Tracked quest prospecting prep").textContent).toContain("Recover Rig");
    r6Rec.unmount();

    // 2b. Collapsed Step 6 rig-recovery hold pill also carries .recover crimson class
    quests.trackerCollapsed = true;
    const r6RecCol = render(QuestTrackerPanel, { props: { app: makeApp([]), onCmd: vi.fn() } });
    const pillRec = screen.getByLabelText("Tracked quest hold readiness");
    expect(pillRec.textContent).toContain("[RECOVER RIG FIRST]");
    expect(pillRec.classList.contains("recover")).toBe(true);
    r6RecCol.unmount();

    // 3. Step 6 post-mine with 1t carbon_ore stowed -> flips to emerald .ready & turn_in marker, shows [RUN +SHIP/PLAN] -> Ceres Freeport and hides [PREP]
    quests.trackerCollapsed = false;
    const r6Ready = render(QuestTrackerPanel, {
      props: { app: makeApp([{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }]), onCmd: vi.fn() },
    });
    const holdOk = screen.getByLabelText("Tracked quest hold readiness");
    expect(holdOk.textContent).toContain("[ORE HOLD READY]");
    expect(holdOk.classList.contains("ready")).toBe(true);
    expect(holdOk.classList.contains("recover")).toBe(false);
    expect(r6Ready.container.querySelector(".qmark")?.getAttribute("data-marker")).toBe("turn_in");
    expect(r6Ready.container.textContent).toContain("speak with Rosalind Qureshi-Mbeki");
    const pf6 = screen.getByLabelText("Tracked quest sailing preflight");
    expect(pf6.textContent).toContain("[RUN +SHIP/PLAN]");
    expect(pf6.classList.contains("ready")).toBe(false);
    expect(pf6.textContent).toContain("→ Ceres Freeport");
    expect(screen.queryByLabelText("Tracked quest prospecting prep")).toBeNull();
    r6Ready.unmount();
  });

  it("B-456: sold ore does not hide Complete, and a rig in the bay is not asked for", async () => {
    const quests = new QuestsStore();
    const apply = (here: boolean) =>
      quests.applyFrame({
        schema: 1,
        active: [
          {
            key: GUIDED_TOUR_KEYS[5],
            title: "Scan, Sound, and Mine a Landing Site",
            turn_in_name: "Rosalind Qureshi-Mbeki",
            ready_to_finish: true,
            can_finish_now: here,
            finish_cmd: "+quest/finish #31=tok6",
            checkpoints: [{ id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true }],
          },
        ],
      });
    apply(true);
    const onCmd = vi.fn();
    const app = {
      quests,
      tacsim: {
        isAboardShip: false,
        view3dOpen: false,
        physicalLocationKey: null,
        serverStationRoomEntry: "room.c07_exchange",
        stationPack: buildFallbackFreeport(),
        ambient: { ownStowage: { cargoKg: 0, propellantKg: 10_000, provisionsCrewDays: 10, cargoLines: [] } },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;
    render(QuestTrackerPanel, { props: { app, onCmd } });
    expect(screen.queryByRole("button", { name: /^Recover Rig$/ })).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: /^Complete$/ }));
    expect(onCmd).toHaveBeenCalledWith("+quest/finish #31=tok6");

    // With the giver elsewhere, the rig's own status decides. A new session has none.
    apply(false);
    await tick();
    expect(screen.queryByRole("button", { name: /^Recover Rig$/ })).toBeNull();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    apply(false);
    expect(await screen.findByRole("button", { name: /^Recover Rig$/ })).toBeTruthy();
    quests.observeRigStatus({ rig: { slot: 1, state: "bay" } });
    await tick();
    expect(screen.queryByRole("button", { name: /^Recover Rig$/ })).toBeNull();
    apply(false);
    await tick();
    expect(screen.queryByRole("button", { name: /^Recover Rig$/ })).toBeNull();
  });

  it("guards QuestTrackerPanel Complete button and secondary ready-here pill against premature Step 6 turn-in", async () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      room_id: "#19",
      room_name: "Exchange Hall",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          next_step: "Recover rig and report back",
          ready_to_finish: true,
          can_finish_now: false,
          finish_cmd: "+quest/finish #31=tok6",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
        {
          key: "quest.side_patrol",
          title: "Dockside Patrol",
          next_room_entry: "room.c03_arrivals",
          next_step: "Walk Arrivals",
          ready_to_finish: false,
          can_finish_now: false,
          checkpoints: [{ id: "walk", title: "Walk", instructions: "Walk", checked: false, live_ready: false }],
        },
      ],
    });
    const focusComposer = vi.fn();
    const onCmd = vi.fn();
    const makeApp = (cargoLines: Array<{ good: string; label: string; qty: number }>) =>
      ({
        quests,
        tacsim: {
          isAboardShip: false,
          view3dOpen: false,
          physicalLocationKey: null,
          serverStationRoomEntry: "room.c07_exchange",
          stationPack: buildFallbackFreeport(),
          ambient: {
            ownStowage: {
              cargoKg: cargoLines.reduce((acc, l) => acc + l.qty * 1000, 0),
              propellantKg: 10_000,
              provisionsCrewDays: 10,
              cargoLines,
            },
          },
        },
        focusComposer,
      }) as unknown as GameApp;

    // 1. Tracked Step 6 with the giver elsewhere & 0t ore stowed -> suppresses Complete, shows crimson Recover Rig (! + .recover)
    quests.track(GUIDED_TOUR_KEYS[5]!);
    const rBlocked = render(QuestTrackerPanel, { props: { app: makeApp([]), onCmd } });
    expect(screen.queryByRole("button", { name: /^Complete$/ })).toBeNull();
    const qmark = rBlocked.container.querySelector(".qmark");
    expect(qmark?.classList.contains("recover")).toBe(true);
    expect(qmark?.textContent).toBe("!");
    const recBtn = screen.getByRole("button", { name: /^Recover Rig$/ });
    expect(recBtn.classList.contains("recover")).toBe(true);
    await fireEvent.click(recBtn);
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
    expect(onCmd).not.toHaveBeenCalled();
    rBlocked.unmount();

    // 2. When another quest is tracked, Step 6 with 0t ore stowed must NOT leak into secondary ready-here pill
    quests.track("quest.side_patrol");
    const rSecondary = render(QuestTrackerPanel, { props: { app: makeApp([]), onCmd } });
    expect(rSecondary.container.querySelector(".ready-here-pill")).toBeNull();
    rSecondary.unmount();

    // 3. Once 1t carbon_ore is stowed -> Complete button & golden turn_in ? resume
    quests.active[0]!.canFinishNow = true;
    quests.track(GUIDED_TOUR_KEYS[5]!);
    const rReady = render(QuestTrackerPanel, {
      props: { app: makeApp([{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }]), onCmd },
    });
    const completeBtn = screen.getByRole("button", { name: /^Complete$/ });
    await fireEvent.click(completeBtn);
    expect(onCmd).toHaveBeenCalledWith("+quest/finish #31=tok6");
    expect(rReady.container.querySelector(".qmark")?.getAttribute("data-marker")).toBe("turn_in");
    rReady.unmount();
  });

  it("shows Step 6 pre-expedition [CHECK BEFORE UNDOCK] and restock desk on QuestTrackerPanel when at Ceres with 0d provisions", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", instructions: "+tv/1 scan go", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: false, live_ready: false },
          ],
        },
      ],
    });
    const makeApp = (storesDays: number, aboard = false) =>
      ({
        quests,
        tacsim: {
          isAboardShip: aboard,
          view3dOpen: false,
          physicalLocationKey: null,
          serverStationRoomEntry: "room.c07_exchange",
          stationPack: buildFallbackFreeport(),
          ambient: {
            port: "ceres",
            docked: aboard,
            settledPad: false,
            ownStowage: {
              cargoKg: 0,
              propellantKg: 12_000,
              provisionsCrewDays: storesDays,
              cargoLines: [],
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    quests.trackerCollapsed = false;
    const rDry = render(QuestTrackerPanel, { props: { app: makeApp(0, false), onCmd: vi.fn() } });
    const pfDry = screen.getByLabelText("Tracked quest sailing preflight");
    expect(pfDry.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(pfDry.textContent).toContain("→ Ceres Landing Site");
    expect(pfDry.textContent).toContain("Restock provisions at Co-op Chandlery");
    rDry.unmount();

    const rAboard = render(QuestTrackerPanel, { props: { app: makeApp(0, true), onCmd: vi.fn() } });
    const pfAboard = screen.getByLabelText("Tracked quest sailing preflight");
    expect(pfAboard.textContent).toContain("Step ashore (+ship/leave) → Co-op Chandlery");
    rAboard.unmount();

    const rOk = render(QuestTrackerPanel, { props: { app: makeApp(10, false), onCmd: vi.fn() } });
    const pfOk = screen.getByLabelText("Tracked quest sailing preflight");
    expect(pfOk.textContent).toContain("[RUN +SHIP/PLAN]");
    expect(pfOk.classList.contains("ready")).toBe(false);
    expect(pfOk.textContent).not.toContain("Restock");
    rOk.unmount();
  });

  it("shows between-steps off-port preflight readiness and restock routing on Next Guided tracker bar", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      completed: GUIDED_TOUR_KEYS.slice(0, 3).map((key, i) => ({ key, title: `Step ${i + 1}` })),
      active: [],
      available: [],
    });
    const makeApp = (storesDays: number, aboard = false) =>
      ({
        quests,
        tacsim: {
          isAboardShip: aboard,
          view3dOpen: false,
          physicalLocationKey: null,
          serverStationRoomEntry: "room.c05_registry",
          serverShipCompartment: "bridge",
          stationPack: buildFallbackFreeport(),
          shipTemplate: {
            compartments: new Map([
              ["bridge", { id: "bridge", name: "Bridge" }],
              ["passage", { id: "passage", name: "Passage" }],
              ["airlock", { id: "airlock", name: "Airlock" }],
            ]),
            exits: [
              { from: "bridge", to: "passage", forwardCommand: "aft", reverseCommand: "fore", forwardLabel: "Aft", reverseLabel: "Fore" },
              { from: "passage", to: "airlock", forwardCommand: "aft", reverseCommand: "fore", forwardLabel: "Aft", reverseLabel: "Fore" },
            ],
          },
          ambient: {
            port: "ceres",
            docked: aboard,
            settledPad: false,
            ownStowage: {
              cargoKg: 0,
              propellantKg: 12_000,
              provisionsCrewDays: storesDays,
              cargoLines: [],
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // 1. Ashore at Ceres needing to sail to Stickney (Step 4) with 0d provisions -> [CHECK BEFORE UNDOCK] + Co-op Chandlery
    const rAshore = render(QuestTrackerPanel, { props: { app: makeApp(0, false), onCmd: vi.fn() } });
    const pfAshore = screen.getByLabelText("Next guided quest sailing preflight");
    expect(pfAshore.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(pfAshore.textContent).toContain("→ Stickney Yards");
    expect(pfAshore.textContent).toContain("Restock provisions at Co-op Chandlery");
    rAshore.unmount();

    // 2. Aboard ship docked at Ceres with 0d provisions -> Step ashore (+ship/leave) → Co-op Chandlery
    const rAboard = render(QuestTrackerPanel, { props: { app: makeApp(0, true), onCmd: vi.fn() } });
    const pfAboard = screen.getByLabelText("Next guided quest sailing preflight");
    expect(pfAboard.textContent).toContain("Step ashore (+ship/leave) → Co-op Chandlery");
    rAboard.unmount();

    // 3. Provisions stocked -> [RUN +SHIP/PLAN] → Stickney Yards
    const rOk = render(QuestTrackerPanel, { props: { app: makeApp(10, false), onCmd: vi.fn() } });
    const pfOk = screen.getByLabelText("Next guided quest sailing preflight");
    expect(pfOk.textContent).toContain("[RUN +SHIP/PLAN]");
    expect(pfOk.classList.contains("ready")).toBe(false);
    expect(pfOk.textContent).not.toContain("Restock");
    rOk.unmount();
  });

  it("Wave 186: Quest Tracker evaluates live sky.chart route burn, real ETA, and cargo payout for active & between-steps preflight", () => {
    const chartFrame = {
      chart: {
        vantage: { body: "ceres", port: "ceres" },
        routes: [
          {
            to: "Stickney Yards",
            venue: "stickney",
            body: "phobos",
            loaded: { burn_t: 50, crew_days: 5, total_s: 356_451 },
            empty: { burn_t: 45, crew_days: 5, total_s: 356_451 },
          },
        ],
      },
    };

    // 1. Active Step 3 quest with 10t fuel & 2d stores against 50t / 5d Stickney route
    const qActive = new QuestsStore();
    qActive.applyFrame({
      schema: 1,
      room_id: "#18",
      room_name: "Exchange Hall",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          next_step: "Sell metals at Stickney Yards.",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5t metals and deliver to Stickney Yards",
              instructions: "Buy 5t metals then +ship/plan stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const makeTrackedApp = (propellantKg: number, provisionsCrewDays: number) =>
      ({
        quests: qActive,
        chart: { frame: chartFrame },
        tacsim: {
          isAboardShip: false,
          view3dOpen: false,
          physicalLocationKey: null,
          serverStationRoomEntry: "room.c07_exchange",
          stationPack: buildFallbackFreeport(),
          ambient: {
            port: "ceres",
            docked: false,
            settledPad: false,
            ownStowage: {
              cargoKg: 40_000,
              propellantKg,
              provisionsCrewDays,
              cargoLines: [
                { good: "metals", label: "Metals", qty: 30 },
                { good: "water_ice", label: "Water Ice", qty: 10 },
              ],
            },
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    const rLow = render(QuestTrackerPanel, { props: { app: makeTrackedApp(10_000, 2), onCmd: vi.fn() } });
    const pfLow = screen.getByLabelText("Tracked quest sailing preflight");
    expect(pfLow.classList.contains("ready")).toBe(false);
    expect(pfLow.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(pfLow.textContent).toContain("Propellant 10/50t (+40t)");
    expect(pfLow.textContent).toContain("Provisions 2/5d (+3d)");
    expect(pfLow.textContent).toContain("~4h 08m real (~4.1d)");
    expect(pfLow.textContent).toContain("Cargo ~10400cr");
    rLow.unmount();

    const rOk = render(QuestTrackerPanel, { props: { app: makeTrackedApp(55_000, 10), onCmd: vi.fn() } });
    const pfOk = screen.getByLabelText("Tracked quest sailing preflight");
    expect(pfOk.classList.contains("ready")).toBe(false);
    expect(pfOk.textContent).toContain("[RUN +SHIP/PLAN]");
    expect(pfOk.classList.contains("ready")).toBe(false);
    expect(pfOk.textContent).toContain("Propellant 55/50t");
    expect(pfOk.textContent).toContain("Provisions 10/5d");
    expect(pfOk.textContent).toContain("~4h 08m real (~4.1d)");
    expect(pfOk.textContent).toContain("Cargo ~10400cr");
    rOk.unmount();

    // 2. Between Steps 3 & 4 (Next Guided) with 10t fuel against 50t Stickney route
    const qBetween = new QuestsStore();
    qBetween.applyFrame({
      schema: 1,
      room_id: "#18",
      room_name: "Exchange Hall",
      room_markers: [],
      active: [],
      available: [],
      completed: [
        { key: GUIDED_TOUR_KEYS[0], title: "First Berth" },
        { key: GUIDED_TOUR_KEYS[1], title: "Stock" },
        { key: GUIDED_TOUR_KEYS[2], title: "First Haul" },
      ],
    });
    const rBetween = render(QuestTrackerPanel, {
      props: {
        app: {
          quests: qBetween,
          chart: { frame: chartFrame },
          tacsim: {
            isAboardShip: false,
            view3dOpen: false,
            physicalLocationKey: null,
            serverStationRoomEntry: "room.c07_exchange",
            stationPack: buildFallbackFreeport(),
            ambient: {
              port: "ceres",
              docked: false,
              settledPad: false,
              ownStowage: {
                cargoKg: 40_000,
                propellantKg: 10_000,
                provisionsCrewDays: 2,
                cargoLines: [
                  { good: "metals", label: "Metals", qty: 30 },
                  { good: "water_ice", label: "Water Ice", qty: 10 },
                ],
              },
            },
          },
          focusComposer: vi.fn(),
        } as unknown as GameApp,
        onCmd: vi.fn(),
      },
    });
    const pfBetween = screen.getByLabelText("Next guided quest sailing preflight");
    expect(pfBetween.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(pfBetween.textContent).toContain("Fuel 10/50t (+40t)");
    expect(pfBetween.textContent).toContain("Provisions 2/5d (+3d)");
    expect(pfBetween.textContent).toContain("~4h 08m real (~4.1d)");
    expect(pfBetween.textContent).toContain("Cargo ~10400cr");
    rBetween.unmount();
  });

  it("Wave KN: hides Cycle Ashore and Walk ship breadcrumbs during active 6-DOF docking, wrecked hull, or under way", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#71",
      room_name: "Drift Kestrel — Airlock",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Berth",
          next_room_entry: "room.c07_exchange",
          next_step: "Visit Exchange Hall ashore.",
          checkpoints: [
            {
              id: "visit_exchange",
              title: "Visit Exchange Hall",
              instructions: "Cycle ashore and visit Exchange Hall.",
              room_entry: "room.c07_exchange",
              room_name: "Exchange Hall",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const makeShipTrackerApp = (opts: { docking?: boolean; hullPct?: number; underway?: boolean }) =>
      ({
        quests,
        picture: {
          spaceMode: opts.docking ? "docking" : null,
          spaceDockingData: opts.docking ? { active: true } : null,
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
          ambient: { port: "ceres", docked: !opts.underway, settledPad: false },
          shipTemplate: {
            compartments: new Map([
              ["bridge", { id: "bridge", name: "Bridge" }],
              ["airlock", { id: "airlock", name: "Airlock" }],
            ]),
            exits: [],
          },
        },
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // Healthy docked baseline shows Cycle Ashore (+ship/leave)
    const rOk = render(QuestTrackerPanel, { props: { app: makeShipTrackerApp({}), onCmd: vi.fn() } });
    expect(screen.queryByRole("button", { name: "Cycle Ashore" })).not.toBeNull();
    rOk.unmount();

    // Active docking, wrecked hull, and under way all hide Cycle Ashore
    for (const opts of [{ docking: true }, { hullPct: 0 }, { underway: true }]) {
      const r = render(QuestTrackerPanel, { props: { app: makeShipTrackerApp(opts), onCmd: vi.fn() } });
      expect(screen.queryByRole("button", { name: "Cycle Ashore" })).toBeNull();
      r.unmount();
    }
  });

  it("Wave LA: hides ship Walk breadcrumbs, blocked suggested commands, and Next Guided Sail button when aboard hull is wrecked, docking, or under way", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#71",
      room_name: "Drift Kestrel — Bridge",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          next_step: "Sail to Stickney (+ship/plan stickney).",
          checkpoints: [
            {
              id: "sail_stickney",
              title: "Sail to Stickney Yards",
              instructions: "Run +ship/plan stickney to plot your passage.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const makeApp = (opts: { hullPct?: number; docking?: boolean; underway?: boolean; nextGuidedOnly?: boolean }) => {
      const qStore = opts.nextGuidedOnly ? new QuestsStore() : quests;
      if (opts.nextGuidedOnly) {
        qStore.applyFrame({
          schema: 1,
          room_id: "#71",
          room_name: "Drift Kestrel — Bridge",
          room_markers: [],
          active: [],
          available: [],
          completed: [
            { key: GUIDED_TOUR_KEYS[0]!, title: "Step 1" },
            { key: GUIDED_TOUR_KEYS[1]!, title: "Step 2" },
            { key: GUIDED_TOUR_KEYS[2]!, title: "Step 3" },
          ],
        });
      }
      return {
        quests: qStore,
        picture: {
          spaceMode: opts.docking ? "docking" : null,
          spaceDockingData: opts.docking ? { active: true } : null,
        },
        tacsim: {
          isAboardShip: true,
          seatedAtBridgeHelm: true,
          view3dOpen: false,
          physicalLocationKey: null,
          serverShipCompartment: "bridge",
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          trade: {
            hullId: "#99",
            hullPort: "ceres",
            voyage: opts.underway ? { status: "departing", destination: "Stickney Yards" } : null,
            stowage: {
              cargoKg: 5000,
              propellantKg: 20_000,
              provisionsCrewDays: 10,
              cargoLines: [{ good: "metals", label: "Metals", qty: 5 }],
            },
          },
          ambient: { port: "ceres", docked: !opts.underway, settledPad: false },
          shipTemplate: {
            compartments: new Map([
              ["bridge", { id: "bridge", name: "Bridge" }],
              ["airlock", { id: "airlock", name: "Airlock" }],
            ]),
            exits: [{ from: "bridge", to: "airlock", command: "aft" }],
          },
        },
        focusComposer: vi.fn(),
      } as unknown as GameApp;
    };

    // 1. Healthy seated shows suggested +ship/plan button; wrecked & docking hide it
    const rOk = render(QuestTrackerPanel, { props: { app: makeApp({ hullPct: 90 }), onCmd: vi.fn() } });
    expect(screen.queryByRole("button", { name: /Plan|Stickney/i })).not.toBeNull();
    rOk.unmount();

    for (const opts of [{ hullPct: 0 }, { docking: true }]) {
      const r = render(QuestTrackerPanel, { props: { app: makeApp(opts), onCmd: vi.fn() } });
      expect(screen.queryByRole("button", { name: /Plan|Stickney/i })).toBeNull();
      r.unmount();
    }

    // 2. Next Guided Sail → Stickney Yards button: healthy shows it, wrecked & docking hide it
    const rNextOk = render(QuestTrackerPanel, { props: { app: makeApp({ hullPct: 90, nextGuidedOnly: true }), onCmd: vi.fn() } });
    expect(screen.queryByRole("button", { name: /Sail → Stickney Yards/i })).not.toBeNull();
    rNextOk.unmount();

    for (const opts of [{ hullPct: 0, nextGuidedOnly: true }, { docking: true, nextGuidedOnly: true }]) {
      const r = render(QuestTrackerPanel, { props: { app: makeApp(opts), onCmd: vi.fn() } });
      expect(screen.queryByRole("button", { name: /Sail → Stickney Yards/i })).toBeNull();
      r.unmount();
    }
  });
});
