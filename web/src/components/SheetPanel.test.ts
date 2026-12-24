// @vitest-environment jsdom

import { fireEvent, screen } from "@testing-library/svelte";

import { render } from "$lib/fixtures/passages";
import { describe, expect, it, vi } from "vitest";

import SheetPanel from "./SheetPanel.svelte";
import type { GameApp } from "$lib/game.svelte";
import { GUIDED_TOUR_KEYS, QuestsStore } from "$lib/stores/quests.svelte";

describe("SheetPanel guided corridor tour summary", () => {
  it("renders Tour progress badge, clickable 7-step roadmap, and between-steps Next Guided locator", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      completed: [
        { key: GUIDED_TOUR_KEYS[0], title: "First Papers" },
        { key: GUIDED_TOUR_KEYS[1], title: "Stock Locker" },
      ],
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_step: "Buy 5t metals at Exchange",
          checkpoints: [{ id: "deliver_metals", title: "Deliver 5t metals", checked: false, live_ready: false }],
        },
      ],
      available: [],
    });

    const app = {
      sheet: {
        loaded: true,
        unavailable: false,
        approval: null,
        schema: { sections: [] },
        data: {},
      },
      quests,
      refreshSheet: vi.fn(),
    } as unknown as GameApp;

    const first = render(SheetPanel, { props: { app } });
    expect(screen.getByText(/Tour 2\/7/i)).toBeTruthy();
    const step3Btn = screen.getByRole("button", { name: /3\. Metals Haul/i });
    await fireEvent.click(step3Btn);
    expect(quests.dialogOpen).toBe(true);
    expect(quests.dialogQuestKey).toBe(GUIDED_TOUR_KEYS[2]);
    first.unmount();

    // Between steps (Steps 1–3 complete, no active or room offers) -> shows Next Guided (4/7) Jonas
    quests.applyFrame({
      schema: 1,
      completed: [
        { key: GUIDED_TOUR_KEYS[0], title: "S1" },
        { key: GUIDED_TOUR_KEYS[1], title: "S2" },
        { key: GUIDED_TOUR_KEYS[2], title: "S3" },
      ],
      active: [],
      available: [],
    });
    render(SheetPanel, { props: { app } });
    expect(screen.getByText(/Tour 3\/7/i)).toBeTruthy();
    expect(screen.getByText(/Next Guided \(4\/7\):/i)).toBeTruthy();
    expect(screen.getByText(/Jonas Achterberg-Nkemelu/i)).toBeTruthy();
  });

  it("clicks completed roadmap step to Completed log, shows Step n/7, secondary turn-in alert, and guided offer priority", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      completed: [{ key: GUIDED_TOUR_KEYS[0], title: "First Papers" }],
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker",
          next_step: "Buy 10 provisions at Chandlery",
          can_finish_now: false,
          checkpoints: [{ id: "buy_prov", title: "Buy 10 provisions", checked: false, live_ready: false }],
        },
        {
          key: "quest.side_ready",
          title: "Dockside Ledger Check",
          next_step: "Turn in here",
          can_finish_now: true,
          ready_to_finish: true,
          checkpoints: [{ id: "check", title: "Check", checked: true, live_ready: true }],
        },
      ],
      available: [
        {
          key: "quest.side_offer",
          title: "Barge Sweeping",
          category: "side",
          giver_name: "Dock Clerk",
        },
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          category: "guided",
          giver_name: "Ilse Oduya-Brandt",
        },
      ],
    });
    quests.track(GUIDED_TOUR_KEYS[1]!);

    const app = {
      sheet: {
        loaded: true,
        unavailable: false,
        approval: null,
        schema: { sections: [] },
        data: {},
      },
      quests,
      refreshSheet: vi.fn(),
    } as unknown as GameApp;

    const first = render(SheetPanel, { props: { app } });
    expect(screen.getByText(/Step 2\/7/i)).toBeTruthy();

    // Clicking completed Step 1 opens the Completed tab of the Quest Log
    const step1Btn = screen.getByRole("button", { name: /1\. Co-op Charter/i });
    await fireEvent.click(step1Btn);
    expect(quests.logOpen).toBe(true);
    expect(quests.logTab).toBe("completed");

    // Secondary ready turn-in alert opens that quest's dialog directly
    const readyBtn = screen.getByRole("button", { name: /\[\?\] Ready to turn in: Dockside Ledger Check/i });
    await fireEvent.click(readyBtn);
    expect(quests.dialogOpen).toBe(true);
    expect(quests.dialogQuestKey).toBe("quest.side_ready");

    // Room offers badge while active
    expect(screen.getByRole("button", { name: /\[!\] 2 quest offers here/i })).toBeTruthy();
    first.unmount();

    // Idle with multiple offers prioritizes the guided offer with (+1 more)
    quests.applyFrame({
      schema: 1,
      completed: [{ key: GUIDED_TOUR_KEYS[0], title: "First Papers" }],
      active: [],
      available: [
        {
          key: "quest.side_offer",
          title: "Barge Sweeping",
          category: "side",
          giver_name: "Dock Clerk",
        },
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          category: "guided",
          giver_name: "Ilse Oduya-Brandt",
        },
      ],
    });
    render(SheetPanel, { props: { app } });
    const offerBtn = screen.getByRole("button", {
      name: /\[!\] Ilse Oduya-Brandt offers: Metals Down the Corridor \(\+1 more\).*Step 3\/7/i,
    });
    await fireEvent.click(offerBtn);
    expect(quests.dialogOpen).toBe(true);
    expect(quests.dialogQuestKey).toBe(GUIDED_TOUR_KEYS[2]);
  });

  it("displays live hold readiness, cross-port pre-flight check, and Corridor Captain Jobs Board shortcut on SheetPanel", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      completed: [],
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          next_step: "Fly to Stickney Yards and sell carbon_ore",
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
      available: [],
    });

    const focusComposer = vi.fn();
    const app = {
      sheet: {
        loaded: true,
        unavailable: false,
        approval: null,
        schema: { sections: [] },
        data: {},
      },
      quests,
      tacsim: {
        ambient: {
          ownStowage: {
            cargoKg: 2000,
            propellantKg: 12_000,
            provisionsCrewDays: 0,
            cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 2 }],
          },
        },
      },
      refreshSheet: vi.fn(),
      focusComposer,
    } as unknown as GameApp;

    const first = render(SheetPanel, { props: { app } });
    const holdEl = screen.getByLabelText("sheet quest hold readiness");
    expect(holdEl.textContent).toContain("[HOLD READY]");
    expect(holdEl.textContent).toContain("CARBON ORE: 2/1");

    const pfEl = screen.getByLabelText("sheet quest sailing preflight");
    expect(pfEl.textContent).toContain("[PROVISIONS SHORT]");
    expect(pfEl.textContent).toContain("Fuel 12/1 t");
    expect(pfEl.textContent).toContain("Provisions 0/1 d (1 d short)");
    expect(pfEl.textContent).toContain("→ Stickney Yards");
    first.unmount();

    // All 7 steps complete -> Corridor Captain mastery + 1-click Jobs Board shortcut
    quests.applyFrame({
      schema: 1,
      completed: GUIDED_TOUR_KEYS.map((key, i) => ({ key, title: `Step ${i + 1}` })),
      active: [],
      available: [],
    });
    render(SheetPanel, { props: { app } });
    expect(screen.getByText(/Corridor Captain \(7\/7\)/i)).toBeTruthy();
    const jobsBtn = screen.getByRole("button", { name: "Jobs Board (+market/jobs)" });
    await fireEvent.click(jobsBtn);
    expect(focusComposer).toHaveBeenCalledWith("+market/jobs");
  });

  it("shows cargo-aware sailing preflight, stowage-aware Next Command, and Step 6 rig recovery guard on SheetPanel", async () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      completed: [
        { key: GUIDED_TOUR_KEYS[0], title: "S1" },
        { key: GUIDED_TOUR_KEYS[1], title: "S2" },
      ],
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_step: "Buy 5t metals at Ceres Exchange and deliver to Stickney Yards",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy and deliver 5t metals to Stickney Yards",
              instructions: "Buy 5t metals (+market/buy metals 5) then sail to Stickney Yards (+ship/plan stickney) and sell.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
    });

    const focusComposer = vi.fn();
    const ownStowage = {
      cargoKg: 0,
      propellantKg: 10_000,
      provisionsCrewDays: 10,
      cargoLines: [] as Array<{ good: string; label: string; qty: number }>,
    };
    const app = {
      sheet: {
        loaded: true,
        unavailable: false,
        approval: null,
        schema: { sections: [] },
        data: {},
      },
      quests,
      tacsim: {
        ambient: { ownStowage },
      },
      refreshSheet: vi.fn(),
      focusComposer,
    } as unknown as GameApp;

    // 1. Step 3 with fuel & provisions OK but 0/5 metals -> [CHECK BEFORE UNDOCK] + Buy Cargo (+market/list)
    const s3Empty = render(SheetPanel, { props: { app } });
    const pfEmpty = screen.getByLabelText("sheet quest sailing preflight");
    expect(pfEmpty.textContent).toContain("[CARGO MISSING]");
    expect(pfEmpty.textContent).toContain("✗ metals 0/5");
    const buyBtn = screen.getByRole("button", { name: /Next: Buy Cargo \(\+market\/list\)/i });
    await fireEvent.click(buyBtn);
    expect(focusComposer).toHaveBeenCalledWith("+market/list");
    s3Empty.unmount();

    // 2. Step 3 with 5t metals stowed -> [READY TO LEAVE] + Plan Stickney Yards (+ship/plan stickney)
    focusComposer.mockClear();
    ownStowage.cargoKg = 5000;
    ownStowage.cargoLines = [{ good: "tacsim:metals", label: "Metals", qty: 5 }];
    const s3Loaded = render(SheetPanel, { props: { app } });
    const pfLoaded = screen.getByLabelText("sheet quest sailing preflight");
    expect(pfLoaded.textContent).toContain("[READY TO LEAVE]");
    expect(pfLoaded.classList.contains("ready")).toBe(false);
    expect(pfLoaded.textContent).toContain("✓ metals 5/5");
    const sailBtn = screen.getByRole("button", { name: /Next: Plan Stickney Yards \(\+ship\/plan stickney\)/i });
    await fireEvent.click(sailBtn);
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan stickney");
    s3Loaded.unmount();

    // 3. Step 6 post-mine with 0t carbon_ore in ship hold -> [RECOVER RIG FIRST] + crimson Recover Rig (+tv/1 recover go), suppresses premature [?] Ready to turn in here
    focusComposer.mockClear();
    ownStowage.cargoKg = 0;
    ownStowage.cargoLines = [];
    quests.applyFrame({
      schema: 1,
      completed: GUIDED_TOUR_KEYS.slice(0, 5).map((key, i) => ({ key, title: `S${i + 1}` })),
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Prospect the Surface",
          next_room_entry: "room.c07_exchange",
          next_step: "Recover rig and return carbon_ore to Rosalind at Ceres Exchange",
          ready_to_finish: true,
          can_finish_now: false,
          finish_cmd: "+quest/finish #31=tok6",
          checkpoints: [
            { id: "buy_license", title: "Buy prospecting license", checked: true, live_ready: true },
            { id: "lease_rig", title: "Lease mining rig", checked: true, live_ready: true },
            { id: "scan_site", title: "Scan site", checked: true, live_ready: true },
            { id: "sound_pocket", title: "Sound pocket", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true },
            { id: "return_exchange", title: "Return to Ceres Exchange", checked: false, live_ready: false },
          ],
        },
      ],
      available: [],
    });
    const s6Recover = render(SheetPanel, { props: { app } });
    const holdRecover = screen.getByLabelText("sheet quest hold readiness");
    expect(holdRecover.textContent).toContain("[RECOVER RIG FIRST]");
    expect(holdRecover.textContent).toContain("+tv/1 recover go");
    expect(holdRecover.classList.contains("recover")).toBe(true);
    const holdSummary0 = screen.getByLabelText("sheet ship hold summary");
    expect(holdSummary0.textContent).toContain("0.0t cargo");
    expect(holdSummary0.textContent).toContain("10t propellant");
    expect(holdSummary0.textContent).toContain("10d provisions");
    // Premature [READY TO LEAVE] and [?] Ready to turn in here must stay hidden until mined ore is recovered
    expect(screen.queryByLabelText("sheet quest sailing preflight")).toBeNull();
    expect(screen.queryByRole("button", { name: /\[\?\] Ready to turn in here/i })).toBeNull();
    const recBtn = screen.getByRole("button", { name: /Next: Recover Rig \(\+tv\/1 recover go\)/i });
    expect(recBtn.classList.contains("recover")).toBe(true);
    await fireEvent.click(recBtn);
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
    s6Recover.unmount();

    // 4. Step 6 after rig recovery (1t carbon_ore stowed) -> [ORE HOLD READY] + [READY TO LEAVE] + [?] Ready to turn in here
    focusComposer.mockClear();
    ownStowage.cargoKg = 1000;
    ownStowage.cargoLines = [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }];
    quests.active[0]!.canFinishNow = true;
    const s6Ready = render(SheetPanel, { props: { app } });
    const holdReady = screen.getByLabelText("sheet quest hold readiness");
    expect(holdReady.textContent).toContain("[ORE HOLD READY]");
    const pfReady = screen.getByLabelText("sheet quest sailing preflight");
    expect(pfReady.textContent).toContain("[READY TO LEAVE]");
    expect(pfReady.classList.contains("ready")).toBe(false);
    expect(pfReady.textContent).toContain("→ Ceres Freeport");
    expect(screen.getByRole("button", { name: /\[\?\] Ready to turn in here/i })).toBeTruthy();
    s6Ready.unmount();

    // 5. Between guided steps at an off-port station (Step 3 done, standing at Ceres while Step 4 giver Jonas is at Stickney) -> 1-click Sail button
    focusComposer.mockClear();
    quests.applyFrame({
      schema: 1,
      completed: GUIDED_TOUR_KEYS.slice(0, 3).map((key, i) => ({ key, title: `S${i + 1}` })),
      active: [],
      available: [],
    });
    (app.tacsim as unknown as { ambient: { port?: string; ownStowage: typeof ownStowage } }).ambient.port = "ceres";
    render(SheetPanel, { props: { app } });
    const offPortSail = screen.getByRole("button", { name: /Sail → Stickney Yards \(\+ship\/plan stickney\)/i });
    await fireEvent.click(offPortSail);
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan stickney");
  });

  it("shows Step 6 pre-expedition preflight warning & Co-op Chandlery restock cue on SheetPanel after Step 5 refit", () => {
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
          ],
        },
      ],
    });
    const app = {
      sheet: { loaded: true, unavailable: false, approval: null, schema: { sections: [] }, data: {} },
      quests,
      tacsim: {
        isAboardShip: false,
        ambient: {
          port: "ceres",
          settledPad: false,
          ownStowage: { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 0, cargoLines: [] },
        },
      },
      refreshSheet: vi.fn(),
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    render(SheetPanel, { props: { app } });
    const pf = screen.getByLabelText("sheet quest sailing preflight");
    expect(pf.textContent).toContain("[PROVISIONS SHORT]");
    expect(pf.textContent).toContain("→ Ceres Landing Site");
    expect(pf.textContent).toContain("Restock provisions at Co-op Chandlery");
  });

  it("shows between-steps off-port preflight readiness and Step Ashore button on SheetPanel when next guided giver is at another port", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      completed: GUIDED_TOUR_KEYS.slice(0, 3).map((key, i) => ({ key, title: `Step ${i + 1}` })),
      active: [],
      available: [],
    });
    const focusComposer = vi.fn();
    const app = {
      sheet: { loaded: true, unavailable: false, approval: null, schema: { sections: [] }, data: {} },
      quests,
      tacsim: {
        isAboardShip: true,
        ambient: {
          port: "ceres",
          docked: true,
          settledPad: false,
          ownStowage: { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 0, cargoLines: [] },
        },
      },
      refreshSheet: vi.fn(),
      focusComposer,
    } as unknown as GameApp;

    render(SheetPanel, { props: { app } });
    const pf = screen.getByLabelText("sheet next guided sailing preflight");
    expect(pf.textContent).toContain("[PROVISIONS SHORT]");
    expect(pf.textContent).toContain("→ Stickney Yards");
    expect(pf.textContent).toContain("Step ashore (+ship/leave) → Co-op Chandlery");

    await fireEvent.click(screen.getByRole("button", { name: "Step Ashore (+ship/leave)" }));
    expect(focusComposer).toHaveBeenCalledWith("+ship/leave");
  });

  it("Wave 187: SheetPanel renders live vessel corridor readiness and active voyage ETA even without quests", () => {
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
    const makeApp = (propellantKg: number, provisionsCrewDays: number, voyage: unknown = null) =>
      ({
        sheet: { loaded: true, unavailable: false, approval: null, schema: { sections: [] }, data: {} },
        quests: new QuestsStore(),
        chart: { frame: chartFrame },
        tacsim: {
          isAboardShip: false,
          selectedDestination: "stickney",
          ambient: {
            ownHullName: "Drift Kestrel",
            port: "ceres",
            docked: !voyage,
            settledPad: false,
            ownStowage: {
              cargoKg: 40_000,
              cargoMaxKg: 100_000,
              propellantKg,
              propellantMaxKg: 80_000,
              provisionsCrewDays,
              cargoLines: [
                { good: "metals", label: "Metals", qty: 30 },
                { good: "water_ice", label: "Water Ice", qty: 10 },
              ],
            },
          },
          trade: { hullId: "#107", hullName: "Drift Kestrel", hullDocked: !voyage, berthState: voyage ? "under_way" : "docked", voyage },
        },
        refreshSheet: vi.fn(),
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    const rLow = render(SheetPanel, { props: { app: makeApp(10_000, 2) } });
    const vcLow = screen.getByLabelText("sheet vessel corridor telemetry");
    expect(vcLow.classList.contains("warn")).toBe(true);
    expect(vcLow.textContent).toContain("Drift Kestrel");
    expect(vcLow.textContent).toContain("[FUEL AND PROVISIONS SHORT]");
    expect(vcLow.textContent).toContain("Fuel 10/50 t (40 t short)");
    expect(vcLow.textContent).toContain("Provisions 2/5 d (3 d short)");
    expect(vcLow.textContent).toContain("~4h 08m real");
    expect(vcLow.textContent).toContain("Cargo ~10400cr");
    rLow.unmount();

    const rOk = render(SheetPanel, { props: { app: makeApp(55_000, 10) } });
    const vcOk = screen.getByLabelText("sheet vessel corridor telemetry");
    expect(vcOk.classList.contains("ready")).toBe(false);
    expect(vcOk.textContent).toContain("[READY TO LEAVE]");
    expect(vcOk.textContent).toContain("Fuel 55/50 t · Provisions 10/5 d");
    expect(vcOk.textContent).toContain("~4h 08m real");
    expect(vcOk.textContent).toContain("Cargo ~10400cr");
    rOk.unmount();

    const rVoy = render(SheetPanel, {
      props: {
        app: makeApp(40_000, 9, {
          status: "under_way",
          origin: "Ceres Freeport",
          destination: "Stickney Yards",
          leg: 1,
          legs: 1,
          etaIcDays: "4.1",
          etaRealSeconds: 14_852,
          capturedAtMs: Date.now(),
          progressPermille: 350,
          summary: "Under way",
        }),
      },
    });
    const vcVoy = screen.getByLabelText("sheet vessel corridor telemetry");
    expect(vcVoy.classList.contains("voyage")).toBe(true);
    expect(vcVoy.textContent).toContain("Under Way");
    expect(vcVoy.textContent).toContain("Under way for Stickney Yards · leg 1 of 1 · arrives in 04:07:32");
    expect(vcVoy.textContent).toContain("Hauling 30t Metals + 10t Water Ice (~10400cr)");
    rVoy.unmount();
  });

  it("Wave KP: badges Hull Wrecked / Docking Active and suppresses ashore/sail CTAs when wrecked, docking, or under way", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [],
      available: [],
      completed: GUIDED_TOUR_KEYS.slice(0, 3).map((key, i) => ({ key, title: `Step ${i + 1}` })),
    });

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

    const makeApp = (opts: {
      hullPct?: number;
      docking?: boolean;
      voyage?: { status: "under_way" | "departing"; destination: string } | null;
    }) =>
      ({
        sheet: { loaded: true, unavailable: false, approval: null, schema: { sections: [] }, data: {} },
        quests,
        chart: { frame: chartFrame },
        picture: {
          spaceMode: opts.docking ? "docking" : "cockpit",
          spaceDockingData: opts.docking ? { active: true, target_label: "Ceres Bay 2" } : null,
        },
        tacsim: {
          isAboardShip: true,
          selectedDestination: "stickney",
          spaceFire: typeof opts.hullPct === "number" ? { hullPct: opts.hullPct } : null,
          ambient: {
            ownHullName: "Drift Kestrel",
            port: "ceres",
            settledPad: false,
            ownStowage: {
              cargoKg: 0,
              cargoMaxKg: 100_000,
              propellantKg: 55_000,
              propellantMaxKg: 80_000,
              provisionsCrewDays: 0,
              cargoLines: [],
            },
          },
          trade: {
            hullId: "#107",
            hullName: "Drift Kestrel",
            hullPort: "ceres",
            voyage: opts.voyage ?? null,
          },
        },
        refreshSheet: vi.fn(),
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // 1. Docked healthy with 0d stores -> what is short + Step Ashore (+ship/leave) + Sail CTA
    const rDocked = render(SheetPanel, { props: { app: makeApp({ hullPct: 90 }) } });
    expect(screen.getByLabelText("sheet vessel corridor telemetry").textContent).toContain("[PROVISIONS SHORT]");
    expect(screen.getByRole("button", { name: "Step Ashore (+ship/leave)" })).toBeTruthy();
    expect(screen.getByRole("button", { name: /Sail → Stickney Yards/ })).toBeTruthy();
    rDocked.unmount();

    // 2. Hull wrecked -> Hull Wrecked badge (.warn, not .ready) & suppresses Step Ashore / Sail CTAs
    const rWreck = render(SheetPanel, { props: { app: makeApp({ hullPct: 0 }) } });
    const vcWreck = screen.getByLabelText("sheet vessel corridor telemetry");
    expect(vcWreck.textContent).toContain("Hull Wrecked");
    expect(vcWreck.classList.contains("warn")).toBe(true);
    expect(vcWreck.classList.contains("ready")).toBe(false);
    expect(screen.queryByRole("button", { name: "Step Ashore (+ship/leave)" })).toBeNull();
    expect(screen.queryByRole("button", { name: /Sail → Stickney Yards/ })).toBeNull();
    expect(screen.getByLabelText("sheet next guided sailing preflight").textContent).not.toContain("Step ashore (+ship/leave)");
    rWreck.unmount();

    // 3. Active 6-DOF docking -> Docking Active badge & suppresses Step Ashore / Sail CTAs
    const rDock = render(SheetPanel, { props: { app: makeApp({ hullPct: 90, docking: true }) } });
    const vcDock = screen.getByLabelText("sheet vessel corridor telemetry");
    expect(vcDock.textContent).toContain("Docking Active");
    expect(vcDock.classList.contains("ready")).toBe(false);
    expect(screen.queryByRole("button", { name: "Step Ashore (+ship/leave)" })).toBeNull();
    expect(screen.queryByRole("button", { name: /Sail → Stickney Yards/ })).toBeNull();
    expect(screen.getByLabelText("sheet next guided sailing preflight").textContent).not.toContain("Step ashore (+ship/leave)");
    rDock.unmount();

    // 4. Under way -> Under Way badge & suppresses Step Ashore CTA / ashore hint
    const rVoy = render(SheetPanel, {
      props: { app: makeApp({ hullPct: 90, voyage: { status: "under_way", destination: "Stickney Yards" } }) },
    });
    expect(screen.getByLabelText("sheet vessel corridor telemetry").textContent).toContain("Under Way");
    expect(screen.queryByRole("button", { name: "Step Ashore (+ship/leave)" })).toBeNull();
    expect(screen.getByLabelText("sheet next guided sailing preflight").textContent).not.toContain("Step ashore (+ship/leave)");
    rVoy.unmount();
  });

  it("Wave LD: guards tracked quest suggested commands and Jobs Board CTA during hull wreck, docking, and active voyage", () => {
    const makeSheetApp = (
      quests: QuestsStore,
      opts: { hullPct?: number; docking?: boolean; voyage?: { status: "departing" | "under_way"; destination: string } | null },
    ) =>
      ({
        sheet: { loaded: true, unavailable: false, approval: null, schema: { sections: [] }, data: {} },
        quests,
        chart: { frame: null },
        picture: {
          spaceMode: opts.docking ? "docking" : "cockpit",
          spaceDockingData: opts.docking ? { active: true, target_label: "Ceres Bay 2" } : null,
        },
        tacsim: {
          isAboardShip: true,
          spaceFire: typeof opts.hullPct === "number" ? { hullPct: opts.hullPct } : null,
          ambient: { ownHullName: "Drift Kestrel", port: "ceres", settledPad: false },
          trade: { hullId: "#107", hullName: "Drift Kestrel", hullPort: "ceres", voyage: opts.voyage ?? null },
        },
        refreshSheet: vi.fn(),
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // 1. Active quest suggesting +market/list: visible when healthy docked, hidden aboard when hull wrecked, docking, or departing
    const activeQuests = new QuestsStore();
    activeQuests.applyFrame({
      schema: 1,
      active: [
        {
          key: "q.restock",
          title: "Stock Locker",
          category: "guided",
          next_step: "Check listings (+market/list)",
          checkpoints: [
            { id: "c1", title: "Buy stores", instructions: "Run +market/list", checked: false, live_ready: false },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const rOk = render(SheetPanel, { props: { app: makeSheetApp(activeQuests, { hullPct: 90 }) } });
    expect(screen.getByRole("button", { name: /\+market\/list/i })).toBeTruthy();
    rOk.unmount();

    const rWreck = render(SheetPanel, { props: { app: makeSheetApp(activeQuests, { hullPct: 0 }) } });
    expect(screen.queryByRole("button", { name: /\+market\/list/i })).toBeNull();
    rWreck.unmount();

    const rDock = render(SheetPanel, { props: { app: makeSheetApp(activeQuests, { hullPct: 90, docking: true }) } });
    expect(screen.queryByRole("button", { name: /\+market\/list/i })).toBeNull();
    rDock.unmount();

    const rDep = render(SheetPanel, {
      props: { app: makeSheetApp(activeQuests, { hullPct: 90, voyage: { status: "departing", destination: "Stickney" } }) },
    });
    expect(screen.queryByRole("button", { name: /\+market\/list/i })).toBeNull();
    rDep.unmount();

    // 2. Completed all 7 guided steps: Jobs Board (+market/jobs) shown docked healthy, hidden aboard when wrecked/departing
    const doneQuests = new QuestsStore();
    doneQuests.applyFrame({
      schema: 1,
      active: [],
      available: [],
      completed: GUIDED_TOUR_KEYS.map((key, i) => ({ key, title: `Step ${i + 1}` })),
    });

    const rJobsOk = render(SheetPanel, { props: { app: makeSheetApp(doneQuests, { hullPct: 90 }) } });
    expect(screen.getByRole("button", { name: "Jobs Board (+market/jobs)" })).toBeTruthy();
    rJobsOk.unmount();

    const rJobsWreck = render(SheetPanel, { props: { app: makeSheetApp(doneQuests, { hullPct: 0 }) } });
    expect(screen.queryByRole("button", { name: "Jobs Board (+market/jobs)" })).toBeNull();
    rJobsWreck.unmount();
  });
});
