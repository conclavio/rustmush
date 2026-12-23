// @vitest-environment jsdom

import { tick } from "svelte";
import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { fromStore, writable } from "svelte/store";
import { afterEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import type { GameApp } from "$lib/game.svelte";
import { GUIDED_TOUR_KEYS, QuestsStore } from "$lib/stores/quests.svelte";
import { TacsimPortStore } from "$lib/stores/tacsim.svelte";
import { SequentialBatchDispatcher, foldSortieBoardLines } from "$lib/tacsim/economy";
import { featureSwitches } from "$lib/tacsim/featureSwitches";
import {
  buildFallbackGoodsTable,
  computeBulletinArbitrageOpportunities,
  decodePortTradeFeed,
  emptyPortTradeSnapshot,
  findBestOutboundArbitrageForPort,
  pickCheapestVendorAsk,
} from "$lib/tacsim/trade";

function makeApp(
  quests: QuestsStore,
  activeModal: "coop" | "rig" | "sailing" | "trade" | "inventory" | "sim",
  stowage = {
    cargoKg: 0,
    cargoMaxKg: 100_000,
    cargoL: 0,
    cargoMaxL: 120_000,
    propellantKg: 12_000,
    propellantMaxKg: 80_000,
    provisionsCrewDays: 0,
    provisionsMaxCrewDays: 120,
    cargoLines: [] as Array<{ good: string; label: string; qty: number; movableQty?: number; unit: string; massKg: number }>,
  },
): GameApp {
  // Reactive, as in the real store: a desk that opens another dialog runs every effect on it.
  const modal = fromStore(writable(activeModal));
  return {
    quests,
    tacsim: {
      get activeModal() {
        return modal.current;
      },
      set activeModal(next) {
        modal.current = next;
      },
      coopSuggestedHull: "Starling",
      activeHullRef: "#99",
      selectedDestination: "stickney",
      selectedQtyPreset: 1,
      goodsById: new Map(),
      marketHistoryLines: [],
      sailingOrderLines: [],
      coopStatementLines: [],
      activeRosterLines: [],
      activeContractLines: [],
      personalMarketLines: [],
      bayReportLines: [],
      coreDeskLines: [],
      accountStandingLines: [],
      sortieBoardLines: [],
      pilotConditionLines: [],
      modalLog: [],
      logAsk: vi.fn(),
      logStoppedBatch: vi.fn(),
      focusedNpc: null,
      detailModal: null,
      ambient: { ownHullName: "Starling", hullName: "Starling", simSlots: [] },
      trade: {
        venueLabel: "Ceres",
        creditsText: "5,000.00cr",
        creditsMinor: 500_000,
        stowage,
        asks: [],
        bids: [],
        hasMore: false,
        nextAfterId: null,
        simulator: null,
      },
      closeModal: vi.fn(),
      requestPortTrade: vi.fn(),
      batchDispatcher: new SequentialBatchDispatcher(),
      notifyBatchReceipt(): boolean {
        return (this as { batchDispatcher: SequentialBatchDispatcher }).batchDispatcher.onReceipt();
      },
    },
  } as unknown as GameApp;
}

/** The server files each sailing order of a run in turn, so the client sends the next one. */
function fileEachOrder(app: GameApp): void {
  for (let n = 1; app.tacsim.batchDispatcher.isInFlight; n += 1) {
    app.tacsim.batchDispatcher.observeServerLine(`Order ${n} filed: an order. The sailing plan is at revision ${n}.`);
  }
}

afterEach(() => {
  featureSwitches.tradeLoops = false;
});

/** The buttons and lists of the trade desks (review 53a, unit T-2). */
describe("TacsimPortModals desk buttons and lists", () => {
  async function trade(tab: string, set: (tacsim: GameApp["tacsim"]) => void = () => {}) {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "trade");
    set(app.tacsim);
    render(TacsimPortModals, { props: { app, onCmd } });
    if (tab) await fireEvent.click(screen.getByRole("button", { name: tab }));
    onCmd.mockClear();
    return { app, onCmd };
  }
  const press = (name: string | RegExp, box: ReturnType<typeof within> | typeof screen = screen) =>
    fireEvent.click(box.getByRole("button", { name }));

  it("says how many commands were left when the dialog closes in a run (B-229)", async () => {
    const { app } = await trade("");
    app.tacsim.batchDispatcher.enqueue(["+market/withdraw 1", "+market/withdraw 2", "+market/withdraw 3"], () => {});
    app.tacsim.activeModal = null;
    await tick();
    expect(app.tacsim.logStoppedBatch).toHaveBeenCalledWith("The window closed.", 2);
  });

  it("dry-runs an authored route by its id, and departs only from a dry run (B-242)", async () => {
    const { onCmd } = await trade("Works & Yard", (t) => (t.journeyWorkshopLines = ["No carrier journeys."]));
    const desk = within(screen.getByLabelText("carrier journey planner controls"));
    await fireEvent.input(desk.getByPlaceholderText("Carrier (#id or name)"), { target: { value: "#77" } });
    await fireEvent.input(desk.getByPlaceholderText(/^Route id/), { target: { value: "ceres_stickney" } });
    await press("Dry-Run Plan", desk);
    expect(onCmd.mock.calls).toEqual([["@journey/plan #77=ceres_stickney"]]);
    expect(desk.queryByRole("button", { name: /Depart/ })).toBeNull();
  });

  it("asks for the history of one flight (B-245)", async () => {
    const { onCmd } = await trade("Jobs & Crew", (t) => {
      t.sortieBoardLines = [
        "Open operation 12:4:3; accepted draft revision 2.\nSlot 1: unit #201 — last confirmed field; history: +sortie/history #201:1.",
      ];
    });
    await press("History", within(screen.getByLabelText("sortie roster slots")));
    expect(onCmd.mock.calls).toEqual([["+sortie/history #201:1"]]);
  });

  it("shows under a treasury list how many rows are left out (B-246)", () => {
    const app = makeApp(new QuestsStore(), "coop");
    app.tacsim.treasuryDeskLines = ["#1 Ops cr = 9.00cr [Active]", "(3 more)", "Approval required: request #9. Nothing has moved."];
    render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
    expect(screen.getByLabelText("visible treasury accounts").textContent).toContain("3 more not shown.");
    expect(screen.getByText("Approval required: request #9. Nothing has moved.")).toBeTruthy();
  });

  it("reads the plan again after a skip (B-250)", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "sailing");
    app.tacsim.sailingOrderLines = ["Sailing plan for Starling (rev 3, active):\n1. depart stickney — next"];
    render(TacsimPortModals, { props: { app, onCmd } });
    onCmd.mockClear();
    await press("Skip");
    expect(onCmd.mock.calls).toEqual([["+ship/order skip 1"], ["+ship/orders"]]);
  });

  it("hides a desk with data until the next answer (B-263)", async () => {
    const { app } = await trade("Works & Yard", (t) => (t.journeyWorkshopLines = ["No carrier journeys."]));
    const desk = () => screen.queryByLabelText("carrier journeys and mind workshop desk");
    await press("Hide", within(desk()!));
    expect(desk()).toBeNull();
    // The desk's own data stays for the cards that read it.
    expect(app.tacsim.journeyWorkshopLines).toHaveLength(1);
  });

  it("asks every board question of the chosen port, and past prices of the port here (B-265, Q-53-10)", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1, active: [], available: [],
      completed: GUIDED_TOUR_KEYS.map((k, i) => ({ key: k, title: `Step ${i + 1}` })),
    });
    const onCmd = vi.fn();
    render(TacsimPortModals, { props: { app: makeApp(quests, "trade"), onCmd } });
    await press("24-Week History");
    onCmd.mockClear();
    await fireEvent.change(screen.getByLabelText("public depth venue"), { target: { value: "stickney" } });
    expect(onCmd.mock.calls).toEqual([["+market/depth tacsim:volatiles market=stickney"]]);
    onCmd.mockClear();
    await press("24-Week History");
    await press("Load 24-Week Trend");
    expect(onCmd.mock.calls).toEqual([["+market/history tacsim:volatiles"], ["+market/history tacsim:volatiles"]]);
    await press("Jobs & Crew");
    await fireEvent.change(screen.getByLabelText("job board venue"), { target: { value: "luna" } });
    onCmd.mockClear();
    await press("Haulage Contracts");
    await press("Survey Commissions");
    expect(onCmd.mock.calls).toEqual([["+market/jobs haul market=luna"], ["+market/jobs survey market=luna"]]);
  });

  it("takes a stacked escort in the player's own hull, on the second press (B-261)", async () => {
    const { app, onCmd } = await trade("Works & Yard", (t) => {
      t.jobBoardLines = [
                "Escort: escort Slack Water to Stickney Yards. Pays 900.00cr.",
        "  3 IC days; posted by Capt. Take it: +escort/accept 402 with=<hull>",
      ];
    });
    await press("Smelt & Route Advisor");
    await press("Accept Escort");
    expect(onCmd).not.toHaveBeenCalled();
    await press("Confirm Accept Escort");
    expect(onCmd.mock.calls).toEqual([["+escort/accept 402 with=#99 go"]]);
    expect(app.tacsim.activeHullRef).toBe("#99");
  });

  it("previews a salvage claim, and files it on the second press (B-262)", async () => {
    const { onCmd } = await trade("Works & Yard", (t) => {
      t.salvageDeskLines = ["#901 the Prospector Alpha — recovered at Kerwan, in the Phoenix's bay; unfiled; salvor."];
    });
    await press("Smelt & Route Advisor");
    await press("File Claim");
    await press("Confirm File Claim");
    expect(onCmd.mock.calls).toEqual([["+salvage/claim #901"], ["+salvage/claim #901 go"]]);
  });

  it("collects the goods of an order that was canceled or failed (B-268)", async () => {
    const { onCmd } = await trade("Works & Yard", (t) => {
      t.industryOrderLines = ["The works here: 3 slots, 1 free.", "  Order 5: smelt_metals x2, cancelled.", "  Order 6: smelt_metals x1, failed."];
    });
    for (const button of screen.getAllByRole("button", { name: "Collect Returned Goods" })) await fireEvent.click(button);
    expect(onCmd.mock.calls).toEqual([["+works/collect 5"], ["+works/collect 6"]]);
  });

  it("releases each claim on an asset, and attests the condition that the player names (B-270)", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "coop");
    const custody = fromStore(writable(["asset #77 — title #42 [Active]", "  encumbrances: 3"]));
    Object.defineProperty(app.tacsim, "fleetCustodyLines", { get: () => custody.current });
    app.tacsim.treasuryDeskLines = ['#14 "Tow" — active (2 parties)'];
    render(TacsimPortModals, { props: { app, onCmd } });
    onCmd.mockClear();
    await press("Release Claim #2");
    await press("Confirm Release #2");
    // The server numbers the claims that are left from 1 again.
    expect(onCmd.mock.calls).toEqual([["@asset/release #77=2"], ["@asset/show #77"]]);
    expect(screen.queryByRole("button", { name: /Release/ })).toBeNull();
    custody.current = [...custody.current, "asset #77 — title #42 [Active]", "  encumbrances: 2"];
    await tick();
    expect(screen.getAllByRole("button", { name: /Release/ }).map((b) => b.textContent?.trim())).toEqual(["Release Claim #1", "Release Claim #2"]);
    const attest = () => screen.getByRole("button", { name: /Attest/ }) as HTMLButtonElement;
    expect(attest().disabled).toBe(true);
    await fireEvent.input(screen.getByLabelText("contract attest condition index"), { target: { value: "0" } });
    await fireEvent.click(attest());
    await fireEvent.click(attest());
    expect(onCmd).toHaveBeenLastCalledWith("@contract/attest #14=0");
  });
});

describe("TacsimPortModals Dray-P Vehicle Bay and Co-op Refit quest guidance", () => {
  it("renders live empty-hold readiness inside Co-op Desk for Step 5 refit", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit Dray-P",
              instructions: "Run +coop/refit prospector.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const blocked = render(TacsimPortModals, {
      props: {
        app: makeApp(quests, "coop", {
          cargoKg: 2000,
          cargoMaxKg: 100_000,
          cargoL: 1000,
          cargoMaxL: 120_000,
          propellantKg: 12_000,
          propellantMaxKg: 80_000,
          provisionsCrewDays: 4,
          provisionsMaxCrewDays: 120,
          cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2, unit: "u", massKg: 2000 }],
        }),
        onCmd: vi.fn(),
      },
    });
    const blockedStrip = screen.getByLabelText("refit hold readiness");
    expect(blockedStrip.textContent).toContain("[CLEAR HOLD FIRST]");
    expect(blockedStrip.textContent).toContain("Propellant 12 t OK");
    blocked.unmount();

    render(TacsimPortModals, {
      props: { app: makeApp(quests, "coop"), onCmd: vi.fn() },
    });
    const readyStrip = screen.getByLabelText("refit hold readiness");
    expect(readyStrip.textContent).toContain("[READY TO REFIT]");
    expect(readyStrip.textContent).toContain("✓ Cargo empty");
    expect(readyStrip.textContent).toContain("Stores 0 d OK");
  });

  it("renders Step 6 prospecting checklist and 1-click rig/prep commands inside Dray-P Vehicle Bay modal", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "Run +tv/1 scan go.", checked: false, live_ready: false },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "Run +tv/1 sound go.", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "Run +tv/1 mine go.", checked: false, live_ready: false },
          ],
        },
      ],
    });
    const onCmd = vi.fn();
    render(TacsimPortModals, { props: { app: makeApp(quests, "rig"), onCmd } });

    const banner = screen.getByLabelText("active quest rig bay guidance");
    expect(banner.textContent).toContain("Scan, Sound, and Mine a Landing Site");
    expect(banner.textContent).toContain("carbon_ore");

    await fireEvent.click(screen.getByRole("button", { name: /Scan Site \(\+tv\/1 scan go\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+tv/1 scan go");

    await fireEvent.click(screen.getByRole("button", { name: /License \(\+license\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+license");

    await fireEvent.click(screen.getByRole("button", { name: /Ground Chart \(\+chart\/ground\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+chart/ground");
  });

  it("renders Sailing Plan pre-flight readiness strip and switches to Exchange when missing fuel, stores, or quest cargo", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney Yards",
              instructions: "Check +ship/plan stickney and sell at Stickney Yards.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const blockedApp = makeApp(quests, "sailing", {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 0,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2, unit: "u", massKg: 2000 }],
    });
    const blocked = render(TacsimPortModals, { props: { app: blockedApp, onCmd: vi.fn() } });
    const blockedStrip = screen.getByLabelText("sailing pre-flight readiness");
    expect(blockedStrip.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(blockedStrip.textContent).toContain("✗ Propellant 0 t");
    expect(blockedStrip.textContent).toContain("✗ Stores 0 d");
    expect(blockedStrip.textContent).toContain("✗ metals 2/5");
    await fireEvent.click(screen.getByRole("button", { name: /Open Exchange/i }));
    expect(blockedApp.tacsim.activeModal).toBe("trade");
    blocked.unmount();

    const readyApp = makeApp(quests, "sailing", {
      cargoKg: 5000,
      cargoMaxKg: 100_000,
      cargoL: 2500,
      cargoMaxL: 120_000,
      propellantKg: 14_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5, unit: "u", massKg: 5000 }],
    });
    render(TacsimPortModals, { props: { app: readyApp, onCmd: vi.fn() } });
    const readyStrip = screen.getByLabelText("sailing pre-flight readiness");
    expect(readyStrip.textContent).toContain("[RUN +SHIP/PLAN]");
    expect(readyStrip.classList.contains("ready")).toBe(false);
    expect(readyStrip.textContent).toContain("Propellant 14 t");
    expect(readyStrip.textContent).toContain("Stores 10 d");
    expect(readyStrip.textContent).toContain("✓ metals 5/5");
  });

  it("auto-selects between-steps Next Guided Offer port in Sailing Plan when off-station and hides once at that port", async () => {
    const quests = new QuestsStore();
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

    // At Ceres between Steps 3 & 4 -> auto-selects Stickney Yards, renders banner + pre-flight check
    const offStationApp = makeApp(quests, "sailing", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 8,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    offStationApp.tacsim.selectedDestination = "ceres";
    const onCmd = vi.fn();
    const first = render(TacsimPortModals, { props: { app: offStationApp, onCmd } });

    const banner = await screen.findByRole("status", { name: "active quest destination" });
    expect(banner.textContent).toContain("DESTINATION: STICKNEY YARDS");
    expect(banner.textContent).toContain("Next Guided (4/7): Return Load");
    expect(offStationApp.tacsim.selectedDestination).toBe("stickney");
    expect(screen.getByLabelText("sailing pre-flight readiness").textContent).toContain("[RUN +SHIP/PLAN]");
    await fireEvent.click(screen.getByRole("button", { name: /File Sailing Plan/i }));
    expect(onCmd).toHaveBeenCalledWith("+ship/plan stickney");
    first.unmount();

    // Already at Stickney Yards -> clears off-station Next Guided banner
    const atPortApp = makeApp(quests, "sailing");
    (atPortApp.tacsim.trade as unknown as { venueLabel: string }).venueLabel = "Stickney Yards";
    render(TacsimPortModals, { props: { app: atPortApp, onCmd: vi.fn() } });
    expect(screen.queryByRole("status", { name: "active quest destination" })).toBeNull();
  });

  it("shows direct Accept Now and Complete Now quest buttons in NPC Talk modal with name-fallback matching", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_markers: [
        { npc_id: "#18", npc_name: "Maren Halvorsen", marker: "available", quest_title: "First Papers at the Registry" },
      ],
      available: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          giver_id: "#18",
          giver_name: "Maren Halvorsen",
          turn_in_id: "#19",
          turn_in_name: "Ilse Oduya-Brandt",
          accept_cmd: "+quest/accept #18=tok1",
          checkpoints: [],
        },
      ],
      active: [],
      completed: [],
    });

    const offerApp = makeApp(quests, "trade");
    (offerApp.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string } }).activeModal = "npc";
    (offerApp.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string } }).focusedNpc = {
      id: "pack-maren",
      name: "Maren Halvorsen",
      bio: "Port Watch clerk",
    };
    const onCmd1 = vi.fn();
    const first = render(TacsimPortModals, { props: { app: offerApp, onCmd: onCmd1 } });
    expect(screen.getByRole("button", { name: /\[!\] Open Quest Dialog: First Papers at the Registry/i })).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /\[!\] Accept Now/i }));
    expect(onCmd1).toHaveBeenCalledWith("+quest/accept #18=tok1");
    expect(offerApp.tacsim.closeModal).toHaveBeenCalled();
    first.unmount();

    // Ready-to-finish active quest on Ilse -> shows [?] Turn In Quest + [?] Complete Now
    quests.applyFrame({
      schema: 1,
      room_markers: [
        { npc_id: "#19", npc_name: "Ilse Oduya-Brandt", marker: "turn_in", quest_title: "First Papers at the Registry" },
      ],
      active: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          giver_id: "#18",
          giver_name: "Maren Halvorsen",
          turn_in_id: "#19",
          turn_in_name: "Ilse Oduya-Brandt",
          ready_to_finish: true,
          can_finish_now: true,
          finish_cmd: "+quest/finish #19=tok2",
          checkpoints: [],
        },
      ],
      available: [],
      completed: [],
    });
    const finishApp = makeApp(quests, "trade");
    (finishApp.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string } }).activeModal = "npc";
    (finishApp.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string } }).focusedNpc = {
      id: "pack-ilse",
      name: "Ilse Oduya-Brandt",
      bio: "Co-op Registrar",
    };
    const onCmd2 = vi.fn();
    render(TacsimPortModals, { props: { app: finishApp, onCmd: onCmd2 } });
    expect(screen.getByRole("button", { name: /\[?\] Turn In Quest: First Papers at the Registry/i })).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /\[?\] Complete Now/i }));
    expect(onCmd2).toHaveBeenCalledWith("+quest/finish #19=tok2");
  });

  it("advances Step 2 Exchange guidance past loaded provisions to propellant and narrows loaded Step 3 metals to SELL bids", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy at least 10 provisions at Ceres Co-op Chandlery",
              instructions: "Buy 10 provisions.",
              checked: false,
              live_ready: false,
            },
            {
              id: "buy_propellant",
              title: "Buy at least 5 tonnes of propellant at Ceres Exchange Hall",
              instructions: "Buy 5 propellant.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const step2App = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 0,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (step2App.tacsim.trade as unknown as { asks: unknown[] }).asks = [
      {
        listingId: 11,
        goodId: "tacsim:provisions",
        itemName: "Provisions",
        vendorName: "Chandlery",
        quantity: 20,
        unit: "d",
        unitPriceText: "10 cr",
      },
      {
        listingId: 12,
        goodId: "tacsim:propellant",
        itemName: "Propellant",
        vendorName: "Exchange",
        quantity: 40,
        unit: "t",
        unitPriceText: "18 cr",
      },
    ];
    const first = render(TacsimPortModals, { props: { app: step2App, onCmd: vi.fn() } });
    const banner2 = screen.getByRole("status", { name: "active quest trade guidance" });
    expect(banner2.textContent).toContain("BUY");
    expect(banner2.textContent).toContain("5 × PROPELLANT");
    expect(banner2.textContent).toContain("10 PROVISIONS");
    await fireEvent.click(screen.getByRole("button", { name: /Set Quest Qty \(5\)/i }));
    expect(step2App.tacsim.selectedQtyPreset).toBe(5);
    first.unmount();

    // Step 3 with 5t metals already loaded -> banner narrows from BUY/SELL to SELL and highlights Standing Bid only
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Buy 5 metals and sell with +market/sell at Stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const step3App = makeApp(quests, "trade", {
      cargoKg: 5000,
      cargoMaxKg: 100_000,
      cargoL: 2500,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5, unit: "u", massKg: 5000 }],
    });
    (step3App.tacsim.trade as unknown as { asks: unknown[]; bids: unknown[] }).asks = [
      {
        listingId: 21,
        goodId: "tacsim:metals",
        itemName: "Metals",
        vendorName: "Ask Desk",
        quantity: 10,
        unit: "t",
        unitPriceText: "100 cr",
      },
    ];
    (step3App.tacsim.trade as unknown as { bids: unknown[] }).bids = [
      {
        listingId: 22,
        goodId: "tacsim:metals",
        itemName: "Metals",
        vendorName: "Kasei Receiving",
        quantity: 20,
        unit: "t",
        unitPriceText: "145 cr",
      },
    ];
    const { container } = render(TacsimPortModals, { props: { app: step3App, onCmd: vi.fn() } });
    const banner3 = screen.getByRole("status", { name: "active quest trade guidance" });
    expect(banner3.textContent).toContain("SELL");
    expect(banner3.textContent).not.toContain("BUY/SELL");
    expect(banner3.textContent).toContain("5 × METALS");
    const matchedRows = container.querySelectorAll(".lrow.quest-match");
    expect(matchedRows).toHaveLength(1);
    expect(matchedRows[0]?.textContent).toContain("Kasei Receiving");
  });

  it("auto-selects and highlights the tracked quest commodity in 24-Week History", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Buy 5 metals and sell with +market/sell at Stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const app = makeApp(quests, "trade");
    const onCmd = vi.fn();
    const first = render(TacsimPortModals, { props: { app, onCmd } });

    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    expect(onCmd).toHaveBeenCalledWith("+market/history tacsim:metals");
    const banner = screen.getByRole("status", { name: "active quest history guidance" });
    expect(banner.textContent).toContain("24-WEEK TREND: METALS");
    expect(screen.getByRole("button", { name: /\[Q\] Refined Metals/i })).toBeTruthy();
    first.unmount();

    // Also verify Step 7 mined carbon_ore uses exact tacsim:carbon_ore history command
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell 1t carbon_ore at Stickney",
              instructions: "Sell carbon_ore with +market/sell.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const app7 = makeApp(quests, "trade");
    const onCmd7 = vi.fn();
    render(TacsimPortModals, { props: { app: app7, onCmd: onCmd7 } });
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    expect(onCmd7).toHaveBeenCalledWith("+market/history tacsim:carbon_ore");
    expect(screen.getByRole("status", { name: "active quest history guidance" }).textContent).toContain(
      "CARBON ORE",
    );
  });

  it("shows corridor haulage and surface survey quest cross-links inside Jobs & Crew board", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Run +ship/plan stickney and sell at Stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const app3 = makeApp(quests, "trade");
    const onCmd3 = vi.fn();
    const first = render(TacsimPortModals, { props: { app: app3, onCmd: onCmd3 } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const banner3 = screen.getByRole("status", { name: "active quest jobs guidance" });
    expect(banner3.textContent).toContain("CORRIDOR HAULAGE -> STICKNEY YARDS");
    expect(screen.getByRole("button", { name: /\[Q\] Haulage/i })).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /Filter Haulage/i }));
    expect(onCmd3).toHaveBeenCalledWith("+market/jobs haul");
    first.unmount();

    // Step 6 surface prospecting highlights Survey Commissions instead
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Run a surface scan at a Ceres landing site",
              instructions: "Run +tv/1 scan go.",
              checked: false,
              live_ready: false,
            },
            {
              id: "mine_carbon_ore",
              title: "Mine 1t carbon_ore",
              instructions: "Run +tv/1 mine go.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const app6 = makeApp(quests, "trade");
    const onCmd6 = vi.fn();
    render(TacsimPortModals, { props: { app: app6, onCmd: onCmd6 } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const banner6 = screen.getByRole("status", { name: "active quest jobs guidance" });
    expect(banner6.textContent).toContain("SURFACE SURVEY COMMISSIONS");
    expect(screen.getByRole("button", { name: /\[Q\] Survey/i })).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /Filter Surveys/i }));
    expect(onCmd6).toHaveBeenCalledWith("+market/jobs survey");
  });

  it("prioritizes ready turn-in over available offers and shows extra quest count inside NPC Talk modal", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Registry & Co-op Desk",
      room_markers: [
        {
          npc_id: "#50",
          npc_name: "Ilse Oduya-Brandt",
          marker: "available",
          symbol: "!",
          quest_key: GUIDED_TOUR_KEYS[1],
          quest_title: "Locker & Tanks",
          category: "guided",
        },
        {
          npc_id: "#50",
          npc_name: "Ilse Oduya-Brandt",
          marker: "turn_in",
          symbol: "?",
          quest_key: GUIDED_TOUR_KEYS[0],
          quest_title: "First Papers at the Registry",
          category: "guided",
        },
      ],
      available: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Locker & Tanks",
          category: "guided",
          giver_id: "#50",
          giver_name: "Ilse Oduya-Brandt",
          accept_cmd: "+quest/accept #50=tok2",
        },
      ],
      active: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          category: "guided",
          giver_id: "#42",
          giver_name: "Maren Halvorsen",
          turn_in_id: "#50",
          turn_in_name: "Ilse Oduya-Brandt",
          ready_to_finish: true,
          can_finish_now: true,
          finish_cmd: "+quest/finish #50=tok1",
          checkpoints: [],
        },
      ],
      completed: [],
    });

    const app = makeApp(quests, "trade");
    Object.assign(app.tacsim, {
      activeModal: "npc",
      focusedNpc: {
        id: "#50",
        name: "Ilse Oduya-Brandt",
        bio: "Registry clerk",
        isNpc: true,
      },
    });
    const onCmd = vi.fn();
    render(TacsimPortModals, { props: { app, onCmd } });

    const turnInBtn = screen.getByRole("button", {
      name: /\[\?\] Turn In Quest: First Papers at the Registry \(\+1 more\)/i,
    });
    expect(turnInBtn).toBeTruthy();

    const finishBtn = screen.getByRole("button", { name: /\[\?\] Complete Now/i });
    await fireEvent.click(finishBtn);
    expect(onCmd).toHaveBeenCalledWith("+quest/finish #50=tok1");
  });

  it("sorts quest-matching Port Asks and Standing Bids first in Commodity Exchange", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5t metals and sell at Stickney",
              instructions: "Buy 5t metals at Exchange and +market/sell at Stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const app = makeApp(quests, "trade");
    app.tacsim.trade.asks = [
      {
        listingId: 10,
        goodId: "tacsim:silicates",
        itemName: "Silicates",
        vendorName: "Ceres Depot",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 500,
        unitPriceText: "5.00cr",
      },
      {
        listingId: 11,
        goodId: "tacsim:metals",
        itemName: "Metals",
        vendorName: "Ceres Exchange",
        quantity: 15,
        unit: "t",
        unitPriceMinor: 1500,
        unitPriceText: "15.00cr",
      },
    ] as unknown as typeof app.tacsim.trade.asks;
    app.tacsim.trade.bids = [
      {
        listingId: 20,
        goodId: "tacsim:water_ice",
        itemName: "Water Ice",
        vendorName: "Stickney Yards",
        quantity: 30,
        unit: "t",
        unitPriceMinor: 800,
        unitPriceText: "8.00cr",
      },
      {
        listingId: 21,
        goodId: "tacsim:metals",
        itemName: "Metals",
        vendorName: "Kasei Receiving",
        quantity: 12,
        unit: "t",
        unitPriceMinor: 2200,
        unitPriceText: "22.00cr",
      },
    ] as unknown as typeof app.tacsim.trade.bids;

    const { container } = render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
    const cols = [...container.querySelectorAll("section.tcol")];
    expect(cols).toHaveLength(2);
    const askRows = [...cols[0]!.querySelectorAll(".lrow")];
    const bidRows = [...cols[1]!.querySelectorAll(".lrow")];
    expect(askRows[0]!.classList.contains("quest-match")).toBe(true);
    expect(askRows[0]!.textContent).toContain("[QUEST] Metals");
    expect(bidRows[0]!.classList.contains("quest-match")).toBe(true);
    expect(bidRows[0]!.textContent).toContain("[QUEST] Metals");
  });

  it("B-473: a lot that is sold only whole is offered whole, and no plan takes a part of it", async () => {
    const lot = { side: "ask", vendor_name: "Kira", is_personal: true, funded: true };
    const trade = decodePortTradeFeed(
      {
        enabled: true,
        venue: "ceres",
        balance_minor: 5_000_000,
        listings: [
          { ...lot, id: 90, good: "metals", available_qty: 40, unit_price_minor: 1500, is_exact_lot: true },
          { ...lot, id: 80, good: "propellant", available_qty: 40, unit_price_minor: 3000, is_exact_lot: true },
          { ...lot, id: 65, good: "propellant", available_qty: 5000, unit_price_minor: 4000, is_exact_lot: false },
        ],
      },
      new Map(),
      emptyPortTradeSnapshot(),
    );
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          checkpoints: [
            { id: "deliver_metals", title: "Buy 5t metals", instructions: "Buy 5t metals at Exchange.", checked: false, live_ready: false },
          ],
        },
      ],
    });
    const app = makeApp(quests, "trade");
    Object.assign(app.tacsim, { selectedQtyPreset: 10, buyListingAtomic: vi.fn() });
    app.tacsim.trade.asks = trade.asks;
    const { container } = render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
    const row = (id: number) =>
      within([...container.querySelectorAll<HTMLElement>("section.tcol .lrow")].find((r) => r.textContent!.includes(`#${id} `))!);

    expect(row(90).getByText(/40 t avail · sold whole/)).toBeTruthy();
    for (const step of ["Decrease", "Increase", "Max"])
      expect(row(90).getByRole<HTMLButtonElement>("button", { name: new RegExp(`^${step} quantity`) }).disabled).toBe(true);
    expect(row(90).queryByText(/\(Quest\)/)).toBeNull();
    await fireEvent.click(row(90).getByRole("button", { name: "Buy 40 t" }));
    expect(app.tacsim.buyListingAtomic).toHaveBeenCalledWith(trade.asks[0], 40);
    expect(row(65).queryByText(/sold whole/)).toBeNull();
    expect(row(65).getByRole("button", { name: "Buy 10 t" })).toBeTruthy();

    // A plan sets its own amount: the cheaper fuel is no use to it, and a run needs a bid for the whole lot.
    expect(pickCheapestVendorAsk(trade.asks, "propellant")?.listingId).toBe(65);
    const runs = (bidQty: number) => {
      const bid = { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 31_000, bestBidText: null, bidQty };
      const marketBulletins = {
        publishedIcDay: 21, publishedIcSecs: 0, ageIcHours: 2, cadence: "daily",
        byGood: { metals: [{ ...bid, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false }] },
      };
      const common = { asks: trade.asks, marketBulletins, goodsById: buildFallbackGoodsTable(), stowage: app.tacsim.trade.stowage, creditsMinor: 5_000_000 };
      return [
        findBestOutboundArbitrageForPort({ ...common, destPort: "stickney" })?.loadableQty,
        computeBulletinArbitrageOpportunities({ ...common, venue: "ceres" })[0]?.qty,
      ];
    };
    expect(runs(10)).toEqual([undefined, undefined]);
    expect(runs(50)).toEqual([40, 40]);
  });

  it("sorts the quest destination card first in Sailing Plan, marks current port [HERE], and shows Step 6 ground expedition banner", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney Yards",
              instructions: "File +ship/plan stickney and sell at Stickney Yards.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const app = makeApp(quests, "sailing");
    const first = render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
    const cards = [...first.container.querySelectorAll(".dest-card")];
    expect(cards.length).toBeGreaterThan(2);
    expect(cards[0]!.classList.contains("quest-match")).toBe(true);
    expect(cards[0]!.textContent).toContain("[QUEST]");
    expect(cards[0]!.textContent).toContain("Stickney Yards");
    const ceresCard = cards.find((c) => c.textContent?.includes("Ceres Freeport"));
    expect(ceresCard?.textContent).toContain("[HERE]");
    first.unmount();

    // Step 6 active surface mining -> shows ground expedition banner with Ground Chart & Freeport Commons shortcuts
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "Run +tv/1 scan go.", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "Run +tv/1 mine go.", checked: false, live_ready: false },
          ],
        },
      ],
    });
    const step6App = makeApp(quests, "sailing");
    step6App.tacsim.selectedDestination = "stickney";
    const onCmd = vi.fn();
    render(TacsimPortModals, { props: { app: step6App, onCmd } });
    const banner = screen.getByRole("status", { name: "active quest surface expedition" });
    expect(banner.textContent).toMatch(/carbon ore/i);
    const step6Cards = [...document.querySelectorAll(".dest-card")];
    expect(step6Cards[0]!.textContent).toContain("[QUEST]");
    expect(step6Cards[0]!.textContent).toContain("Freeport Commons");
    await fireEvent.click(screen.getByRole("button", { name: /Select Freeport Commons/i }));
    expect(step6App.tacsim.selectedDestination).toBe("commons");
    await fireEvent.click(screen.getByRole("button", { name: /Ground Chart \(\+chart\/ground\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+chart/ground");
  });

  it("shows Step 6/7 badge, live carbon ore hold progress, and post-mine Return button in Rig Bay modal", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
    });

    const app = makeApp(quests, "rig");
    app.tacsim.trade.stowage = {
      ...app.tacsim.trade.stowage,
      cargoKg: 2000,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 2, unit: "t", massKg: 2000 }],
    };
    const onCmd = vi.fn();
    render(TacsimPortModals, { props: { app, onCmd } });

    const banner = screen.getByRole("status", { name: "active quest rig bay guidance" });
    expect(banner.textContent).toContain("Step 6/7");
    expect(banner.textContent).toContain("Hold: 2t carbon ore");
    const retBtn = screen.getByRole("button", { name: /Return → Ceres Freeport \(\+ship\/plan ceres\)/i });
    await fireEvent.click(retBtn);
    expect(onCmd).toHaveBeenCalledWith("+ship/plan ceres");
  });

  it("displays Step n/7 guided badges across Port Exchange, Sailing Plan, Co-op Desk, and NPC Conversation modals", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#40",
          turn_in_name: "Jonas Achterberg-Nkemelu",
          checkpoints: [
            {
              id: "buy_metals",
              title: "Buy 5t metals at Ceres Exchange",
              instructions: "Buy 5t metals and file +ship/plan stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const tradeApp = makeApp(quests, "trade");
    const rTrade = render(TacsimPortModals, { props: { app: tradeApp, onCmd: vi.fn() } });
    expect(screen.getByRole("status", { name: "active quest trade guidance" }).textContent).toContain("Step 3/7");
    rTrade.unmount();

    const sailApp = makeApp(quests, "sailing");
    const rSail = render(TacsimPortModals, { props: { app: sailApp, onCmd: vi.fn() } });
    expect(screen.getByRole("status", { name: "active quest destination" }).textContent).toContain("Step 3/7");
    rSail.unmount();

    // Step 1 Co-op Desk + NPC Conversation modal
    quests.applyFrame({
      schema: 1,
      room_markers: [
        {
          npc_id: "#11",
          npc_name: "Maren Halvorsen",
          marker: "available",
          symbol: "!",
          quest_key: GUIDED_TOUR_KEYS[0],
          quest_title: "First Papers at the Registry",
        },
      ],
      active: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          checkpoints: [
            {
              id: "enroll",
              title: "Enroll in Co-op",
              instructions: "Run +coop/enroll <ship name> at Registry.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          giver_id: "#11",
          giver_name: "Maren Halvorsen",
          accept_cmd: "+quest/accept #11=tok1",
          checkpoints: [],
        },
      ],
    });

    const coopApp = makeApp(quests, "coop");
    const rCoop = render(TacsimPortModals, { props: { app: coopApp, onCmd: vi.fn() } });
    expect(screen.getByRole("status", { name: "active quest coop guidance" }).textContent).toContain("Step 1/7");
    rCoop.unmount();

    const npcApp = makeApp(quests, "coop");
    npcApp.tacsim.activeModal = "npc";
    npcApp.tacsim.focusedNpc = {
      id: "#11",
      name: "Maren Halvorsen",
      bio: "Port Watch clerk",
      isNpc: true,
    };
    render(TacsimPortModals, { props: { app: npcApp, onCmd: vi.fn() } });
    expect(screen.getByRole("button", { name: /Open Quest Dialog.*Step 1\/7/i })).toBeTruthy();
  });

  it("shows cross-port Haul guard, missing stores reminder, and 1-click Sail handoff at origin port on Step 7", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell at least 1 tonne of carbon ore at Stickney Yards",
              instructions: "Fly to Stickney Yards (+ship/plan stickney) and +market/sell carbon_ore.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    // At Ceres with 2t carbon_ore stowed and 0d provisions -> shows Haul guard + Top up Stores + Sail button
    const ceresApp = makeApp(quests, "trade", {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 2000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 2, unit: "t", massKg: 2000 }],
    });
    const rCeres = render(TacsimPortModals, { props: { app: ceresApp, onCmd: vi.fn() } });
    const banner = screen.getByRole("status", { name: "active quest trade guidance" });
    expect(banner.textContent).toContain("Haul → Stickney Yards (do not sell here)");
    expect(banner.textContent).toContain("Top up Stores before undocking");

    const sailBtn = screen.getByRole("button", { name: /Sail → Stickney Yards/i });
    await fireEvent.click(sailBtn);
    expect(ceresApp.tacsim.selectedDestination).toBe("stickney");
    expect(ceresApp.tacsim.activeModal).toBe("sailing");
    rCeres.unmount();

    // Once docked at Stickney Yards -> haul guard disappears so player can sell cleanly
    const stickneyApp = makeApp(quests, "trade", {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 2000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 15,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 2, unit: "t", massKg: 2000 }],
    });
    stickneyApp.tacsim.trade.venueLabel = "Stickney Yards";
    render(TacsimPortModals, { props: { app: stickneyApp, onCmd: vi.fn() } });
    const stickneyBanner = screen.getByRole("status", { name: "active quest trade guidance" });
    expect(stickneyBanner.textContent).not.toContain("do not sell here");
    expect(screen.queryByRole("button", { name: /Sail → Stickney Yards/i })).toBeNull();
  });

  it("guides Step 5 Refit hold-clearing in Port Exchange (highlights stowed/provisions bids, flips to Co-op Desk handoff when clear)", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          next_room_entry: "room.c05_registry",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit your Dray into a Dray-P prospector",
              instructions: "Clear cargo and provisions, then run +coop/refit prospector at Registry.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    // 1. Leftover 2t metals + 8d provisions -> shows [REFIT PREP] banner & highlights matching bid rows first
    const blockedApp = makeApp(quests, "trade", {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 2000,
      cargoMaxL: 120_000,
      propellantKg: 15_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 8,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2, unit: "t", massKg: 2000 }],
    });
    blockedApp.tacsim.trade.bids = [
      {
        listingId: 901,
        side: "bid",
        goodId: "tacsim:silicates",
        itemName: "Silicates",
        vendorName: "Ceres Works",
        venue: "Ceres Freeport",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 1200,
        unitPriceText: "12 cr",
        funded: true,
      },
      {
        listingId: 902,
        side: "bid",
        goodId: "tacsim:provisions",
        itemName: "Provisions",
        vendorName: "Co-op Chandlery",
        venue: "Ceres Freeport",
        quantity: 30,
        unit: "d",
        unitPriceMinor: 400,
        unitPriceText: "4 cr",
        funded: true,
      },
      {
        listingId: 903,
        side: "bid",
        goodId: "tacsim:metals",
        itemName: "Metals",
        vendorName: "Ceres Exchange",
        venue: "Ceres Freeport",
        quantity: 25,
        unit: "t",
        unitPriceMinor: 900,
        unitPriceText: "9 cr",
        funded: true,
      },
    ];

    const rBlocked = render(TacsimPortModals, { props: { app: blockedApp, onCmd: vi.fn() } });
    const refitBanner = screen.getByRole("status", { name: "active quest refit hold clearing" });
    expect(refitBanner.textContent).toContain("Step 5/7");
    expect(refitBanner.textContent).toContain("[REFIT PREP] EMPTY HOLD BEFORE REFIT");
    expect(refitBanner.textContent).toContain("Cargo 2.0t");
    expect(screen.getAllByText("[REFIT CLEAR]").length).toBe(1);
    expect(screen.queryByRole("button", { name: /Co-op Desk \(\+coop\/refit\)/i })).toBeNull();
    rBlocked.unmount();

    // 2. Cargo cleared (provisions & propellant stay aboard) -> [REFIT HOLD CLEAR] + 1-click Co-op Desk handoff
    const clearApp = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 15_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 8,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    render(TacsimPortModals, { props: { app: clearApp, onCmd: vi.fn() } });
    const clearBanner = screen.getByRole("status", { name: "active quest refit hold clearing" });
    expect(clearBanner.textContent).toContain("[REFIT HOLD CLEAR]");
    const coopBtn = screen.getByRole("button", { name: /Co-op Desk \(\+coop\/refit\)/i });
    await fireEvent.click(coopBtn);
    expect(clearApp.tacsim.activeModal).toBe("coop");
  });

  it("shows [QUEST READY] turn-in handoff inside Port Exchange when trade checkpoints finish (Steps 2, 3, 4, 7)", async () => {
    // 1. Same-room turn-in (e.g., Step 3 sold metals at Stickney Receiving -> Jonas right here)
    const questsHere = new QuestsStore();
    questsHere.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "First Corridor Run: Metals to Stickney",
          turn_in_name: "Jonas Achterberg-Nkemelu",
          next_room_entry: "room.p07_receiving",
          next_room_name: "Receiving Counter",
          ready_to_finish: true,
          can_finish_now: true,
          finish_cmd: "+quest/finish #77=tok-step3",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney",
              instructions: "Sell 5t metals at Stickney Receiving.",
              checked: true,
              live_ready: true,
            },
          ],
        },
      ],
    });
    const onCmd = vi.fn();
    const hereApp = makeApp(questsHere, "trade");
    const rHere = render(TacsimPortModals, { props: { app: hereApp, onCmd } });
    const readyBanner = screen.getByRole("status", { name: "active quest ready to turn in" });
    expect(readyBanner.textContent).toContain("[QUEST READY] Step 3/7");
    expect(readyBanner.textContent).toContain("Ready to turn in to Jonas Achterberg-Nkemelu here");
    await fireEvent.click(screen.getByRole("button", { name: /Turn In Now \(\?\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+quest/finish #77=tok-step3");
    expect(hereApp.tacsim.closeModal).toHaveBeenCalled();
    rHere.unmount();

    // 2. Different-room turn-in (e.g., Step 2 bought provisions & fuel -> return to Ilse at Co-op Registry)
    const questsRemote = new QuestsStore();
    questsRemote.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Dray: Provisions and Fuel",
          turn_in_name: "Ilse Oduya-Brandt",
          next_room_entry: "room.c05_registry",
          next_room_name: "Co-op Registry",
          ready_to_finish: true,
          can_finish_now: false,
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy 10 crew-days of provisions",
              instructions: "Buy provisions at Co-op Chandlery.",
              checked: true,
              live_ready: true,
            },
            {
              id: "buy_propellant",
              title: "Buy 5t propellant",
              instructions: "Buy propellant at Exchange Hall.",
              checked: true,
              live_ready: true,
            },
          ],
        },
      ],
    });
    const remoteApp = makeApp(questsRemote, "trade");
    render(TacsimPortModals, { props: { app: remoteApp, onCmd: vi.fn() } });
    const remoteBanner = screen.getByRole("status", { name: "active quest ready to turn in" });
    expect(remoteBanner.textContent).toContain("[QUEST READY] Step 2/7");
    expect(remoteBanner.textContent).toContain("Return to Ilse Oduya-Brandt (Co-op Registry)");
    expect(screen.queryByRole("button", { name: /Turn In Now \(\?\)/i })).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: /Open Quest Dialog/i }));
    expect(remoteApp.tacsim.closeModal).toHaveBeenCalled();
    expect(questsRemote.dialogQuestKey).toBe(GUIDED_TOUR_KEYS[1]);
  });

  it("shows [QUEST READY] turn-in handoff in Co-op Desk (Step 1) and Works & Yard (Step 5) once action completes", async () => {
    // 1. Step 1 enrolled at Registry -> Ilse is right here -> Turn In Now (?) inside Co-op Desk
    const qStep1 = new QuestsStore();
    qStep1.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          turn_in_name: "Ilse Oduya-Brandt",
          next_room_entry: "room.c05_registry",
          next_room_name: "Registry & Co-op Desk",
          ready_to_finish: true,
          can_finish_now: true,
          finish_cmd: "+quest/finish #55=tok-step1",
          checkpoints: [
            {
              id: "enroll_coop",
              title: "Enroll in Belt Co-op",
              instructions: "Run +coop/enroll.",
              checked: true,
              live_ready: true,
            },
          ],
        },
      ],
    });
    const onCmd = vi.fn();
    const coopApp = makeApp(qStep1, "coop");
    const rCoop = render(TacsimPortModals, { props: { app: coopApp, onCmd } });
    const coopBanner = screen.getByRole("status", { name: "active quest coop ready to turn in" });
    expect(coopBanner.textContent).toContain("[QUEST READY] Step 1/7");
    expect(coopBanner.textContent).toContain("Ready to turn in to Ilse Oduya-Brandt here");
    await fireEvent.click(screen.getByRole("button", { name: /Turn In Now \(\?\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+quest/finish #55=tok-step1");
    expect(coopApp.tacsim.closeModal).toHaveBeenCalled();
    rCoop.unmount();

    // 2. Step 5 refitted at Works & Yard -> Return to Rosalind in Exchange Hall
    const qStep5 = new QuestsStore();
    qStep5.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          next_room_name: "Exchange Hall",
          ready_to_finish: true,
          can_finish_now: false,
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit your Dray into a Dray-P prospector",
              instructions: "Run +coop/refit prospector.",
              checked: true,
              live_ready: true,
            },
          ],
        },
      ],
    });
    const indApp = makeApp(qStep5, "trade");
    render(TacsimPortModals, { props: { app: indApp, onCmd: vi.fn() } });
    await fireEvent.click(screen.getByRole("button", { name: /Works & Yard/i }));
    const indBanner = screen.getByRole("status", { name: "active quest industry ready to turn in" });
    expect(indBanner.textContent).toContain("[QUEST READY] Step 5/7");
    expect(indBanner.textContent).toContain("Return to Rosalind Qureshi-Mbeki (Exchange Hall)");
    await fireEvent.click(screen.getByRole("button", { name: /Open Quest Dialog/i }));
    expect(indApp.tacsim.closeModal).toHaveBeenCalled();
    expect(qStep5.dialogQuestKey).toBe(GUIDED_TOUR_KEYS[4]);
  });

  it("shows missing-listing desk hint & Walk button when Step 2 remaining commodity is sold at another desk", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy at least 10 provisions at Ceres Co-op Chandlery",
              instructions: "Buy 10 provisions at Co-op Chandlery.",
              room_entry: "room.c08_chandlery",
              room_name: "Co-op Chandlery",
              checked: false,
              live_ready: false,
            },
            {
              id: "buy_propellant",
              title: "Buy at least 5 tonnes of propellant at Ceres Exchange Hall",
              instructions: "Buy 5 tonnes of propellant at Exchange Hall.",
              room_entry: "room.c07_exchange",
              room_name: "Exchange Hall",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    // Standing at Co-op Chandlery with 10d provisions already stocked, board only lists Provisions (no Propellant)
    const chandleryApp = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 0,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    chandleryApp.tacsim.trade.asks = [
      {
        listingId: 301,
        side: "ask",
        goodId: "tacsim:provisions",
        itemName: "Provisions",
        vendorName: "Co-op Chandlery",
        venue: "Ceres Freeport",
        quantity: 40,
        unit: "d",
        unitPriceMinor: 500,
        unitPriceText: "5 cr",
        funded: true,
      },
    ];

    const r1 = render(TacsimPortModals, { props: { app: chandleryApp, onCmd: vi.fn() } });
    const banner = screen.getByRole("status", { name: "active quest trade guidance" });
    expect(banner.textContent).toContain("BUY");
    expect(banner.textContent).toContain("PROPELLANT");
    expect(banner.textContent).toContain("Not listed at this desk — try Exchange Hall");
    await fireEvent.click(screen.getByRole("button", { name: /Walk → Exchange Hall/i }));
    expect(chandleryApp.tacsim.closeModal).toHaveBeenCalled();
    r1.unmount();

    // Once at Exchange Hall with Propellant listed -> hint disappears cleanly
    chandleryApp.tacsim.trade.asks = [
      {
        listingId: 302,
        side: "ask",
        goodId: "tacsim:propellant",
        itemName: "Propellant",
        vendorName: "Exchange Hall",
        venue: "Ceres Freeport",
        quantity: 50,
        unit: "t",
        unitPriceMinor: 800,
        unitPriceText: "8 cr",
        funded: true,
      },
    ];
    render(TacsimPortModals, { props: { app: chandleryApp, onCmd: vi.fn() } });
    const banner2 = screen.getByRole("status", { name: "active quest trade guidance" });
    expect(banner2.textContent).not.toContain("Not listed at this desk");
    expect(screen.queryByRole("button", { name: /Walk → Exchange Hall/i })).toBeNull();
  });

  it("shows [QUEST ARRIVED] Step Ashore & Open Exchange handoff in Sailing modal once docked at destination port", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          next_room_name: "Receiving Counter",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Sell 5t metals at Stickney Yards.",
              room_entry: "room.p07_receiving",
              room_name: "Receiving Counter",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const onCmd = vi.fn();
    const aboardApp = makeApp(quests, "sailing", {
      cargoKg: 5000,
      cargoMaxKg: 100_000,
      cargoL: 5000,
      cargoMaxL: 120_000,
      propellantKg: 8000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 6,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5, unit: "t", massKg: 5000 }],
    });
    aboardApp.tacsim.isAboardShip = true;
    aboardApp.tacsim.trade.venueLabel = "Stickney Yards";

    const r1 = render(TacsimPortModals, { props: { app: aboardApp, onCmd } });
    const arrivedBanner = screen.getByRole("status", { name: "active quest destination" });
    expect(arrivedBanner.textContent).toContain("[QUEST ARRIVED] Step 3/7");
    expect(arrivedBanner.textContent).toContain("DOCKED AT STICKNEY YARDS");
    expect(screen.queryByLabelText("sailing pre-flight readiness")).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: /Step Ashore \(\+ship\/leave\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+ship/leave");
    expect(aboardApp.tacsim.closeModal).toHaveBeenCalled();
    r1.unmount();

    // Once ashore at Stickney Yards -> prompts Open Exchange to sell metals
    aboardApp.tacsim.isAboardShip = false;
    render(TacsimPortModals, { props: { app: aboardApp, onCmd: vi.fn() } });
    const ashoreBanner = screen.getByRole("status", { name: "active quest destination" });
    expect(ashoreBanner.textContent).toContain("AT STICKNEY YARDS");
    expect(ashoreBanner.textContent).toContain("Sell 5 × METALS at Exchange");
    await fireEvent.click(screen.getByRole("button", { name: /Open Exchange/i }));
    expect(aboardApp.tacsim.activeModal).toBe("trade");
  });

  it("distinguishes [RECOVER RIG FIRST] vs [ORE HOLD READY] and ready turn-in inside Step 6 Rig Bay", async () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          next_room_name: "Exchange Hall",
          ready_to_finish: false,
          can_finish_now: false,
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
    });

    // 1. Mined ore still in rig hopper (hold 0t) -> prompts [RECOVER RIG FIRST], suppresses premature Return and duplicate prep bar
    const onCmd1 = vi.fn();
    const hopperApp = makeApp(quests, "rig");
    const r1 = render(TacsimPortModals, { props: { app: hopperApp, onCmd: onCmd1 } });
    const b1 = screen.getByRole("status", { name: "active quest rig bay guidance" });
    expect(b1.textContent).toContain("[RECOVER RIG FIRST] Step 6/7");
    expect(b1.classList.contains("recover")).toBe(true);
    expect(b1.classList.contains("ready")).toBe(false);
    expect(screen.queryByRole("button", { name: /Return → Ceres Freeport/i })).toBeNull();
    expect(screen.queryByLabelText("rig bay prospecting prep actions")).toBeNull();
    const rigRecBtn = screen.getByRole("button", { name: /Recover Rig First \(\+tv\/1 recover go\)/i });
    expect(rigRecBtn.classList.contains("recover")).toBe(true);
    await fireEvent.click(rigRecBtn);
    expect(onCmd1).toHaveBeenCalledWith("+tv/1 recover go");
    r1.unmount();

    // 2. Ore transferred to ship hold (before ready_to_finish) -> emerald .ready [ORE HOLD READY] + Return -> Ceres Freeport, hides redundant Recover Rig buttons & prep bar
    const onCmdMid = vi.fn();
    const stowedPreFinishApp = makeApp(quests, "rig", {
      cargoKg: 1000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 8000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    });
    const rMid = render(TacsimPortModals, { props: { app: stowedPreFinishApp, onCmd: onCmdMid } });
    const bMid = screen.getByRole("status", { name: "active quest rig bay guidance" });
    expect(bMid.textContent).toContain("[ORE HOLD READY] Step 6/7");
    expect(bMid.classList.contains("ready")).toBe(true);
    expect(bMid.classList.contains("recover")).toBe(false);
    expect(screen.queryByRole("button", { name: /Recover Rig/i })).toBeNull();
    expect(screen.queryByLabelText("rig bay prospecting prep actions")).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: /Return → Ceres Freeport \(\+ship\/plan ceres\)/i }));
    expect(onCmdMid).toHaveBeenCalledWith("+ship/plan ceres");
    rMid.unmount();

    // 3. Ore transferred to ship hold & ready to finish aboard ship -> [ORE HOLD READY] + Step Ashore + Open Quest Dialog, no Recover Rig clutter
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          next_room_name: "Exchange Hall",
          ready_to_finish: true,
          can_finish_now: false,
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
    });
    const onCmd2 = vi.fn();
    const stowedApp = makeApp(quests, "rig", {
      cargoKg: 1000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 8000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    });
    stowedApp.tacsim.isAboardShip = true;
    render(TacsimPortModals, { props: { app: stowedApp, onCmd: onCmd2 } });
    const b2 = screen.getByRole("status", { name: "active quest rig bay guidance" });
    expect(b2.textContent).toContain("[ORE HOLD READY] Step 6/7");
    expect(screen.queryByRole("button", { name: /Recover Rig/i })).toBeNull();
    expect(screen.queryByLabelText("rig bay prospecting prep actions")).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: /Step Ashore \(\+ship\/leave\)/i }));
    expect(onCmd2).toHaveBeenCalledWith("+ship/leave");
    expect(stowedApp.tacsim.closeModal).toHaveBeenCalled();
  });

  it("renders [QUEST READY] turn-in and post-graduation Corridor Captain (7/7) welcome banners on Jobs Board", async () => {
    // 1. Active quest ready to turn in here -> [QUEST READY] + 1-click Turn In Now (?)
    const readyQuests = new QuestsStore();
    readyQuests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          turn_in_name: "Ilse Oduya-Brandt",
          next_room_name: "Registry & Co-op Desk",
          ready_to_finish: true,
          can_finish_now: true,
          finish_cmd: "+quest/finish #18=tok-step2",
          checkpoints: [],
        },
      ],
    });
    const onCmd1 = vi.fn();
    const readyApp = makeApp(readyQuests, "trade");
    const r1 = render(TacsimPortModals, { props: { app: readyApp, onCmd: onCmd1 } });
    await fireEvent.click(screen.getByRole("button", { name: /^Jobs & Crew$/i }));
    const readyBanner = screen.getByRole("status", { name: "active quest ready to turn in" });
    expect(readyBanner.textContent).toContain("[QUEST READY] Step 2/7");
    expect(readyBanner.textContent).toContain("Ilse Oduya-Brandt");
    await fireEvent.click(screen.getByRole("button", { name: /Turn In Now \(\?\)/i }));
    expect(onCmd1).toHaveBeenCalledWith("+quest/finish #18=tok-step2");
    r1.unmount();

    // 2. All 7 guided quests completed -> Corridor Captain (7/7) open contracts banner with Haulage & Surveys buttons
    const masteredQuests = new QuestsStore();
    masteredQuests.applyFrame({
      schema: 1,
      active: [],
      available: [],
      completed: GUIDED_TOUR_KEYS.map((k, i) => ({ key: k, title: `Step ${i + 1}` })),
    });
    const onCmd2 = vi.fn();
    const masteredApp = makeApp(masteredQuests, "trade");
    render(TacsimPortModals, { props: { app: masteredApp, onCmd: onCmd2 } });
    await fireEvent.click(screen.getByRole("button", { name: /^Jobs & Crew$/i }));
    const capBanner = screen.getByRole("status", { name: "corridor captain jobs board" });
    expect(capBanner.textContent).toContain("[★ CORRIDOR CAPTAIN 7/7]");
    expect(capBanner.textContent).toContain("GUIDED TOUR COMPLETE");
    await fireEvent.click(screen.getByRole("button", { name: /Haulage Contracts/i }));
    expect(onCmd2).toHaveBeenCalledWith("+market/jobs haul");
    await fireEvent.click(screen.getByRole("button", { name: /Survey Commissions/i }));
    expect(onCmd2).toHaveBeenCalledWith("+market/jobs survey");
  });

  it("guards Step 6 post-mine Sailing Plan with [RECOVER RIG FIRST] until ore is stowed, then shows [ORE HOLD READY]", async () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          next_room_name: "Exchange Hall",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true },
            {
              id: "return_exchange",
              title: "Return to Ceres Freeport",
              instructions: "Fly back to Ceres Freeport (+ship/plan ceres) and report to Rosalind.",
              room_entry: "room.c07_exchange",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    // 1. Landed at Freeport Commons with 0t carbon_ore in ship hold -> [RECOVER RIG FIRST] + 1-click Recover Rig
    const onCmd1 = vi.fn();
    const recApp = makeApp(quests, "sailing", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    recApp.tacsim.trade.venueId = "commons";
    recApp.tacsim.trade.venueLabel = "Freeport Commons";
    recApp.tacsim.trade.portName = "Freeport Commons";
    recApp.tacsim.trade.hullPort = "commons";
    const r1 = render(TacsimPortModals, { props: { app: recApp, onCmd: onCmd1 } });
    const guardBanner = screen.getByRole("status", { name: "active quest rig recovery guard" });
    expect(guardBanner.textContent).toContain("[RECOVER RIG FIRST] Step 6/7");
    expect(guardBanner.textContent).toContain("STOW CARBON ORE BEFORE DEPARTURE");
    expect(guardBanner.classList.contains("recover")).toBe(true);
    const sailRecBtn = screen.getByRole("button", { name: /Recover Rig \(\+tv\/1 recover go\)/i });
    expect(sailRecBtn.classList.contains("recover")).toBe(true);
    await fireEvent.click(sailRecBtn);
    expect(onCmd1).toHaveBeenCalledWith("+tv/1 recover go");
    await fireEvent.click(screen.getByRole("button", { name: /Open Vehicle Bay/i }));
    expect(recApp.tacsim.activeModal).toBe("rig");
    r1.unmount();

    // 2. Rig recovered (1t carbon_ore in ship hold) -> emerald .ready [ORE HOLD READY] RETURN TO: CERES FREEPORT + Select Quest Port
    const stowedApp = makeApp(quests, "sailing", {
      cargoKg: 1000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    });
    stowedApp.tacsim.trade.venueId = "commons";
    stowedApp.tacsim.trade.venueLabel = "Freeport Commons";
    stowedApp.tacsim.trade.portName = "Freeport Commons";
    stowedApp.tacsim.trade.hullPort = "commons";
    render(TacsimPortModals, { props: { app: stowedApp, onCmd: vi.fn() } });
    const destBanner = screen.getByRole("status", { name: "active quest destination" });
    expect(destBanner.textContent).toContain("[ORE HOLD READY] Step 6/7");
    expect(destBanner.classList.contains("ready")).toBe(true);
    expect(destBanner.classList.contains("recover")).toBe(false);
    expect(destBanner.textContent).toContain("RETURN TO: CERES FREEPORT");
    await fireEvent.click(screen.getByRole("button", { name: /Select Quest Port \(ceres\)/i }));
    expect(stowedApp.tacsim.selectedDestination).toBe("ceres");
  });

  it("guards Step 5 Co-op Desk & Industry Refit CTAs with 1-click Exchange hold-clear handoff until cargo & stores are empty", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit Dray-P",
              instructions: "Empty hold and run +coop/refit prospector.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const loadedStowage = {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 4,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2, unit: "u", massKg: 2000 }],
    };

    // 1. Co-op Desk with cargo & stores aboard -> [CLEAR HOLD FIRST] Step 5/7 + Open Exchange to Clear Hold
    const onCmdCoopBlocked = vi.fn();
    const coopBlockedApp = makeApp(quests, "coop", loadedStowage);
    const r1 = render(TacsimPortModals, { props: { app: coopBlockedApp, onCmd: onCmdCoopBlocked } });
    const coopBannerBlocked = screen.getByRole("status", { name: "active quest coop guidance" });
    expect(coopBannerBlocked.textContent).toContain("[CLEAR HOLD FIRST] Step 5/7");
    expect(screen.queryByRole("button", { name: "Refit Dray-P Now" })).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: "Open Exchange to Clear Hold" }));
    expect(coopBlockedApp.tacsim.activeModal).toBe("trade");
    expect(onCmdCoopBlocked).toHaveBeenCalledWith("+market/list");
    r1.unmount();

    // 2. Co-op Desk with empty hold & stores (propellant OK) -> [READY TO REFIT] Step 5/7 + Refit Dray-P Now
    const onCmdCoopReady = vi.fn();
    const coopReadyApp = makeApp(quests, "coop");
    const r2 = render(TacsimPortModals, { props: { app: coopReadyApp, onCmd: onCmdCoopReady } });
    const coopBannerReady = screen.getByRole("status", { name: "active quest coop guidance" });
    expect(coopBannerReady.textContent).toContain("[READY TO REFIT] Step 5/7");
    await fireEvent.click(screen.getByRole("button", { name: "Refit Dray-P Now" }));
    expect(onCmdCoopReady).toHaveBeenCalledWith("+coop/refit prospector");
    r2.unmount();

    // 3. Industry tab with cargo & stores aboard -> [CLEAR HOLD FIRST] Step 5/7 + Clear Hold at Exchange switches to Book & emits +market/list
    const onCmdIndBlocked = vi.fn();
    const indBlockedApp = makeApp(quests, "trade", loadedStowage);
    const r3 = render(TacsimPortModals, { props: { app: indBlockedApp, onCmd: onCmdIndBlocked } });
    await fireEvent.click(screen.getByRole("button", { name: /^Works & Yard$/i }));
    const indBannerBlocked = screen.getByRole("status", { name: "active quest refit guidance" });
    expect(indBannerBlocked.textContent).toContain("[CLEAR HOLD FIRST] Step 5/7");
    expect(screen.queryByRole("button", { name: /Run \+coop\/refit prospector/i })).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: "Clear Hold at Exchange" }));
    expect(onCmdIndBlocked).toHaveBeenCalledWith("+market/list");
    r3.unmount();

    // 4. Industry tab with empty hold & stores -> emerald [READY TO REFIT] Step 5/7 + Run +coop/refit prospector
    const onCmdIndReady = vi.fn();
    const indReadyApp = makeApp(quests, "trade");
    render(TacsimPortModals, { props: { app: indReadyApp, onCmd: onCmdIndReady } });
    await fireEvent.click(screen.getByRole("button", { name: /^Works & Yard$/i }));
    const indBannerReady = screen.getByRole("status", { name: "active quest refit guidance" });
    expect(indBannerReady.textContent).toContain("[READY TO REFIT] Step 5/7");
    expect(indBannerReady.classList.contains("ready")).toBe(true);
    await fireEvent.click(screen.getByRole("button", { name: "Run +coop/refit prospector" }));
    expect(onCmdIndReady).toHaveBeenCalledWith("+coop/refit prospector");
  });

  it("suppresses premature [QUEST READY] and shows crimson [RECOVER RIG FIRST] across Exchange, Jobs, Works, and Co-op modals until mined ore is stowed", async () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          next_room_name: "Ceres Exchange",
          ready_to_finish: true,
          can_finish_now: false,
          finish_cmd: "+quest/finish #31=tok6",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const emptyOreStowage = {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };
    const stowedOreStowage = {
      ...emptyOreStowage,
      cargoKg: 1000,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    };

    // 1. Exchange Book, Jobs & Crew, and Works & Yard with 0t ore -> crimson [RECOVER RIG FIRST], no premature [QUEST READY]
    const onCmd = vi.fn();
    const tradeApp = makeApp(quests, "trade", emptyOreStowage);
    const rTrade = render(TacsimPortModals, { props: { app: tradeApp, onCmd } });
    const bookRec = screen.getByRole("status", { name: "active quest rig recovery required" });
    expect(bookRec.classList.contains("recover")).toBe(true);
    expect(bookRec.textContent).toContain("[RECOVER RIG FIRST] Step 6/7");
    expect(screen.queryByRole("status", { name: "active quest ready to turn in" })).toBeNull();

    await fireEvent.click(screen.getByRole("button", { name: /^Jobs & Crew$/i }));
    const jobsRec = screen.getByRole("status", { name: "active quest rig recovery required" });
    expect(jobsRec.classList.contains("recover")).toBe(true);
    expect(screen.queryByRole("status", { name: "active quest ready to turn in" })).toBeNull();

    await fireEvent.click(screen.getByRole("button", { name: /^Works & Yard$/i }));
    const indRec = screen.getByRole("status", { name: "active quest rig recovery required" });
    expect(indRec.classList.contains("recover")).toBe(true);
    expect(screen.queryByRole("status", { name: "active quest industry ready to turn in" })).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: /Recover Rig \(\+tv\/1 recover go\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+tv/1 recover go");
    rTrade.unmount();

    // 2. Co-op Desk with 0t ore -> crimson [RECOVER RIG FIRST]; once 1t carbon_ore is stowed -> emerald [QUEST READY]
    const onCmdCoop = vi.fn();
    const coopBlocked = makeApp(quests, "coop", emptyOreStowage);
    const rCoop1 = render(TacsimPortModals, { props: { app: coopBlocked, onCmd: onCmdCoop } });
    const coopRec = screen.getByRole("status", { name: "active quest rig recovery required" });
    expect(coopRec.classList.contains("recover")).toBe(true);
    expect(screen.queryByRole("status", { name: "active quest coop ready to turn in" })).toBeNull();
    rCoop1.unmount();

    quests.active[0]!.canFinishNow = true;
    const coopReady = makeApp(quests, "coop", stowedOreStowage);
    render(TacsimPortModals, { props: { app: coopReady, onCmd: onCmdCoop } });
    const coopTurnIn = screen.getByRole("status", { name: "active quest coop ready to turn in" });
    expect(coopTurnIn.classList.contains("ready")).toBe(true);
    expect(coopTurnIn.textContent).toContain("[QUEST READY] Step 6/7");
  });

  it("renders live quest offer preview and active hold/refit readiness inside NPC Talk modal", () => {
    // 1. NPC with available offer -> shows first objective + reward preview right inside Talk modal
    const offerQuests = new QuestsStore();
    offerQuests.applyFrame({
      schema: 1,
      available: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          giver_id: "#11",
          giver_name: "Maren Halvorsen",
          accept_cmd: "+quest/accept #11=tok1",
          reward_summary: "Guided Tour Step 1/7 · Co-op Charter",
          checkpoints: [
            {
              id: "enroll_coop",
              title: "Enroll your Dray hull with Ilse at the Registry",
              instructions: "Run +coop/enroll <name>.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      active: [],
      completed: [],
    });
    const offerApp = makeApp(offerQuests, "trade");
    const offerTacsim = offerApp.tacsim as unknown as {
      activeModal: string;
      focusedNpc: { id: string; name: string; bio: string };
    };
    offerTacsim.activeModal = "npc";
    offerTacsim.focusedNpc = {
      id: "#11",
      name: "Maren Halvorsen",
      bio: "Port Watch clerk",
    };
    const rOffer = render(TacsimPortModals, { props: { app: offerApp, onCmd: vi.fn() } });
    const preview = screen.getByRole("status", { name: "npc quest offer preview" });
    expect(preview.textContent).toContain("Objective: Enroll your Dray hull with Ilse at the Registry");
    expect(preview.textContent).toContain("Reward: Guided Tour Step 1/7 · Co-op Charter");
    rOffer.unmount();

    // 2. NPC with in-progress Step 5 refit & live stowage -> shows Next step + [REFIT CHECK], then [READY] once cleared
    const activeQuests = new QuestsStore();
    activeQuests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#31",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_step: "Empty hold & stores, then run +coop/refit prospector",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit Dray-P",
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
    const blockedApp = makeApp(activeQuests, "trade", {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 4,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2, unit: "u", massKg: 2000 }],
    });
    const blockedTacsim = blockedApp.tacsim as unknown as {
      activeModal: string;
      focusedNpc: { id: string; name: string; bio: string };
    };
    blockedTacsim.activeModal = "npc";
    blockedTacsim.focusedNpc = {
      id: "#18",
      name: "Ilse Oduya-Brandt",
      bio: "Co-op Registry factor",
    };
    const rBlocked = render(TacsimPortModals, { props: { app: blockedApp, onCmd: vi.fn() } });
    const statusBlocked = screen.getByRole("status", { name: "npc quest status" });
    expect(statusBlocked.textContent).toContain("Next: Empty hold & stores, then run +coop/refit prospector");
    expect(statusBlocked.textContent).toContain("[REFIT CHECK]");
    expect(statusBlocked.textContent).toContain("Cargo 2.0t");
    rBlocked.unmount();

    const clearApp = makeApp(activeQuests, "trade");
    const clearTacsim = clearApp.tacsim as unknown as {
      activeModal: string;
      focusedNpc: { id: string; name: string; bio: string };
    };
    clearTacsim.activeModal = "npc";
    clearTacsim.focusedNpc = {
      id: "#18",
      name: "Ilse Oduya-Brandt",
      bio: "Co-op Registry factor",
    };
    render(TacsimPortModals, { props: { app: clearApp, onCmd: vi.fn() } });
    const statusClear = screen.getByRole("status", { name: "npc quest status" });
    expect(statusClear.textContent).toContain("[READY]");
    expect(statusClear.textContent).toContain("Cargo empty");
    expect(statusClear.classList.contains("ready")).toBe(true);
  });

  it("guards NPC Talk modal against premature Step 6 turn-in and shows crimson Recover Rig CTA until ore is stowed", async () => {
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      room_markers: [
        {
          npc_id: "#31",
          npc_name: "Rosalind Qureshi-Mbeki",
          marker: "turn_in",
          symbol: "?",
          quest_key: GUIDED_TOUR_KEYS[5],
          quest_title: "Scan, Sound, and Mine a Landing Site",
        },
      ],
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          giver_id: "#31",
          giver_name: "Rosalind Qureshi-Mbeki",
          turn_in_id: "#31",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_step: "Recover rig and return to Ceres Exchange",
          ready_to_finish: true,
          can_finish_now: false,
          finish_cmd: "+quest/finish #31=tok6",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const emptyOreStowage = {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };
    const stowedOreStowage = {
      ...emptyOreStowage,
      cargoKg: 1000,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    };

    // 1. 0t ore stowed -> suppresses [?] Complete Now & [?] Turn In Quest; shows crimson Recover Rig CTA & .recover strip
    const onCmd = vi.fn();
    const blockedApp = makeApp(quests, "trade", emptyOreStowage);
    const bt = blockedApp.tacsim as unknown as {
      activeModal: string;
      focusedNpc: { id: string; name: string; bio: string };
    };
    bt.activeModal = "npc";
    bt.focusedNpc = { id: "#31", name: "Rosalind Qureshi-Mbeki", bio: "Prospecting factor" };
    const rBlocked = render(TacsimPortModals, { props: { app: blockedApp, onCmd } });
    expect(screen.queryByRole("button", { name: /Complete Now/i })).toBeNull();
    expect(screen.queryByRole("button", { name: /Turn In Quest/i })).toBeNull();
    const statusRec = screen.getByRole("status", { name: "npc quest status" });
    expect(statusRec.classList.contains("recover")).toBe(true);
    expect(statusRec.classList.contains("ready")).toBe(false);
    expect(statusRec.textContent).toContain("[RECOVER RIG FIRST]");
    const recBtn = screen.getByRole("button", { name: /Recover Rig \(\+tv\/1 recover go\)/i });
    expect(recBtn.classList.contains("recover")).toBe(true);
    await fireEvent.click(recBtn);
    expect(onCmd).toHaveBeenCalledWith("+tv/1 recover go");
    rBlocked.unmount();

    // 2. 1t carbon_ore stowed -> emerald .ready strip + [?] Complete Now (+quest/finish)
    quests.active[0]!.canFinishNow = true;
    const onCmdReady = vi.fn();
    const readyApp = makeApp(quests, "trade", stowedOreStowage);
    const rt = readyApp.tacsim as unknown as {
      activeModal: string;
      focusedNpc: { id: string; name: string; bio: string };
    };
    rt.activeModal = "npc";
    rt.focusedNpc = { id: "#31", name: "Rosalind Qureshi-Mbeki", bio: "Prospecting factor" };
    render(TacsimPortModals, { props: { app: readyApp, onCmd: onCmdReady } });
    const statusReady = screen.getByRole("status", { name: "npc quest status" });
    expect(statusReady.classList.contains("ready")).toBe(true);
    expect(statusReady.classList.contains("recover")).toBe(false);
    const completeBtn = screen.getByRole("button", { name: /Complete Now/i });
    await fireEvent.click(completeBtn);
    expect(onCmdReady).toHaveBeenCalledWith("+quest/finish #31=tok6");
  });

  it("highlights Provisions/Propellant asks with [RESTOCK] and names the local restock desk on Step 7 at Ceres", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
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

    const ceresZeroStores = {
      cargoKg: 1000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    };

    // 1. At Exchange Hall (only metals ask, no provisions ask) -> names Co-op Chandlery & flags Crew Stores gauge [RESTOCK]
    const exchApp = makeApp(quests, "trade", ceresZeroStores);
    const rExch = render(TacsimPortModals, { props: { app: exchApp, onCmd: vi.fn() } });
    const banner = screen.getByRole("status", { name: "active quest trade guidance" });
    expect(banner.textContent).toContain("Top up Stores before undocking at Co-op Chandlery");
    expect(document.body.textContent).toContain("[RESTOCK] Crew Stores");
    rExch.unmount();

    // 2. At Co-op Chandlery (provisions ask present) -> sorts Provisions to top with [RESTOCK] highlight
    const chandApp = makeApp(quests, "trade", ceresZeroStores);
    chandApp.tacsim.trade.asks = [
      {
        listingId: 101,
        side: "ask",
        goodId: "tacsim:metals",
        itemName: "Metals",
        vendorName: "Freeport",
        venue: "ceres",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 2000,
        unitPriceText: "20 cr",
        funded: true,
      },
      {
        listingId: 102,
        side: "ask",
        goodId: "tacsim:provisions",
        itemName: "Voyage Provisions",
        vendorName: "Ceres Co-op",
        venue: "ceres",
        quantity: 50,
        unit: "d",
        unitPriceMinor: 1000,
        unitPriceText: "10 cr",
        funded: true,
      },
    ];
    const { container } = render(TacsimPortModals, { props: { app: chandApp, onCmd: vi.fn() } });
    const firstAskRow = container.querySelector(".tcol .rows .lrow");
    expect(firstAskRow?.classList.contains("quest-match")).toBe(true);
    expect(firstAskRow?.textContent).toContain("[RESTOCK]");
    expect(firstAskRow?.textContent).toContain("Voyage Provisions");
  });

  it("shows Sailing Plan restock desk cue and Step Ashore (+ship/leave) handoff when aboard ship with empty stores", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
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
    const onCmd = vi.fn();
    const app = makeApp(quests, "sailing", {
      cargoKg: 1000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    });
    (app.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = true;

    render(TacsimPortModals, { props: { app, onCmd } });
    const strip = screen.getByLabelText("sailing pre-flight readiness");
    expect(strip.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(strip.textContent).toContain("Restock provisions at Co-op Chandlery");

    const leaveBtn = screen.getByRole("button", { name: "Step Ashore (+ship/leave)" });
    await fireEvent.click(leaveBtn);
    expect(onCmd).toHaveBeenCalledWith("+ship/leave");
  });

  it("highlights Step 6 pre-expedition [RESTOCK] banner, gauges, and asks when stores are empty at Ceres", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Complete a surface scan at a Ceres landing site",
              instructions: "Run +tv/1 scan go.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const app = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.trade.asks = [
      {
        listingId: 201,
        side: "ask",
        goodId: "tacsim:metals",
        itemName: "Metals",
        vendorName: "Freeport",
        venue: "ceres",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 2000,
        unitPriceText: "20 cr",
        funded: true,
      },
      {
        listingId: 202,
        side: "ask",
        goodId: "tacsim:provisions",
        itemName: "Voyage Provisions",
        vendorName: "Co-op Chandlery",
        venue: "ceres",
        quantity: 40,
        unit: "d",
        unitPriceMinor: 1000,
        unitPriceText: "10 cr",
        funded: true,
      },
    ];
    const { container } = render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
    const banner = screen.getByRole("status", { name: "active quest expedition restock" });
    expect(banner.textContent).toContain("[RESTOCK] Step 6/7");
    expect(banner.textContent).toContain("BUY PROVISIONS");
    expect(document.body.textContent).toContain("[RESTOCK] Crew Stores");
    const firstAskRow = container.querySelector(".tcol .rows .lrow");
    expect(firstAskRow?.classList.contains("quest-match")).toBe(true);
    expect(firstAskRow?.textContent).toContain("[RESTOCK]");
    expect(firstAskRow?.textContent).toContain("Voyage Provisions");
  });

  it("shows Step 6 pre-expedition Sailing Plan readiness strip with restock desk & Step Ashore handoff", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Complete a surface scan at a Ceres landing site",
              instructions: "Run +tv/1 scan go.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const onCmd = vi.fn();
    const app = makeApp(quests, "sailing", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (app.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = true;

    render(TacsimPortModals, { props: { app, onCmd } });
    const strip = screen.getByLabelText("sailing pre-flight readiness");
    expect(strip.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(strip.textContent).toContain("Restock provisions at Co-op Chandlery");

    await fireEvent.click(screen.getByRole("button", { name: "Step Ashore (+ship/leave)" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/leave");
  });

  it("guards Step 6 Vehicle Bay modal when docked at Ceres with empty stores, flips to Plan Freeport Commons when stocked, and restores Scan on surface pads", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Complete a surface scan at a Ceres landing site",
              instructions: "Run +tv/1 scan go.",
              checked: false,
              live_ready: false,
            },
            {
              id: "sound_mineral_pocket",
              title: "Sound pocket",
              instructions: "Run +tv/1 sound go.",
              checked: false,
              live_ready: false,
            },
            {
              id: "mine_carbon_ore",
              title: "Mine 1t carbon_ore",
              instructions: "Run +tv/1 mine go.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    // 1. Docked at Ceres Freeport with 0d provisions -> [CHECK BEFORE UNDOCK] + Step Ashore (+ship/leave)
    const onCmdBlocked = vi.fn();
    const blockedApp = makeApp(quests, "rig", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (blockedApp.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = true;
    (blockedApp.tacsim.ambient as unknown as { docked: boolean; settledPad: boolean; port: string }).docked = true;
    (blockedApp.tacsim.ambient as unknown as { docked: boolean; settledPad: boolean; port: string }).settledPad = false;
    (blockedApp.tacsim.ambient as unknown as { docked: boolean; settledPad: boolean; port: string }).port = "ceres";
    (blockedApp.tacsim.trade as unknown as { venueId: string }).venueId = "ceres";

    const v1 = render(TacsimPortModals, { props: { app: blockedApp, onCmd: onCmdBlocked } });
    const b1 = screen.getByRole("status", { name: "active quest rig bay guidance" });
    expect(b1.textContent).toContain("[CHECK BEFORE UNDOCK] Step 6/7");
    expect(screen.queryByRole("button", { name: /Scan Site/i })).toBeNull();
    const strip1 = screen.getByLabelText("rig bay pre-flight readiness");
    expect(strip1.textContent).toContain("Restock provisions at Co-op Chandlery");
    await fireEvent.click(screen.getByRole("button", { name: "Step Ashore (+ship/leave)" }));
    expect(onCmdBlocked).toHaveBeenCalledWith("+ship/leave");
    expect(blockedApp.tacsim.closeModal).toHaveBeenCalled();
    v1.unmount();

    // 2. Docked at Ceres Freeport with fuel & stores stocked -> [RUN +SHIP/PLAN] + Plan: Freeport Commons
    const onCmdStocked = vi.fn();
    const stockedApp = makeApp(quests, "rig", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (stockedApp.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = true;
    (stockedApp.tacsim.ambient as unknown as { docked: boolean; settledPad: boolean; port: string }).docked = true;
    (stockedApp.tacsim.ambient as unknown as { docked: boolean; settledPad: boolean; port: string }).settledPad = false;
    (stockedApp.tacsim.ambient as unknown as { docked: boolean; settledPad: boolean; port: string }).port = "ceres";
    (stockedApp.tacsim.trade as unknown as { venueId: string }).venueId = "ceres";

    const v2 = render(TacsimPortModals, { props: { app: stockedApp, onCmd: onCmdStocked } });
    const b2 = screen.getByRole("status", { name: "active quest rig bay guidance" });
    expect(b2.textContent).toContain("[RUN +SHIP/PLAN] Step 6/7");
    const strip2 = screen.getByLabelText("rig bay pre-flight readiness");
    expect(strip2.textContent).toContain("Sail to a Ceres landing site before launching rig");
    await fireEvent.click(screen.getByRole("button", { name: /Plan: Freeport Commons/i }));
    expect(onCmdStocked).toHaveBeenCalledWith("+ship/plan commons");
    v2.unmount();

    // 3. Settled on Freeport Commons surface pad -> normal Scan Site (+tv/1 scan go) CTA restored
    const onCmdPad = vi.fn();
    const padApp = makeApp(quests, "rig", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 8,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (padApp.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = true;
    (padApp.tacsim.ambient as unknown as { docked: boolean; settledPad: boolean; port: string }).docked = true;
    (padApp.tacsim.ambient as unknown as { docked: boolean; settledPad: boolean; port: string }).settledPad = true;
    (padApp.tacsim.ambient as unknown as { docked: boolean; settledPad: boolean; port: string }).port = "commons";
    (padApp.tacsim.trade as unknown as { venueId: string }).venueId = "commons";

    const v3 = render(TacsimPortModals, { props: { app: padApp, onCmd: onCmdPad } });
    expect(screen.queryByLabelText("rig bay pre-flight readiness")).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: /Scan Site \(\+tv\/1 scan go\)/i }));
    expect(onCmdPad).toHaveBeenCalledWith("+tv/1 scan go");
    v3.unmount();
  });

  it("shows live pre-flight readiness, restock desk cue, and 1-click Open Exchange in NPC Talk modal during Step 6 pre-mine", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          giver_id: "#31",
          giver_name: "Rosalind Qureshi-Mbeki",
          turn_in_id: "#31",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          next_step: "Restock and scan a Ceres landing site",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", instructions: "+tv/1 scan go", checked: false, live_ready: false },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    // 1. Talking to Rosalind right after Step 5 refit (0d provisions) -> [CHECK BEFORE UNDOCK] + Co-op Chandlery + Open Exchange button
    const dryApp = makeApp(quests, "rig", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (dryApp.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (dryApp.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#31",
      name: "Rosalind Qureshi-Mbeki",
      bio: "Belt surveyor",
      isNpc: true,
    };
    (dryApp.tacsim.trade as unknown as { venueId: string }).venueId = "ceres";

    const v1 = render(TacsimPortModals, { props: { app: dryApp, onCmd: vi.fn() } });
    const status1 = screen.getByRole("status", { name: "npc quest status" });
    expect(status1.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(status1.textContent).toContain("→ Ceres Landing Site");
    expect(status1.textContent).toContain("Restock provisions at Co-op Chandlery");
    await fireEvent.click(screen.getByRole("button", { name: "Open Exchange" }));
    expect(dryApp.tacsim.activeModal).toBe("trade");
    v1.unmount();

    // 2. Provisions stocked (10d) -> [RUN +SHIP/PLAN] & Open Exchange button hidden
    const okApp = makeApp(quests, "rig", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (okApp.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (okApp.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#31",
      name: "Rosalind Qureshi-Mbeki",
      bio: "Belt surveyor",
      isNpc: true,
    };
    (okApp.tacsim.trade as unknown as { venueId: string }).venueId = "ceres";

    const v2 = render(TacsimPortModals, { props: { app: okApp, onCmd: vi.fn() } });
    const status2 = screen.getByRole("status", { name: "npc quest status" });
    expect(status2.textContent).toContain("[RUN +SHIP/PLAN]");
    expect(status2.textContent).not.toContain("Restock provisions");
    expect(screen.queryByRole("button", { name: "Open Exchange" })).toBeNull();
    v2.unmount();
  });

  it("shows Stow/mine carbon ore recovery CTAs instead of misleading Buy carbon ore in Sailing Plan when Step 7 has 0t ore stowed", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell 1t carbon_ore at Stickney Yards",
              instructions: "Check +ship/plan stickney and +market/sell carbon_ore.",
              room_entry: "room.p11_service",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const onCmd = vi.fn();
    const app = makeApp(quests, "sailing", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    render(TacsimPortModals, { props: { app, onCmd } });
    const strip = screen.getByLabelText("sailing pre-flight readiness");
    expect(strip.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(strip.textContent).toContain("Stow/mine carbon ore (+tv/1 recover go or +chart/ground) before undocking");
    expect(strip.textContent).not.toContain("Buy carbon ore before undocking");
    await fireEvent.click(screen.getByRole("button", { name: "Recover Rig (+tv/1 recover go)" }));
    expect(onCmd).toHaveBeenCalledWith("+tv/1 recover go");
    await fireEvent.click(screen.getByRole("button", { name: "Ground Chart (+chart/ground)" }));
    expect(onCmd).toHaveBeenCalledWith("+chart/ground");
    expect(screen.queryByRole("button", { name: "Open Exchange" })).toBeNull();
  });

  it("hides phantom Open Exchange and Step Ashore buttons on a surface landing pad during Step 6 return with 0d stores", () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "mine_carbon_ore",
              title: "Mine 1t carbon_ore at a Ceres landing site",
              instructions: "Run +tv/1 mine go and return to Ceres Freeport.",
              room_entry: "room.c07_exchange",
              checked: true,
              live_ready: true,
            },
          ],
        },
      ],
    });
    const app = makeApp(quests, "sailing", {
      cargoKg: 1_000,
      cargoMaxKg: 100_000,
      cargoL: 1_000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    });
    (app.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = true;
    (app.tacsim as unknown as { ambient: Record<string, unknown> }).ambient = {
      docked: false,
      settledPad: true,
      port: "commons",
    };
    (app.tacsim.trade as unknown as { venueId: string }).venueId = "commons";

    render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
    const strip = screen.getByLabelText("sailing pre-flight readiness");
    expect(strip.textContent).toContain("[CHECK BEFORE UNDOCK]");
    expect(strip.textContent).toContain("Surface pad has no market — return to Ceres Freeport to restock");
    expect(screen.queryByRole("button", { name: "Open Exchange" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Step Ashore (+ship/leave)" })).toBeNull();
  });

  it("surfaces a non-tracked in-room ready turn-in across Exchange and Co-op modals without dropping the tracked quest banner", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Deliver Metals to Stickney Yards",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "buy_metals",
              title: "Buy 5t metals at Ceres Exchange and sell at Stickney Yards",
              instructions: "Use +market/buy metals and +ship/plan stickney.",
              room_entry: "room.c07_exchange",
              checked: false,
              live_ready: false,
            },
          ],
        },
        {
          key: "side.ceres_assay_receipt",
          title: "Assay Receipt Delivery",
          turn_in_name: "Broker Nadia",
          can_finish_now: true,
          ready_to_finish: true,
          finish_cmd: "+quest/finish side.ceres_assay_receipt",
          checkpoints: [],
        },
      ],
    });
    quests.trackedKey = GUIDED_TOUR_KEYS[2] ?? null;

    const onCmd = vi.fn();
    const openQuestDialog = vi.spyOn(quests, "openQuestDialog");
    const app = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });

    // 1. Exchange modal shows BOTH tracked Step 3 trade banner AND secondary [? READY HERE] banner
    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    expect(screen.getByRole("status", { name: "active quest trade guidance" })).toBeTruthy();
    const secBanner = screen.getByRole("status", { name: "secondary quest ready to turn in" });
    expect(secBanner.textContent).toContain("[? READY HERE]");
    expect(secBanner.textContent).toContain("Assay Receipt Delivery");
    expect(secBanner.textContent).toContain("Broker Nadia");
    await fireEvent.click(screen.getByRole("button", { name: "Turn In Now (?)" }));
    expect(onCmd).toHaveBeenCalledWith("+quest/finish side.ceres_assay_receipt");
    r1.unmount();

    // 2. Co-op modal (where Step 3 has no banner) falls back to secondary [QUEST READY] without borrowing Step 3/7 tag
    onCmd.mockClear();
    const coopApp = makeApp(quests, "coop");
    const r2 = render(TacsimPortModals, { props: { app: coopApp, onCmd } });
    const coopReady = screen.getByRole("status", { name: "active quest coop ready to turn in" });
    expect(coopReady.textContent).toContain("[QUEST READY]");
    expect(coopReady.textContent).toContain("Assay Receipt Delivery");
    expect(coopReady.textContent).not.toContain("Step 3/7");
    await fireEvent.click(screen.getByRole("button", { name: "Open Quest Dialog" }));
    expect(openQuestDialog).toHaveBeenCalledWith("side.ceres_assay_receipt");
    r2.unmount();
  });

  it("shows 1-click Clear Hold at Exchange and Refit Dray-P actions inside Ilse's NPC Talk modal during Step 5", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit to a Dray-P Prospector",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#31",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c05_registry",
          next_step: "Empty cargo & provisions, then run +coop/refit prospector",
          checkpoints: [
            {
              id: "refit_dray_prospector",
              title: "Refit hull to Dray-P Prospector",
              instructions: "Run +coop/refit prospector at Ceres Registry.",
              room_entry: "room.c05_registry",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    // 1. With 2t cargo still stowed -> [REFIT CHECK] + Clear Hold at Exchange button opens Exchange
    const onCmd = vi.fn();
    const blockedApp = makeApp(quests, "rig", {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 1000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2, unit: "t", massKg: 2000 }],
    });
    (blockedApp.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (blockedApp.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#18",
      name: "Ilse Oduya-Brandt",
      bio: "Registry steward",
      isNpc: true,
    };

    const r1 = render(TacsimPortModals, { props: { app: blockedApp, onCmd } });
    const status1 = screen.getByRole("status", { name: "npc quest status" });
    expect(status1.textContent).toContain("[REFIT CHECK]");
    expect(status1.textContent).toContain("Stores 10d OK");
    await fireEvent.click(screen.getByRole("button", { name: "Clear Hold at Exchange" }));
    expect(blockedApp.tacsim.activeModal).toBe("trade");
    r1.unmount();

    // 2. Once cargo is empty (provisions & tank stay aboard) -> [READY] + Refit Dray-P (+coop/refit prospector) submits command
    const readyApp = makeApp(quests, "rig", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (readyApp.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (readyApp.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#18",
      name: "Ilse Oduya-Brandt",
      bio: "Registry steward",
      isNpc: true,
    };

    const r2 = render(TacsimPortModals, { props: { app: readyApp, onCmd } });
    const status2 = screen.getByRole("status", { name: "npc quest status" });
    expect(status2.textContent).toContain("[READY]");
    expect(status2.textContent).toContain("Stores 10d OK");
    await fireEvent.click(
      screen.getByRole("button", { name: "Refit Dray-P (+coop/refit prospector)" }),
    );
    expect(onCmd).toHaveBeenCalledWith("+coop/refit prospector");
    r2.unmount();
  });

  it("shows 1-click Co-op, Exchange buy/sell, and Sailing Plan actions in NPC Talk modal across Steps 1, 3, and 7", async () => {
    const onCmd = vi.fn();

    // 1. Step 1 (Ilse): Open Co-op Desk (+coop) jumps straight to Co-op modal
    const q1 = new QuestsStore();
    q1.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          giver_id: "#12",
          giver_name: "Maren Halvorsen",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          next_room_entry: "room.c05_registry",
          next_step: "Enroll with +coop/enroll <ship name>",
          checkpoints: [
            {
              id: "enroll_coop",
              title: "Enroll in the Belt Co-op at the Registry & Co-op Desk",
              instructions: "Type +coop then +coop/enroll <ship name>.",
              room_entry: "room.c05_registry",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const app1 = makeApp(q1, "rig", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 0,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (app1.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (app1.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#18",
      name: "Ilse Oduya-Brandt",
      bio: "Registry steward",
      isNpc: true,
    };
    const r1 = render(TacsimPortModals, { props: { app: app1, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Open Co-op Desk (+coop)" }));
    expect(app1.tacsim.activeModal).toBe("coop");
    r1.unmount();

    // 2. Step 3 at Ceres with 0t metals -> Open Exchange; with 5t metals + fuel + stores -> Sailing Plan -> Stickney Yards
    const q3 = new QuestsStore();
    q3.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#44",
          turn_in_name: "Jonas Achterberg-Nkemelu",
          next_room_entry: "room.p07_receiving",
          next_step: "Buy 5t metals at Ceres and deliver to Stickney Yards",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Buy 5t metals (+market/list) and sail with +ship/plan stickney.",
              room_entry: "room.p07_receiving",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const app3Buy = makeApp(q3, "rig", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (app3Buy.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (app3Buy.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#18",
      name: "Ilse Oduya-Brandt",
      bio: "Registry steward",
      isNpc: true,
    };
    const r2 = render(TacsimPortModals, { props: { app: app3Buy, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Open Exchange" }));
    expect(app3Buy.tacsim.activeModal).toBe("trade");
    r2.unmount();

    const app3Sail = makeApp(q3, "rig", {
      cargoKg: 5_000,
      cargoMaxKg: 100_000,
      cargoL: 5_000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5, unit: "t", massKg: 5000 }],
    });
    (app3Sail.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (app3Sail.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#18",
      name: "Ilse Oduya-Brandt",
      bio: "Registry steward",
      isNpc: true,
    };
    const r3 = render(TacsimPortModals, { props: { app: app3Sail, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Sailing Plan → Stickney Yards" }));
    expect(app3Sail.tacsim.activeModal).toBe("sailing");
    expect(app3Sail.tacsim.selectedDestination).toBe("stickney");
    r3.unmount();

    // 3. Step 3 arrived at Stickney Yards talking to Jonas with 5t metals -> Sell at Exchange (no bogus pre-flight check)
    const app3Sell = makeApp(q3, "rig", {
      cargoKg: 5_000,
      cargoMaxKg: 100_000,
      cargoL: 5_000,
      cargoMaxL: 120_000,
      propellantKg: 2_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5, unit: "t", massKg: 5000 }],
    });
    (app3Sell.tacsim.trade as unknown as { venueId: string; venueLabel: string; portName: string }).venueId = "stickney";
    (app3Sell.tacsim.trade as unknown as { venueLabel: string }).venueLabel = "Stickney Yards";
    (app3Sell.tacsim.trade as unknown as { portName: string }).portName = "Stickney Yards";
    (app3Sell.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (app3Sell.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#44",
      name: "Jonas Achterberg-Nkemelu",
      bio: "Kasei Receiving",
      isNpc: true,
    };
    const r4 = render(TacsimPortModals, { props: { app: app3Sell, onCmd } });
    const statusSell = screen.getByRole("status", { name: "npc quest status" });
    expect(statusSell.textContent).not.toContain("[CHECK BEFORE UNDOCK]");
    await fireEvent.click(screen.getByRole("button", { name: "Sell at Exchange" }));
    expect(app3Sell.tacsim.activeModal).toBe("trade");
    r4.unmount();

    // 4. Step 7 at Ceres missing mined carbon_ore -> never shows phantom Open Exchange; once stowed -> Sailing Plan -> Stickney Yards
    const q7 = new QuestsStore();
    q7.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Mined Ore to Stickney Yards",
          giver_id: "#31",
          giver_name: "Rosalind Qureshi-Mbeki",
          turn_in_id: "#55",
          turn_in_name: "Wren Castillo-Haugen",
          next_room_entry: "room.p11_service",
          next_step: "Sell 1t carbon_ore at Stickney Yards",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell 1 tonne of carbon_ore at Stickney Yards",
              instructions: "Fly to Stickney Yards (+ship/plan stickney) and sell 1t carbon_ore (+market/sell).",
              room_entry: "room.p11_service",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const app7Empty = makeApp(q7, "rig", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (app7Empty.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (app7Empty.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#31",
      name: "Rosalind Qureshi-Mbeki",
      bio: "Occator surveyor",
      isNpc: true,
    };
    const r5 = render(TacsimPortModals, { props: { app: app7Empty, onCmd } });
    expect(screen.queryByRole("button", { name: "Open Exchange" })).toBeNull();
    expect(screen.queryByRole("button", { name: /Sailing Plan/ })).toBeNull();
    r5.unmount();

    const app7Ready = makeApp(q7, "rig", {
      cargoKg: 1_000,
      cargoMaxKg: 100_000,
      cargoL: 1_000,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    });
    (app7Ready.tacsim as unknown as { activeModal: string; focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).activeModal = "npc";
    (app7Ready.tacsim as unknown as { focusedNpc: { id: string; name: string; bio: string; isNpc: boolean } }).focusedNpc = {
      id: "#31",
      name: "Rosalind Qureshi-Mbeki",
      bio: "Occator surveyor",
      isNpc: true,
    };
    const r6 = render(TacsimPortModals, { props: { app: app7Ready, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Sailing Plan → Stickney Yards" }));
    expect(app7Ready.tacsim.activeModal).toBe("sailing");
    expect(app7Ready.tacsim.selectedDestination).toBe("stickney");
    r6.unmount();
  });

  it("Wave 183: Co-op Charter Desk shows Starter Dray specs + Roll Name before enrolling and Active Charter next-step CTAs after", async () => {
    const onCmd = vi.fn();
    const quests = new QuestsStore();

    // 1. First-time pilot without a hull -> Starter Dray specs card + 1-click Roll Name
    const unenrolled = makeApp(quests, "coop");
    (unenrolled.tacsim.ambient as unknown as { ownHullName: string | null; hullName: string | null }).ownHullName = null;
    (unenrolled.tacsim.ambient as unknown as { ownHullName: string | null; hullName: string | null }).hullName = null;
    const r1 = render(TacsimPortModals, { props: { app: unenrolled, onCmd } });

    const specsCard = screen.getByRole("region", { name: "starter dray charter specs" });
    expect(specsCard.textContent).toContain("Starter Dray");
    expect(specsCard.textContent).toContain("100t cargo hold");
    expect(specsCard.textContent).toContain("80t propellant tank");
    expect(specsCard.textContent).toContain("1.0g torch drive");
    expect(specsCard.textContent).toContain("~4h Ceres ↔ Stickney");

    const nameInput = screen.getByRole("textbox", { name: "charter hull name" }) as HTMLInputElement;
    const initialName = nameInput.value;
    await fireEvent.click(screen.getByRole("button", { name: "roll suggested hull name" }));
    expect(nameInput.value).not.toBe(initialName);
    const rolledName = nameInput.value;

    await fireEvent.click(screen.getByRole("button", { name: "Enroll Charter Hull" }));
    expect(onCmd).toHaveBeenCalledWith(`+coop/enroll ${rolledName}`);
    r1.unmount();

    // 2. Already enrolled pilot -> Active Charter vitals strip + 1-click Open Exchange & Board Ship CTAs
    onCmd.mockClear();
    const enrolled = makeApp(quests, "coop", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 55_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    (enrolled.tacsim.ambient as unknown as { ownHullName: string }).ownHullName = "Drift Kestrel";
    (enrolled.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = false;
    const r2 = render(TacsimPortModals, { props: { app: enrolled, onCmd } });

    const charterCard = screen.getByRole("status", { name: "active charter hull status" });
    expect(charterCard.textContent).toContain("Active Charter");
    expect(charterCard.textContent).toContain("Drift Kestrel");
    expect(charterCard.textContent).toContain("Fuel 55/80t · Stores 10d · Hold 0/100t");

    await fireEvent.click(screen.getByRole("button", { name: /Board Ship \(\+ship\/board\)/i }));
    expect(onCmd).toHaveBeenCalledWith("+ship/board");

    await fireEvent.click(screen.getByRole("button", { name: /Open Exchange \(Fuel & Cargo\)/i }));
    expect(enrolled.tacsim.activeModal).toBe("trade");
    r2.unmount();
  });

  it("Wave 196: renders Onboard Engineering Simulator Bay, light-delay relay & dispatches Async Tournament drills", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "sim");
    (app.tacsim.trade as unknown as { simulator: unknown }).simulator = {
      isShipSim: true,
      rigName: "Stickney Commercial Defense Rig",
      hullName: "Phoenix",
      maxPods: 2,
      maxAiPerSide: 3,
      relayDelayS: 222,
      relaySummary: "Under way — ~222 IC s one-way light delay",
      activeDrill: null,
      matchState: "idle",
      aiFill: 1,
      myTeam: "",
      myUnit: "line_tank",
      slots: [],
      tournaments: [
        {
          id: "gunnery",
          title: "Belt Gunnery Qualification",
          summary: "1v3 target drones",
          mode: "skirmish",
          playerUnit: "tacsim.unit.line_tank",
          enemyCount: 3,
          targetS: 180,
          myBestScore: 9850,
          myBestRank: 1,
          leaderboard: [
            {
              rank: 1,
              pilotName: "Ada",
              hullName: "Phoenix",
              shipClass: "Dray",
              score: 9850,
              elapsedMs: 65_000,
              outcome: "win",
              digest: "abc123def456",
              relayDelayS: 222,
            },
          ],
        },
      ],
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    expect(screen.getByRole("heading", { level: 2 }).textContent).toContain("STICKNEY COMMERCIAL DEFENSE RIG — PHOENIX");
    expect(r.container.textContent).toContain("~222 IC s light delay");
    expect(r.container.textContent).toContain("GUNNERY: Ada (9850 pts)");
    expect(r.container.textContent).toContain("You #1 (9850)");

    await fireEvent.click(screen.getByRole("button", { name: "Drill: Gunnery (1v3)" }));
    expect(onCmd).toHaveBeenCalledWith("SIM DRILL gunnery");
    expect(app.tacsim.closeModal).toHaveBeenCalled();
    r.unmount();
  });

  it("Wave 197: filters Async Tournament Leaderboard by drill tab and renders ranked table with digests and relay delay", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "sim");
    (app.tacsim.trade as unknown as { simulator: unknown }).simulator = {
      isShipSim: true,
      rigName: "Stickney Commercial Defense Rig",
      hullName: "Phoenix",
      maxPods: 2,
      maxAiPerSide: 3,
      relayDelayS: 222,
      relaySummary: "Under way — ~222 IC s one-way light delay",
      activeDrill: null,
      matchState: "idle",
      aiFill: 1,
      myTeam: "",
      myUnit: "line_tank",
      slots: [],
      tournaments: [
        {
          id: "gunnery",
          title: "Belt Gunnery Qualification",
          summary: "1v3 target drones",
          mode: "skirmish",
          playerUnit: "tacsim.unit.line_tank",
          enemyCount: 3,
          targetS: 180,
          myBestScore: 10400,
          myBestRank: 1,
          leaderboard: [
            {
              rank: 1,
              pilotName: "Ada",
              hullName: "Phoenix",
              shipClass: "Dray",
              score: 10400,
              elapsedMs: 68_000,
              outcome: "win",
              digest: "abcdef012345",
              relayDelayS: 222,
            },
            {
              rank: 2,
              pilotName: "Bo",
              hullName: "Vanguard",
              shipClass: "Corvette",
              score: 9600,
              elapsedMs: 82_000,
              outcome: "win",
              digest: "998877665544",
              relayDelayS: 0,
            },
          ],
        },
        {
          id: "gauntlet",
          title: "Scout Screen Skirmish",
          summary: "1v2 live scouts",
          mode: "skirmish",
          playerUnit: "tacsim.unit.line_tank",
          enemyCount: 2,
          targetS: 240,
          myBestScore: null,
          myBestRank: null,
          leaderboard: [],
        },
      ],
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    // Default ALL LEADERS view shows overview chips
    expect(r.container.textContent).toContain("GUNNERY: Ada (10400 pts)");
    expect(r.container.textContent).toContain("GAUNTLET: open");

    // Click GUNNERY filter tab -> displays full ranked table
    await fireEvent.click(screen.getByRole("tab", { name: "GUNNERY" }));
    expect(r.container.textContent).toContain("Belt Gunnery Qualification");
    expect(r.container.textContent).toContain("PAR 03:00");
    expect(r.container.textContent).toContain("abcdef012345");
    expect(r.container.textContent).toContain("+222s");
    expect(r.container.textContent).toContain("Vanguard (Corvette)");
    expect(r.container.textContent).toContain("998877665544");
    expect(r.container.textContent).toContain("LAN");

    // Click GAUNTLET filter tab -> displays empty-state callout
    await fireEvent.click(screen.getByRole("tab", { name: "GAUNTLET" }));
    expect(r.container.textContent).toContain("No verified runs posted yet");
    r.unmount();
  });

  it("Wave 200: renders After-Action Drill Debrief banner with PB delta, accuracy, digest, and 1-click Re-fly / Next Drill actions", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "sim");
    (app.tacsim.trade as unknown as { simulator: unknown }).simulator = {
      isShipSim: true,
      rigName: "Stickney Commercial Defense Rig",
      hullName: "Phoenix",
      maxPods: 2,
      maxAiPerSide: 3,
      relayDelayS: 222,
      relaySummary: "Under way — ~222 IC s one-way light delay",
      activeDrill: null,
      matchState: "idle",
      aiFill: 1,
      myTeam: "",
      myUnit: "line_tank",
      slots: [],
      tournaments: [],
      lastDebrief: {
        matchId: 9001,
        drillId: "gunnery",
        drillTitle: "Belt Gunnery Qualification",
        outcome: "win",
        score: 10950,
        elapsedMs: 62_000,
        kills: 3,
        hits: 9,
        shots: 10,
        integrityPct: 96,
        rank: 1,
        isNewPb: true,
        previousBestScore: 10400,
        digest: "abcdef012345",
        relayDelayS: 222,
        nextDrillId: "gauntlet",
        nextDrillTitle: "Scout Screen Skirmish",
        finishedAtS: 1_700_000_000,
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    const debrief = screen.getByRole("status", { name: "last drill debrief" });
    expect(debrief.classList.contains("pb")).toBe(true);
    expect(debrief.textContent).toContain("NEW PERSONAL BEST #1 (+550 pts)");
    expect(debrief.textContent).toContain("Belt Gunnery Qualification");
    expect(debrief.textContent).toContain("10950 pts");
    expect(debrief.textContent).toContain("9/10 hits (90%)");
    expect(debrief.textContent).toContain("96% hull");
    expect(debrief.textContent).toContain("abcdef012345");
    expect(debrief.textContent).toContain("+222s lag");

    await fireEvent.click(screen.getByRole("button", { name: "Re-fly Drill" }));
    expect(onCmd).toHaveBeenCalledWith("SIM DRILL gunnery");
    expect(app.tacsim.closeModal).toHaveBeenCalled();

    await fireEvent.click(screen.getByRole("button", { name: "Next: GAUNTLET" }));
    expect(onCmd).toHaveBeenCalledWith("SIM DRILL gauntlet");
    r.unmount();
  });

  it("Wave 204: renders Drill Medal tier pills and next-medal point gap on Sim Debrief and Tournament rows", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "sim");
    (app.tacsim.trade as unknown as { simulator: unknown }).simulator = {
      isShipSim: true,
      rigName: "Stickney Commercial Defense Rig",
      hullName: "Phoenix",
      maxPods: 2,
      maxAiPerSide: 3,
      relayDelayS: 222,
      relaySummary: "Under way — ~222 IC s one-way light delay",
      activeDrill: null,
      matchState: "idle",
      aiFill: 1,
      myTeam: "",
      myUnit: "line_tank",
      slots: [],
      tournaments: [
        {
          id: "gunnery",
          title: "Belt Gunnery Qualification",
          summary: "1v3 target drones",
          mode: "skirmish",
          playerUnit: "line_tank",
          enemyCount: 3,
          targetS: 180,
          myBestScore: 9850,
          myBestRank: 2,
          myBestMedal: "Gold",
          leaderboard: [
            {
              rank: 1,
              pilotName: "Vega",
              hullName: "Kestrel",
              shipClass: "Corvette",
              score: 11100,
              medal: "Ace",
              elapsedMs: 58_000,
              outcome: "win",
              digest: "112233445566",
              relayDelayS: 120,
            },
          ],
        },
      ],
      lastDebrief: {
        matchId: 9002,
        drillId: "gunnery",
        drillTitle: "Belt Gunnery Qualification",
        outcome: "win",
        score: 9850,
        medal: "Gold",
        nextMedal: "Ace",
        nextMedalScore: 10500,
        elapsedMs: 64_000,
        kills: 3,
        hits: 9,
        shots: 10,
        integrityPct: 94,
        rank: 2,
        isNewPb: true,
        previousBestScore: 9400,
        digest: "aa11bb22cc33",
        relayDelayS: 222,
        nextDrillId: "gauntlet",
        nextDrillTitle: "Scout Screen Skirmish",
        finishedAtS: 1_700_000_000,
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    const debrief = screen.getByRole("status", { name: "last drill debrief" });
    expect(debrief.textContent).toContain("Gold");
    expect(debrief.textContent).toContain("+650 to Ace");

    await fireEvent.click(screen.getByRole("tab", { name: "GUNNERY" }));
    expect(r.container.textContent).toContain("Vega");
    expect(r.container.textContent).toContain("Ace");
    r.unmount();
  });

  it("Wave 205: renders onboard simulator career medal cabinet and launches recommended next drill", async () => {
    const { summarizeShipSimCareer } = await import("$lib/tacsim/trade");
    const SheetPanel = (await import("./SheetPanel.svelte")).default;

    const quests = new QuestsStore();
    const app = makeApp(quests, "sim");
    const onCmd = vi.fn();

    const tournaments = [
      {
        id: "gunnery",
        title: "Belt Gunnery Qualification",
        summary: "1v3 target drones",
        mode: "skirmish",
        playerUnit: "line_tank",
        enemyCount: 3,
        targetS: 180,
        myBestScore: 10850,
        myBestRank: 1,
        myBestMedal: "Ace",
        leaderboard: [],
      },
      {
        id: "gauntlet",
        title: "Scout Screen Skirmish",
        summary: "1v2 scouts",
        mode: "skirmish",
        playerUnit: "line_tank",
        enemyCount: 2,
        targetS: 180,
        myBestScore: 9400,
        myBestRank: 2,
        myBestMedal: "Gold",
        leaderboard: [],
      },
      {
        id: "ford_hold",
        title: "Hold the Crossing",
        summary: "2v2 hold",
        mode: "hold",
        playerUnit: "line_tank",
        enemyCount: 2,
        targetS: 210,
        myBestScore: null,
        myBestRank: null,
        myBestMedal: null,
        leaderboard: [],
      },
    ];

    (app.tacsim.trade as unknown as { simulator: unknown }).simulator = {
      isShipSim: true,
      rigName: "Stickney Commercial Defense Rig",
      hullName: "Phoenix",
      maxPods: 2,
      maxAiPerSide: 3,
      relayDelayS: 222,
      relaySummary: "Under way — ~222 IC s one-way light delay",
      activeDrill: null,
      matchState: "idle",
      aiFill: 1,
      myTeam: "",
      myUnit: "line_tank",
      slots: [],
      tournaments,
      lastDebrief: null,
    };

    // 1. Modal career cabinet shows 2/3 Cleared, 1 Ace, 1 Gold, 20250 pts and recommends uncleared ford_hold
    const r = render(TacsimPortModals, { props: { app, onCmd } });
    const bar = screen.getByRole("region", { name: "simulator career medals" });
    expect(bar.textContent).toContain("2/3 Cleared");
    expect(bar.textContent).toContain("1 Ace");
    expect(bar.textContent).toContain("1 Gold");
    expect(bar.textContent).toContain("20250 pts");

    const recBtn = screen.getByRole("button", { name: "Launch Next: Hold the Crossing" });
    await fireEvent.click(recBtn);
    expect(onCmd).toHaveBeenCalledWith("SIM DRILL ford_hold");
    r.unmount();

    // 2. All drills cleared -> upgrades lowest medal tier (Silver -> Gold)
    const upgraded = summarizeShipSimCareer([
      ...tournaments.slice(0, 2),
      { ...tournaments[2]!, myBestScore: 8100, myBestRank: 4, myBestMedal: "Silver" },
    ]);
    expect(upgraded?.clearedDrills).toBe(3);
    expect(upgraded?.recommendedDrillId).toBe("ford_hold");
    expect(upgraded?.recommendedActionLabel).toBe("Chase Gold: Hold the Crossing");

    // 3. All Ace -> defends lowest-score Ace drill
    const allAce = summarizeShipSimCareer([
      tournaments[0]!,
      { ...tournaments[1]!, myBestScore: 10600, myBestMedal: "Ace" },
      { ...tournaments[2]!, myBestScore: 10700, myBestMedal: "Ace" },
    ]);
    expect(allAce?.allAce).toBe(true);
    expect(allAce?.recommendedDrillId).toBe("gauntlet");
    expect(allAce?.recommendedActionLabel).toBe("Defend Ace: Scout Screen Skirmish");

    // 4. SheetPanel surfaces Simulator Honors card and focuses composer on CTA click
    const focusComposer = vi.fn();
    const sheetApp = {
      ...app,
      focusComposer,
      refreshSheet: vi.fn(),
      sheet: {
        unavailable: false,
        loaded: true,
        approval: null,
        schema: { sections: [] },
        values: {},
      },
    } as unknown as GameApp;
    const rs = render(SheetPanel, { props: { app: sheetApp } });
    const honors = screen.getByLabelText("sheet simulator honors");
    expect(honors.textContent).toContain("2/3 Cleared");
    expect(honors.textContent).toContain("1 Ace");
    expect(honors.textContent).toContain("20250 pts");
    await fireEvent.click(screen.getByRole("button", { name: "Launch Next: Hold the Crossing" }));
    expect(focusComposer).toHaveBeenCalledWith("SIM DRILL ford_hold");
    rs.unmount();

    // 5. In the simulator center the sheet keeps the medals and offers no drill (B-471)
    const sim = (app.tacsim.trade as unknown as { simulator: object }).simulator;
    (app.tacsim.trade as unknown as { simulator: unknown }).simulator = { ...sim, isShipSim: false };
    const rsCenter = render(SheetPanel, { props: { app: sheetApp } });
    expect(screen.getByLabelText("sheet simulator honors").textContent).toContain("2/3 Cleared");
    expect(screen.queryByRole("button", { name: /^Launch Next:/ })).toBeNull();
    rsCenter.unmount();
  });

  it("Wave 216: filters Async Tournament Leaderboard by scope (ALL HULLS / THIS HULL / MY BEST) and displays PAR split-pace delta & #1 gap", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "sim");
    (app.tacsim.trade as unknown as { simulator: unknown }).simulator = {
      isShipSim: true,
      rigName: "Stickney Commercial Defense Rig",
      hullName: "Phoenix",
      maxPods: 2,
      maxAiPerSide: 3,
      relayDelayS: 222,
      relaySummary: "Under way — ~222 IC s one-way light delay",
      activeDrill: null,
      matchState: "idle",
      aiFill: 1,
      myTeam: "",
      myUnit: "line_tank",
      slots: [],
      lastDebrief: {
        matchId: 77,
        drillId: "gunnery",
        drillTitle: "Belt Gunnery Qualification",
        outcome: "win",
        score: 9750,
        medal: "Gold",
        nextMedal: "Ace",
        nextMedalScore: 10500,
        elapsedMs: 82_000,
        kills: 3,
        hits: 8,
        shots: 10,
        integrityPct: 91,
        rank: 2,
        isNewPb: true,
        previousBestScore: 9100,
        digest: "bbb222",
        relayDelayS: 222,
        nextDrillId: "gauntlet",
        nextDrillTitle: "Scout Screen Skirmish",
        finishedAtS: 1000,
      },
      tournaments: [
        {
          id: "gunnery",
          title: "Belt Gunnery Qualification",
          summary: "1v3 target drones",
          mode: "skirmish",
          playerUnit: "tacsim.unit.line_tank",
          enemyCount: 3,
          targetS: 100,
          myBestScore: 9750,
          myBestRank: 2,
          myBestMedal: "Gold",
          leaderboard: [
            {
              rank: 1,
              pilotName: "Ada",
              hullName: "Vanguard",
              shipClass: "Corvette",
              score: 10400,
              medal: "Gold",
              elapsedMs: 68_000,
              outcome: "win",
              digest: "aaa111",
              relayDelayS: 0,
            },
            {
              rank: 2,
              pilotName: "Nick",
              hullName: "Phoenix",
              shipClass: "Dray",
              score: 9750,
              medal: "Gold",
              elapsedMs: 82_000,
              outcome: "win",
              digest: "bbb222",
              relayDelayS: 222,
            },
            {
              rank: 3,
              pilotName: "Bo",
              hullName: "Phoenix",
              shipClass: "Dray",
              score: 8900,
              medal: "Silver",
              elapsedMs: 105_500,
              outcome: "win",
              digest: "ccc333",
              relayDelayS: 222,
            },
          ],
        },
      ],
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    const debrief = screen.getByLabelText("last drill debrief");
    expect(debrief.textContent).toContain("-18.0s vs PAR");

    await fireEvent.click(screen.getByRole("tab", { name: "GUNNERY" }));
    const board = screen.getByLabelText("async tournament leaderboard");
    expect(board.textContent).toContain("-650 to #1");
    expect(board.textContent).toContain("Ada");
    expect(board.textContent).toContain("-32.0s vs PAR");
    expect(board.textContent).toContain("+5.5s vs PAR");

    await fireEvent.click(screen.getByRole("button", { name: "THIS HULL" }));
    expect(board.textContent).not.toContain("Ada");
    expect(board.textContent).toContain("Nick");
    expect(board.textContent).toContain("Bo");

    await fireEvent.click(screen.getByRole("button", { name: "MY BEST" }));
    expect(board.textContent).toContain("Nick");
    expect(board.textContent).not.toContain("Bo");
    r.unmount();
  });

  it("renders split-pane Vendor Shop with default Buy 1, per-row steppers, live Owned badge, and inline Your Hold Sell controls", async () => {
    const quests = new QuestsStore();
    const buyListingAtomic = vi.fn();
    const sellListing = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 3000,
      cargoMaxKg: 100_000,
      cargoL: 1200,
      cargoMaxL: 120_000,
      propellantKg: 15_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 12,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        {
          good: "metals",
          label: "Metal Concentrate",
          qty: 3, movableQty: 3,
          unit: "t",
          massKg: 3000,
          unitMassKg: 1000,
          unitVolumeL: 400,
          volumeL: 1200,
          avgCostMinor: 20_000,
          avgCostText: "200.00cr",
          totalCostMinor: 60_000,
          totalCostText: "600.00cr",
          costSource: "purchased",
          note: "Ceres export concentrate.",
        },
      ],
    } as never);
    Object.assign(app.tacsim, {
      selectedQtyPreset: 1,
      buyListingAtomic,
      sellListing,
      openInventoryModal: vi.fn((goodId?: string) => {
        app.tacsim.selectedInventoryGood = goodId ?? null;
        app.tacsim.activeModal = "inventory";
      }),
    });
    Object.assign(app.tacsim.trade, { venueId: "ceres", hullDocked: true, hullPort: "ceres_port" });
    app.tacsim.trade.asks = [
      {
        listingId: 63,
        side: "ask",
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Freeport Exchange",
        venue: "ceres",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 20_000,
        unitPriceText: "200.00cr",
        funded: true,
      },
      {
        listingId: 64,
        side: "ask",
        goodId: "volatiles",
        itemName: "Water Ice",
        vendorName: "Occator Water",
        venue: "ceres",
        quantity: 10,
        unit: "t",
        unitPriceMinor: 10_000,
        unitPriceText: "100.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.bids = [
      {
        listingId: 91,
        side: "bid",
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Local Foundry",
        venue: "ceres",
        quantity: 12,
        unit: "t",
        unitPriceMinor: 21_500,
        unitPriceText: "215.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 4,
      publishedIcSecs: 345_600,
      ageIcHours: 2,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 28_000,
            bestBidText: "280.00cr",
            bidQty: 400,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });

    // Defaults to Buy 1 and shows live Owned: 3 pill + daily published resale hint
    expect(screen.getAllByText("Owned: 3").length).toBeGreaterThanOrEqual(1);
    expect(document.body.textContent).toContain("Stickney Yards (280.00cr bid, +80cr/u · daily)");

    // Step only Metal Concentrate from 1 -> 3 without changing Water Ice (remains 1)
    const incMetals = screen.getByRole("button", { name: "Increase quantity for Metal Concentrate" });
    await fireEvent.click(incMetals);
    await fireEvent.click(incMetals);

    const buyMetalsBtn = screen.getByRole("button", { name: "Buy 3 t" });
    await fireEvent.click(buyMetalsBtn);
    expect(buyListingAtomic).toHaveBeenCalledWith(app.tacsim.trade.asks[0], 3);
    expect(screen.getByRole("button", { name: "Buy 1 t" })).toBeTruthy();

    // Right-hand Your Hold & Credits pane shows stowed cargo, cost basis, and inline Sell 1
    const holdPane = screen.getByLabelText("your hold and credits");
    expect(holdPane.textContent).toContain("Metal Concentrate");
    expect(holdPane.textContent).toContain("Paid 200.00cr/u (Purchased)");
    expect(holdPane.textContent).toContain("Daily Port Bulletin · IC Day 4 (2h IC ago)");

    const sell1Btn = holdPane.querySelector("button.sellbtn") as HTMLButtonElement;
    expect(sell1Btn).toBeTruthy();
    await fireEvent.click(sell1Btn);
    expect(sellListing).toHaveBeenCalledWith(app.tacsim.trade.bids[0], 1, false);
    r.unmount();
  });

  it("renders dedicated Inventory & Cargo Manifest modal with category filters, weight/space, cost basis, and daily port offers", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "inventory", {
      cargoKg: 4000,
      cargoMaxKg: 100_000,
      cargoL: 1600,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        {
          good: "metals",
          label: "Metal Concentrate",
          qty: 3,
          unit: "t",
          massKg: 3000,
          unitMassKg: 1000,
          unitVolumeL: 400,
          volumeL: 1200,
          category: "metals",
          stowage: "stow.bulk",
          avgCostMinor: 20_000,
          avgCostText: "200.00cr",
          totalCostMinor: 60_000,
          totalCostText: "600.00cr",
          costSource: "purchased",
          note: "Ceres export concentrate.",
        },
        {
          good: "carbon_ore",
          label: "Carbon Ore",
          qty: 1,
          unit: "t",
          massKg: 1000,
          unitMassKg: 1000,
          unitVolumeL: 400,
          volumeL: 400,
          category: "ore",
          stowage: "stow.ore",
          avgCostMinor: 0,
          avgCostText: "0.00cr",
          totalCostMinor: 0,
          totalCostText: "0.00cr",
          costSource: "mined",
          note: "Surface-mined carbonaceous ore.",
        },
      ],
    } as never);
    app.tacsim.trade.portName = "Ceres Freeport";
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 7,
      publishedIcSecs: 604_800,
      ageIcHours: 3,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 28_000,
            bestBidText: "280.00cr",
            bidQty: 500,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
          {
            venue: "ceres",
            portId: "ceres",
            portName: "Ceres Freeport",
            bestBidMinor: 19_000,
            bestBidText: "190.00cr",
            bidQty: 200,
            bestAskMinor: 20_000,
            bestAskText: "200.00cr",
            askQty: 4000,
            isCurrentPort: true,
          },
        ],
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });

    // Weight/space, acquisition cost basis, and daily port offers table render cleanly
    const detailPane = screen.getByLabelText("selected item details and port offers");
    expect(detailPane.textContent).toContain("3.0 t · 1.2 m³");
    expect(detailPane.textContent).toContain("Per t: 1.0 t · 400 L");
    expect(detailPane.textContent).toContain("3% hold mass · 1% hold vol");
    expect(detailPane.textContent).toContain("200.00cr / t");
    expect(detailPane.textContent).toContain("Total paid: 600.00cr");
    expect(detailPane.textContent).toContain("Purchased");
    expect(detailPane.textContent).toContain("Stickney Yards");
    expect(detailPane.textContent).toContain("280.00cr");
    expect(detailPane.textContent).toContain("+80.00 Cr/u");
    expect(detailPane.textContent).toContain("+240.00 Cr");
    expect(detailPane.textContent).toContain("Ceres Freeport");

    // Category filter narrows to Ores and shows Mined cost basis
    await fireEvent.click(screen.getByRole("tab", { name: "Ores" }));
    expect(detailPane.textContent).toContain("Carbon Ore");
    expect(detailPane.textContent).toContain("Mined");

    // Switch back to All -> Plot Course to Stickney Yards opens Sailing Plan
    await fireEvent.click(screen.getByRole("tab", { name: "All" }));
    await fireEvent.click(screen.getByRole("button", { name: "Plot Course" }));
    expect(app.tacsim.selectedDestination).toBe("stickney");
    expect(app.tacsim.activeModal).toBe("sailing");
    expect(onCmd).toHaveBeenCalledWith("+ship/orders");
    r.unmount();
  });

  it("Wave B: renders interactive Jobs, Industry order progress, Debt pay cards, and graphical 24-week SVG chart", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade");
    Object.assign(app.tacsim, {
      marketHistoryLines: [
        "House prices of Volatiles here, by IC week, newest first (3):",
        "  this IC week: ask 110.00 cr, bid 92.00 cr",
        "  last IC week: ask 105.00 cr, bid 88.00 cr",
        "  2 IC weeks ago: ask 100.00 cr, bid 84.00 cr",
      ],
      debtLines: [
        "Your debts:",
        "  #14  350.00cr to Ceres Port Watch (delinquent) — +debts/pay 14",
      ],
      jobBoardLines: [
        "Jobs on this board (1):",
        "Haul: 10 t metals to Stickney Yards. Pays 600.00cr, bond 150.00cr.",
        "  5 IC days from acceptance; posted by Freeport Exchange. Take it: +haul/accept 42",
        "Tomas Lindholm (#802): unit operator; duties: scout",
        "Accept: +sortie/hire #802",
      ],
      industryOrderLines: [
        "The yard here: 2 slots, 1 free.",
        "  Order 7: dray_p x1, booked, short 55 industrial_parts.",
        "  Order 8: dray x1, delivered, ready to collect.",
      ],
    });

    const r = render(TacsimPortModals, { props: { app, onCmd } });

    // 1. 24-Week History tab -> graphical SVG chart + 1-click Debt Pay card
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    const chart = screen.getByLabelText("24-week graphical price chart");
    expect(chart.querySelectorAll("polyline.series-line")).toHaveLength(2);
    expect(chart.querySelectorAll("circle.series-dot")).toHaveLength(6);

    const debtsBox = screen.getByLabelText("open debts cards");
    expect(debtsBox.textContent).toContain("DELINQUENT");
    expect(debtsBox.textContent).toContain("Ceres Port Watch");
    await fireEvent.click(screen.getByRole("button", { name: "Pay Now (350.00cr)" }));
    expect(onCmd).not.toHaveBeenCalledWith("+debts/pay 14");
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Pay (350.00cr)" }));
    expect(onCmd).toHaveBeenCalledWith("+debts/pay 14");

    // 2. Jobs & Crew tab -> interactive Haul & Crew cards with 1-click Accept / Hire
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const jobsBox = screen.getByLabelText("open job board cards");
    expect(jobsBox.textContent).toContain("10 t metals to Stickney Yards");
    expect(jobsBox.textContent).toContain("Tomas Lindholm");
    const acceptHaulCardBtn = jobsBox.querySelector("button.buybtn") as HTMLButtonElement;
    await fireEvent.click(acceptHaulCardBtn);
    expect(onCmd).toHaveBeenCalledWith("+haul/accept 42 go");
    await fireEvent.click(screen.getByRole("button", { name: "Hire Crew" }));
    expect(onCmd).toHaveBeenCalledWith("+sortie/hire #802");

    // 3. Works & Yard tab -> interactive Order cards with Pay Bill & Commission Hull
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    const indBox = screen.getByLabelText("active industry orders");
    expect(indBox.textContent).toContain("Shipyard: 2 slots, 1 free");
    expect(indBox.textContent).toContain("YARD #7");
    expect(indBox.textContent).toContain("YARD #8");
    await fireEvent.click(indBox.querySelector("button.buybtn") as HTMLButtonElement);
    expect(onCmd).toHaveBeenCalledWith("+yard/buy 7");
    await fireEvent.click(indBox.querySelector("button.sellbtn") as HTMLButtonElement);
    expect(onCmd).toHaveBeenCalledWith("+yard/collect 8");
    r.unmount();
  });

  it("Wave C: renders Visual Hold Bay Crate Bar, 1-Click Docked Turnaround Bar, and Ship Systems links in Inventory modal", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const onSilentCmd = vi.fn();
    const app = makeApp(quests, "inventory", {
      cargoKg: 15_000,
      cargoMaxKg: 100_000,
      cargoL: 7_000,
      cargoMaxL: 120_000,
      propellantKg: 20_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 2,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metals", label: "Metal Concentrate", qty: 10, unit: "t", massKg: 10_000 },
        { good: "carbon_ore", label: "Carbon Ore", qty: 5, unit: "t", massKg: 5_000 },
      ],
    });
    app.tacsim.trade.creditsMinor = 500_000;
    app.tacsim.trade.asks = [
      {
        listingId: 501,
        side: "ask",
        goodId: "propellant",
        itemName: "Reaction Mass",
        vendorName: "Occator",
        venue: "ceres",
        quantity: 100,
        unit: "t",
        unitPriceMinor: 1200,
        unitPriceText: "12.00cr",
        funded: true,
      },
      {
        listingId: 502,
        side: "ask",
        goodId: "provisions",
        itemName: "Voyage Provisions",
        vendorName: "Co-op",
        venue: "ceres",
        quantity: 100,
        unit: "d",
        unitPriceMinor: 1500,
        unitPriceText: "15.00cr",
        funded: true,
      },
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });

    // 1. Visual Hold Bay Crate Bar renders 2 clickable crates; clicking Carbon Ore selects it in inspector
    const crateBar = screen.getByLabelText("visual hold bay crates");
    const crateBtns = crateBar.querySelectorAll("button.hold-crate-seg");
    expect(crateBtns).toHaveLength(2);
    await fireEvent.click(crateBtns[1] as HTMLButtonElement);
    const detailPane = screen.getByLabelText("selected item details and port offers");
    expect(detailPane.textContent).toContain("Carbon Ore");

    // 2. 1-Click Docked Turnaround Bar fires commit-paced Fuel + Stores buys via Turnaround All (B-154)
    const turnBar = screen.getByLabelText("docked turnaround bar");
    expect(turnBar.textContent).toContain("Top Up Fuel (+60t");
    expect(turnBar.textContent).toContain("Top Up Stores (+28d");
    await fireEvent.click(screen.getByRole("button", { name: /Turnaround All/i }));
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(onCmd).toHaveBeenCalledWith("+market/buy #501=60 go max=72000");
    app.tacsim.notifyBatchReceipt();
    expect(onCmd).toHaveBeenCalledWith("+market/buy #502=28 go max=42000");

    // 3. Ship Systems quick jump opens Works & Shipyard and silently queries +works
    await fireEvent.click(screen.getByRole("button", { name: "Works & Shipyard" }));
    expect(app.tacsim.activeModal).toBe("trade");
    expect(onSilentCmd).toHaveBeenCalledWith("+works");
    r.unmount();
  });

  it("Wave E: renders Daily Bulletin Arbitrage Trade Runs with 1-click Buy & Plot and Interactive Sailing Plan Order Cards", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const onSilentCmd = vi.fn();
    const buyListingAtomic = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 60_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 40,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.goodsById = buildFallbackGoodsTable();
    app.tacsim.buyListingAtomic = buyListingAtomic;
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.creditsMinor = 300_000;
    app.tacsim.trade.asks = [
      {
        listingId: 701,
        side: "ask",
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Freeport Metals",
        venue: "ceres",
        quantity: 15,
        unit: "t",
        unitPriceMinor: 20_000,
        unitPriceText: "200.00cr",
        funded: true,
      },
      {
        listingId: 702,
        side: "ask",
        goodId: "volatiles",
        itemName: "Volatiles & Ice",
        vendorName: "Occator Ice",
        venue: "ceres",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 9_000,
        unitPriceText: "90.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 25,
      publishedIcSecs: 2_160_000,
      ageIcHours: 2,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 27_000,
            bestBidText: "270.00cr",
            bidQty: 40,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
        volatiles: [
          {
            venue: "luna",
            portId: "luna",
            portName: "Aitken Highport",
            bestBidMinor: 18_000,
            bestBidText: "180.00cr",
            bidQty: 30,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };
    app.tacsim.sailingOrderLines = [
      "The Salt Moth's sailing plan (DR-01), revision 4: running.",
      "  1. buy 20t volatiles — next, at Ceres Freeport",
      "  2. depart luna — pending",
      "  3. sell 20t volatiles — done, at Aitken Highport",
      "Next due: order 1 at Ceres Freeport",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });

    // 1. Top Bulletin Trade Run banner ranks Volatiles -> Aitken Highport (#1) and Metals -> Stickney Yards (#2)
    const banner = screen.getByRole("status", { name: "profitable corridor cargo loader" });
    expect(banner.getAttribute("data-bulletin-arbitrage")).toBe("1");
    expect(banner.textContent).toContain("[BULLETIN TRADE]");
    expect(banner.textContent).toContain("20 Volatiles & Ice → Aitken Highport");
    expect(banner.textContent).toContain("+1800cr profit");

    const altList = screen.getByLabelText("bulletin arbitrage opportunities");
    expect(altList.textContent).toContain("15 Metal Concentrate → Stickney Yards");

    // 1-click Load triggers atomic buy for #1 run
    await fireEvent.click(screen.getByRole("button", { name: /Load 20 Volatiles & Ice/i }));
    expect(buyListingAtomic).toHaveBeenCalledWith(expect.objectContaining({ listingId: 702 }), 20);

    // 1-click Plot -> Aitken Highport switches to Sailing Plan and files +ship/plan luna
    await fireEvent.click(screen.getByRole("button", { name: "Plot → Aitken Highport" }));
    expect(app.tacsim.selectedDestination).toBe("luna");
    expect(app.tacsim.activeModal).toBe("sailing");
    expect(onCmd).toHaveBeenCalledWith("+ship/plan luna");
    r.unmount();

    // 2. Sailing Plan modal renders interactive Filed Sailing Plan Itinerary order cards
    onCmd.mockClear();
    const r2 = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });
    const itinerary = screen.getByLabelText("filed sailing plan orders");
    expect(itinerary.textContent).toContain("running");
    expect(itinerary.textContent).toContain("Rev 4");
    expect(itinerary.textContent).toContain("buy 20t volatiles");
    expect(itinerary.textContent).toContain("depart luna");
    expect(itinerary.textContent).toContain("Next due: order 1 at Ceres Freeport");

    // 2 non-terminal orders (1 & 2) have Skip + Strike buttons; order 3 (done) has none
    const skipBtns = screen.getAllByRole("button", { name: "Skip" });
    const strikeBtns = screen.getAllByRole("button", { name: "Strike" });
    expect(skipBtns).toHaveLength(2);
    expect(strikeBtns).toHaveLength(2);

    await fireEvent.click(skipBtns[0]!);
    expect(onCmd).toHaveBeenCalledWith("+ship/order skip 1");
    await fireEvent.click(strikeBtns[1]!);
    expect(onCmd).not.toHaveBeenCalledWith("+ship/order del 2");
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Strike" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/order del 2");
    await fireEvent.click(screen.getByRole("button", { name: "Pause Plan" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/order pause");
    await fireEvent.click(screen.getByRole("button", { name: "Clear Plan" }));
    expect(onCmd).not.toHaveBeenCalledWith("+ship/order clear");
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Clear?" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/order clear");
    r2.unmount();
  });

  it("Wave F: renders Visual Co-op Buyout Progress Meter and Active Crew & Passenger Roster cards", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const onSilentCmd = vi.fn();

    // 1. Partial Co-op Statement (74% funded) disables Buy Out Hull button and shows shortfall
    const partialApp = makeApp(quests, "coop");
    partialApp.tacsim.coopStatementLines = [
      "Statement: the Salt Moth (DR-01), First Captain program.",
      "  Terms: stake 25,000.00cr; 150‰ of trading margin; buyout 25,000.00cr.",
      "  Sales: 4; margin 6,000.00cr; Co-op share paid 900.00cr.",
      "  Cash: 18,500.00cr available; the buyout is 25,000.00cr.",
      "  Charter: in force.",
    ];
    const r1 = render(TacsimPortModals, { props: { app: partialApp, onCmd, onSilentCmd } });
    const meter1 = screen.getByLabelText("coop charter buyout progress");
    expect(meter1.textContent).toContain("74% to Buyout");
    expect(meter1.textContent).toContain("6500.00cr remaining");
    expect(meter1.textContent).toContain("Sales: 4");
    const buyOutDisabled = screen.getByRole("button", { name: /Buy Out Hull \(74%\)/i }) as HTMLButtonElement;
    expect(buyOutDisabled.disabled).toBe(true);
    r1.unmount();

    // 2. Funded Co-op Statement (100%) enables 1-click Buy Out Hull (+coop/buyout) & Release Charter (+coop/release)
    const readyApp = makeApp(quests, "coop");
    readyApp.tacsim.coopStatementLines = [
      "Statement: the Salt Moth (DR-01), First Captain program.",
      "  Terms: stake 25,000.00cr; 150‰ of trading margin; buyout 25,000.00cr.",
      "  Sales: 9; margin 16,000.00cr; Co-op share paid 2,400.00cr.",
      "  Cash: 27,500.00cr available; the buyout is 25,000.00cr.",
      "  Charter: in force.",
    ];
    const r2 = render(TacsimPortModals, { props: { app: readyApp, onCmd, onSilentCmd } });
    const buyOutBtn = screen.getByRole("button", { name: "Buy Out Hull" }) as HTMLButtonElement;
    expect(buyOutBtn.disabled).toBe(false);
    await fireEvent.click(buyOutBtn);
    expect(onCmd).not.toHaveBeenCalled();
    expect(screen.getByText(/^Press again to send/).textContent).toContain(
      "pays 25,000.00cr and takes the hull's title",
    );
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Buyout: 25,000.00cr" }));
    expect(onCmd).toHaveBeenCalledWith("+coop/buyout");
    await fireEvent.click(screen.getByRole("button", { name: "Refresh Statement" }));
    expect(onSilentCmd).toHaveBeenCalledWith("+coop/statement");
    // B-025: the release asks again and names what is given up; a refresh between drops it.
    await fireEvent.click(screen.getByRole("button", { name: "Release Charter" }));
    expect(onCmd).not.toHaveBeenCalledWith("+coop/release");
    expect(screen.getByText(/^Press again to send/).textContent).toContain(
      "gives up the ship, with the fuel and stores aboard",
    );
    await fireEvent.click(screen.getByRole("button", { name: "Refresh Statement" }));
    await fireEvent.click(screen.getByRole("button", { name: "Release Charter" }));
    expect(onCmd).not.toHaveBeenCalledWith("+coop/release");
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Release: Give Up the Ship" }));
    expect(onCmd).toHaveBeenCalledWith("+coop/release");
    r2.unmount();

    // 3. Active Crew & Passengers Roster cards in Jobs & Crew tab
    onCmd.mockClear();
    const rosterApp = makeApp(quests, "trade");
    rosterApp.tacsim.activeRosterLines = [
      "Crew contract — NPC #802; employer #12; unit operator; duties: scout; hiring port: ceres.",
      "Wage: 120.00cr an IC day to Ceres Port Watch, from the employer's account; 0.00cr in arrears.",
      "Leila Mensah-Kovács: fare reserved; ready to board. Passage to stickney aboard Salt Moth; agreed fare 300.00cr.",
    ];
    const r3 = render(TacsimPortModals, { props: { app: rosterApp, onCmd, onSilentCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const rosterBox = screen.getByLabelText("active crew and passenger roster");
    expect(rosterBox.textContent).toContain("CREW #802");
    expect(rosterBox.textContent).toContain("unit operator; duties: scout");
    expect(rosterBox.textContent).toContain("Leila Mensah-Kovács → stickney");
    expect(rosterBox.textContent).toContain("300.00cr");

    await fireEvent.click(screen.getByRole("button", { name: "Board Crew" }));
    expect(onCmd).toHaveBeenCalledWith("+sortie/board #802");
    await fireEvent.click(screen.getByRole("button", { name: "Unseat" }));
    expect(onCmd).toHaveBeenCalledWith("+sortie/unseat #802");
    await fireEvent.click(screen.getByRole("button", { name: "Discharge" }));
    expect(onCmd).toHaveBeenCalledWith("+sortie/discharge #802");
    await fireEvent.click(screen.getByRole("button", { name: "Invite Aboard" }));
    expect(onCmd).toHaveBeenCalledWith("+passage/board Leila Mensah-Kovács");
    await fireEvent.click(screen.getByRole("button", { name: "Cancel Passage" }));
    expect(onCmd).toHaveBeenCalledWith("+passage/cancel Leila Mensah-Kovács");
    r3.unmount();
  });

  it("Wave G: renders My Active Contracts Portfolio and Personal Market Desk with 1-click Deliver, Withdraw, Accept, and Post", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const onSilentCmd = vi.fn();
    const app = makeApp(quests, "trade");
    app.tacsim.personalMarketLines = [
      "Your listings:",
      "#301 Metal Concentrate — 10 × 240.00cr [ceres] at Captain",
      "You hold 1 of the 12 listings a seller may.",
      "#88 5 × 200.00cr = 1000.00cr — open until 999999",
    ];
    app.tacsim.activeContractLines = [
      "Your hauls, posted and taken:",
      "  H-42  10 metals on hire from Ceres Freeport to Stickney Yards: aboard, held for the job",
      "Your escorts:",
      "  E-11  Salt Moth, escorted on Ceres to Stickney: posted, waiting for an escort",
      "Occator survey commissions — one payment per entry; one active commission per account.",
      "ahuna-a: Ahuna Flank, block A — 500.00cr, 28 IC days; yours: 64/256 pockets; reward escrowed; due IC 142.",
      "Open retrieval jobs:",
      "  R-7  Stray Rig — lies Occator Rim; to Ceres Freeport; fee 800.00cr; 14 IC days left",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });

    // 1. Personal Market Desk inside Exchange Book tab
    const desk = screen.getByLabelText("my listings and open quotes");
    expect(desk.textContent).toContain("1/12 listings");
    expect(desk.textContent).toContain("Metal Concentrate");
    expect(desk.textContent).toContain("Quote #88");

    await fireEvent.click(screen.getByRole("button", { name: "Withdraw" }));
    expect(onCmd).not.toHaveBeenCalledWith("+market/withdraw 301");
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Withdraw" }));
    expect(onCmd).toHaveBeenCalledWith("+market/withdraw 301");
    await fireEvent.click(screen.getByRole("button", { name: "Accept Quote" }));
    expect(onCmd).not.toHaveBeenCalledWith("+market/accept #88");
    await fireEvent.click(screen.getByRole("button", { name: /^Confirm Accept \(.*Cr\)$/ }));
    expect(onCmd).toHaveBeenCalledWith("+market/accept #88");

    // Visual Post Listing drawer converts credits to minor units
    await fireEvent.click(screen.getByRole("button", { name: "Post Listing" }));
    await fireEvent.click(screen.getByRole("button", { name: "Post Ask" }));
    expect(onCmd).toHaveBeenCalledWith("+market/post #99 price=25000 days=7");

    // 2. Active Contracts Portfolio inside Jobs & Crew tab
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const contractsBox = screen.getByLabelText("active player contracts");
    expect(contractsBox.textContent).toContain("My Active Contracts (4)");
    expect(contractsBox.textContent).toContain("10 metals");
    expect(contractsBox.textContent).toContain("64/256 pockets");

    await fireEvent.click(within(contractsBox).getByRole("button", { name: "Deliver Haul" }));
    expect(onCmd).toHaveBeenCalledWith("+haul/deliver H-42 go");
    await fireEvent.click(within(contractsBox).getByRole("button", { name: "Withdraw Escort" }));
    expect(onCmd).toHaveBeenCalledWith("+escort/withdraw E-11 go");
    await fireEvent.click(within(contractsBox).getByRole("button", { name: "Cancel Survey" }));
    expect(onCmd).toHaveBeenCalledWith("+survey/cancel ahuna-a go");
    await fireEvent.click(within(contractsBox).getByRole("button", { name: "Accept Retrieval" }));
    expect(onCmd).toHaveBeenCalledWith("+salvage/accept R-7 go");
    r.unmount();
  });

  it("Wave H: renders dual-pane Ship Hold <-> Port Locker transfer view with charter-lock guard and @inv/move dispatch", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "inventory", {
      vaultId: 401,
      charterLocked: true,
      cargoKg: 5_000,
      cargoMaxKg: 100_000,
      cargoL: 2_000,
      cargoMaxL: 120_000,
      propellantKg: 40_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 20,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metals", label: "Metal Concentrate", qty: 5, movableQty: 5, unit: "t", massKg: 5_000 },
      ],
    } as never);
    app.tacsim.trade.locker = {
      open: true,
      venue: "ceres",
      vaultId: 502,
      massKg: 3_000,
      massLimitKg: 20_000,
      volumeL: 1_200,
      volumeLimitL: 40_000,
      rateMinor: 300,
      rateText: "3.00cr",
      arrearsMinor: 0,
      arrearsText: "0.00cr",
      items: [
        { good: "structural_alloys", label: "Structural Alloys", qty: 3, movableQty: 3, unit: "t", massKg: 3_000 },
      ],
    };

    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Port Locker (1)" }));
    const deck = screen.getByLabelText("ship hold and port locker transfer");
    expect(deck.textContent).toContain("Rent 3.00cr/day");
    expect(deck.textContent).toContain("Chartered hull cargo must be sold from your hold");

    const storeBtnsDisabled = within(deck).getAllByRole("button", { name: "Store 1 →" }) as HTMLButtonElement[];
    expect(storeBtnsDisabled.length).toBeGreaterThanOrEqual(1);
    expect(storeBtnsDisabled.every((btn) => btn.disabled)).toBe(true);

    // Selecting "All" moves all 3 Structural Alloys from Locker -> Hold
    await fireEvent.click(within(deck).getByRole("button", { name: "All" }));
    await fireEvent.click(within(deck).getByRole("button", { name: "← Load 3" }));
    expect(onCmd).toHaveBeenCalledWith("@inv/move 502/structural_alloys:3=401");
    r1.unmount();

    // Owned hull (charterLocked: false) enables Hold -> Locker transfer
    onCmd.mockClear();
    (app.tacsim.trade.stowage as { charterLocked?: boolean }).charterLocked = false;
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Port Locker (1)" }));
    const deck2 = screen.getByLabelText("ship hold and port locker transfer");
    await fireEvent.click(within(deck2).getByRole("button", { name: "5" }));
    const storeFiveBtns = within(deck2).getAllByRole("button", { name: "Store 5 →" });
    await fireEvent.click(storeFiveBtns[0]!);
    expect(onCmd).toHaveBeenCalledWith("@inv/move 401/metals:5=502");
    r2.unmount();
  });

  it("Wave I: queues full multi-leg arbitrage loop from Exchange and custom +ship/order legs from Sailing Plan builder", async () => {
    featureSwitches.tradeLoops = true;
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const onSilentCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 60_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 40,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.goodsById = buildFallbackGoodsTable();
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.creditsMinor = 300_000;
    app.tacsim.trade.asks = [
      {
        listingId: 702,
        side: "ask",
        goodId: "volatiles",
        itemName: "Volatiles & Ice",
        vendorName: "Occator Ice",
        venue: "ceres",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 9_000,
        unitPriceText: "90.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 25,
      publishedIcSecs: 2_160_000,
      ageIcHours: 2,
      cadence: "daily",
      byGood: {
        volatiles: [
          {
            venue: "luna",
            portId: "luna",
            portName: "Aitken Highport",
            bestBidMinor: 18_000,
            bestBidText: "180.00cr",
            bidQty: 30,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };

    // 1. Click Queue Full Run on Daily Bulletin Arbitrage banner -> queues buy, depart, sell all & switches to Sailing Plan
    const r1 = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Queue Full Run" }));
    expect(onCmd.mock.calls).toEqual([["+ship/order buy volatiles 20 max=95 short=hold"]]);
    fileEachOrder(app);
    expect(onCmd).toHaveBeenCalledWith("+ship/order depart luna");
    expect(onCmd).toHaveBeenCalledWith("+ship/order sell volatiles all min=162 short=partial");
    expect(app.tacsim.activeModal).toBe("sailing");
    expect(onSilentCmd).toHaveBeenCalledWith("+ship/orders");
    r1.unmount();

    // 2. Sailing Plan Leg Builder queues custom Buy / Sell / Auto-Refuel / Depart legs
    onCmd.mockClear();
    const r2 = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });
    const builder = screen.getByLabelText("sailing order leg builder");
    await fireEvent.click(within(builder).getByRole("button", { name: "+ Auto-Refuel & Stores" }));
    fileEachOrder(app);
    expect(onCmd).toHaveBeenCalledWith("+ship/order buy propellant fill short=partial");
    expect(onCmd).toHaveBeenCalledWith("+ship/order buy provisions fill short=partial");

    await fireEvent.click(within(builder).getByRole("button", { name: "Sell" }));
    await fireEvent.click(within(builder).getByRole("button", { name: "All" }));
    await fireEvent.click(within(builder).getByRole("button", { name: "Queue Leg" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/order sell metals all short=partial");

    await fireEvent.click(within(builder).getByRole("button", { name: "Depart" }));
    await fireEvent.click(within(builder).getByRole("button", { name: "Queue Leg" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/order depart luna");
    r2.unmount();
  });

  it("Wave J: renders Ship Bay & Ordnance panel, Governed Core Shop cards, and Credit/License standing badges", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const onSilentCmd = vi.fn();
    const app = makeApp(quests, "trade");
    app.tacsim.bayReportLines = [
      "Salt Moth (#99) stands in a workshop.\n" +
        "  Condition: operational.\n" +
        "    hull_front                   damaged       40/100\n" +
        "      autocannon_30mm            nominal 120/200 rounds\n" +
        "  armor hull_front                    120.00cr  4h00\n" +
        "  all                                 120.00cr  4h00\n" +
        "  Order 5: workshop for 120.00cr, open, done in 3h30.",
    ];
    app.tacsim.coreDeskLines = [
      "The Stickney Fitting Shop stands at Berth Gallery.\n" +
        "In your hands: Governed Core #412, a governed Class II core.\n" +
        "A governed Class I core: 1800.00cr, made in 12 IC hours from a certified die.\n" +
        "Core #510: Maren to Pilot, 2400.00cr; 14 days left to accept it.",
    ];
    app.tacsim.accountStandingLines = [
      "Credit: 3200.00cr posted, 400.00cr held, 2800.00cr available.",
      "Your prospecting license from the Freeport Registry, account #77: in force until Day 210 (94 IC days left), then 28 IC days' grace.",
    ];

    // 1. Works & Yard tab renders Bay & Ordnance panel + Governed Core Shop cards with 1-click commands
    const r1 = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));

    const bayPanel = screen.getByLabelText("ship bay and ordnance status");
    expect(bayPanel.textContent).toContain("Salt Moth");
    expect(bayPanel.textContent).toContain("hull_front");
    expect(bayPanel.textContent).toContain("120/200 rds");
    await fireEvent.click(within(bayPanel).getByRole("button", { name: "Repair Armor" }));
    expect(onCmd).toHaveBeenCalledWith("+bay/order #99=armor");
    await fireEvent.click(within(bayPanel).getByRole("button", { name: "Cancel Bay Order" }));
    expect(onCmd).toHaveBeenCalledWith("+bay/cancel #99");

    const corePanel = screen.getByLabelText("governed core shop");
    expect(corePanel.textContent).toContain("Stickney Fitting Shop");
    expect(corePanel.textContent).toContain("Governed Core #412");
    await fireEvent.click(within(corePanel).getByRole("button", { name: "Confirm Class I Order" }));
    expect(onCmd).toHaveBeenCalledWith("+core/buy I go");
    // Review B-28: Direct Fit to Hull and Accept Offer (`... go`) enforce 2-click confirm.
    onCmd.mockClear();
    await fireEvent.click(within(corePanel).getByRole("button", { name: "Fit to Hull" }));
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(within(corePanel).getByRole("button", { name: "Confirm Fit to Hull" }));
    expect(onCmd).toHaveBeenCalledWith("+core/fit #412=#99 go");
    onCmd.mockClear();
    // CL.0 (B-453): the first click asks the server for the terms, so its price is on screen.
    await fireEvent.click(within(corePanel).getByRole("button", { name: "Accept Offer" }));
    expect(onCmd.mock.calls).toEqual([["+core/accept #510"]]);
    await fireEvent.click(within(corePanel).getByRole("button", { name: "Confirm Accept Offer" }));
    expect(onCmd.mock.calls).toEqual([["+core/accept #510"], ["+core/accept #510=go"]]);
    r1.unmount();

    // 2. Co-op Desk renders Credit Line & Prospecting License standing badges + 1-click actions
    onCmd.mockClear();
    onSilentCmd.mockClear();
    app.tacsim.activeModal = "coop";
    const r2 = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });
    const standing = screen.getByLabelText("credit and prospecting license badges");
    expect(standing.textContent).toContain("2800.00cr available");
    expect(standing.textContent).toContain("Held 400.00cr");
    expect(standing.textContent).toContain("Active · 94d left");
    await fireEvent.click(within(standing).getByRole("button", { name: "Check License" }));
    expect(onSilentCmd).toHaveBeenCalledWith("+license");
    // The first press asks the server for its price, the second pays it.
    await fireEvent.click(within(standing).getByRole("button", { name: "Extend License" }));
    expect(onCmd.mock.calls).toEqual([["+license/buy"]]);
    await fireEvent.click(within(standing).getByRole("button", { name: "Confirm License" }));
    expect(onCmd.mock.calls).toEqual([["+license/buy"], ["+license/buy go"]]);
    r2.unmount();
  });

  it("Wave K: renders visual Sortie Roster & Launch Board with preflight lights and Pilot Medical & Extraction strip", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const onSilentCmd = vi.fn();
    const app = makeApp(quests, "trade");
    app.tacsim.sortieBoardLines = [
      "Draft 4, revision 2, organizer #12 — +sortie/plan 12:4\n" +
        "Discard: +sortie/discard 4:2\n" +
        "Prepared detachment for draft 4, activation revision 3 (source draft revision 2, duty Mining).\n" +
        "Accepted unit/person reservations intact: yes.\n" +
        "Carrier surface berth: Freeport Commons; Pad Ramp A.\n" +
        "Slot 1: unit #201 — player #12.\n" +
        "  Unit currently aboard selected carrier: yes.\n" +
        "  Your Deploy authority: allowed now.\n" +
        "  Operator OperateCrew authority: allowed now.\n" +
        "  Unit condition: nominal; power yes; control yes; self movement yes; weapons yes.\n" +
        "  Player currently aboard selected carrier: yes; accepted physical helm station present: yes.\n" +
        "Slot 2: unit #202 — NPC #802.\n" +
        "Arrange NPC station: +sortie/seat 4:3=2\n" +
        "Release: +sortie/deactivate 4:3",
    ];
    app.tacsim.pilotConditionLines = [
      "Crew: incapacitated, stranded on Ahuna Flank in #201; treatment begins at the next port you stand in.",
    ];

    // 1. Jobs & Crew tab renders Sortie Roster & Launch Board with preflight readiness lights & 1-click commands
    const r1 = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const board = screen.getByLabelText("sortie roster and launch board");
    expect(board.textContent).toContain("Draft #4");
    expect(board.textContent).toContain("Reservations Intact");
    expect(board.textContent).toContain("Freeport Commons; Pad Ramp A");
    await fireEvent.click(within(board).getByRole("button", { name: "Run Preflight" }));
    expect(onSilentCmd).toHaveBeenCalledWith("+sortie/preflight 4:3");
    await fireEvent.click(within(board).getByRole("button", { name: "Seat NPC" }));
    expect(onCmd).toHaveBeenCalledWith("+sortie/seat 4:3=2");
    await fireEvent.click(within(board).getByRole("button", { name: "Launch All" }));
    expect(onCmd).toHaveBeenCalledWith("+sortie/launch 4:3=all");
    await fireEvent.click(within(board).getByRole("button", { name: "Activate Mining" }));
    expect(onCmd).not.toHaveBeenCalledWith("+sortie/activate 4:2=mining");
    await fireEvent.click(within(board).getByRole("button", { name: "Confirm Mining" }));
    expect(onCmd).toHaveBeenCalledWith("+sortie/activate 4:2=mining");
    r1.unmount();

    // 2. Co-op Desk renders Pilot Medical & Field Condition strip with 1-click Request Extraction when stranded/incapacitated
    onCmd.mockClear();
    onSilentCmd.mockClear();
    app.tacsim.activeModal = "coop";
    const r2 = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });
    const med = screen.getByLabelText("pilot medical and condition status");
    expect(med.textContent).toContain("Incapacitated");
    expect(med.textContent).toContain("stranded on Ahuna Flank");
    await fireEvent.click(within(med).getByRole("button", { name: "Check Condition" }));
    expect(onSilentCmd).toHaveBeenCalledWith("+sortie/condition");
    await fireEvent.click(within(med).getByRole("button", { name: "Request Extraction" }));
    expect(onCmd).toHaveBeenCalledWith("+sortie/extract");
    r2.unmount();
  });

  it("renders Wave AE simulator chassis dossier, AI fill/core class cap, quick presets, and match lifecycle controls", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "sim");
    render(TacsimPortModals, { props: { app, onCmd } });

    const dossier = screen.getByLabelText("simulator chassis dossier");
    expect(dossier.textContent).toContain("Line Tank");
    expect(dossier.textContent).toContain("Front 400 / Turret 350");

    await fireEvent.click(screen.getByRole("button", { name: "Biped Mk2" }));
    expect(onCmd).toHaveBeenCalledWith("SIM UNIT biped_mk2");
    expect(dossier.textContent).toContain("Biped Mk2");
    expect(dossier.textContent).toContain("Thermal Mk1");

    const aiRow = screen.getByRole("group", { name: "simulator ai fill and core class" });
    await fireEvent.click(within(aiRow).getByRole("button", { name: "4v4" }));
    expect(onCmd).toHaveBeenCalledWith("sim ai 4");
    await fireEvent.click(within(aiRow).getByRole("button", { name: "Class II" }));
    expect(onCmd).toHaveBeenCalledWith("sim ai class II");

    const lifeRow = screen.getByRole("group", { name: "simulator quick presets and lifecycle" });
    await fireEvent.click(within(lifeRow).getByRole("button", { name: "1v1 Duel" }));
    // B-318: from a range, the mode goes first.
    expect(onCmd.mock.calls.slice(-2)).toEqual([["sim mode skirmish"], ["sim ai 1"]]);
    await fireEvent.click(within(lifeRow).getByRole("button", { name: "My Debrief" }));
    expect(onCmd).toHaveBeenCalledWith("sim report");
    for (const [act, sends] of [["Concede", "sim concede"], ["Abort", "sim abort"]] as const) {
      await fireEvent.click(within(lifeRow).getByRole("button", { name: act }));
      expect(onCmd).not.toHaveBeenCalledWith(sends);
      await fireEvent.click(within(lifeRow).getByRole("button", { name: `Confirm ${act}` }));
      expect(onCmd).toHaveBeenCalledWith(sends);
    }

    // Wave AK: Doctrine Mind profile selector for AI Fill and Own Slot
    const mindRow = screen.getByRole("group", { name: "simulator doctrine mind profile" });
    await fireEvent.click(within(mindRow).getByRole("button", { name: "Hunter" }));
    expect(onCmd).toHaveBeenCalledWith("sim ai mind Standard profile Hunter");
    await fireEvent.click(within(mindRow).getByRole("button", { name: "My Slot" }));
    await fireEvent.click(within(mindRow).getByRole("button", { name: "Sniper" }));
    expect(onCmd).toHaveBeenCalledWith("sim mind Standard profile Sniper");
  });

  it("Wave HZ: Ship Sim Bay shows 3v3 AI fill, clamps preset labels, highlights active AI fill, and launches Recent Replays from SIM HISTORY", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "sim");
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      hasShipSim: true,
      shipSimRigName: "Engineering Sim Rig",
      simAiFill: 3,
    };
    app.tacsim.trade = {
      ...app.tacsim.trade,
      simulator: {
        isShipSim: true,
        rigName: "Engineering Sim Rig",
        hullName: "Dray",
        relayDelayS: 0,
        relaySummary: null,
        activeDrill: null,
        myTeam: "red",
        myUnit: "line_tank",
        maxPods: 2,
        maxAiPerSide: 3,
        matchState: "idle",
        aiFill: 3,
        slots: [],
        tournaments: [],
        lastDebrief: null,
      },
    };
    const realStore = new TacsimPortStore({
      hasPanel: () => false,
      subscribePanel: () => false,
      sendCommand: () => {},
      selfCharacterId: () => null,
    });
    realStore.recordOutboundCommand("sim history");
    realStore.observeSys("  #42  red wins  3m12s  3 v 3");
    realStore.observeSys("  #45  blue wins [hold]  2m40s  3 v 3");
    app.tacsim.recentSimReplays = realStore.recentSimReplays;

    render(TacsimPortModals, { props: { app, onCmd } });

    const aiRow = screen.getByRole("group", { name: "simulator ai fill and core class" });
    const ai3Btn = within(aiRow).getByRole("button", { name: "3v3" });
    expect(ai3Btn.getAttribute("aria-pressed")).toBe("true");
    expect(within(aiRow).queryByRole("button", { name: "4v4" })).toBeNull();
    expect(within(aiRow).queryByRole("button", { name: "6v6" })).toBeNull();

    const lifeRow = screen.getByRole("group", { name: "simulator quick presets and lifecycle" });
    expect(within(lifeRow).getByRole("button", { name: "3v3 Skirmish" })).toBeTruthy();
    expect(within(lifeRow).getByRole("button", { name: "3v3 Hold" })).toBeTruthy();

    const replayRow = screen.getByRole("group", { name: "recent match replays" });
    const replayBtns = within(replayRow).getAllByRole("button");
    expect(replayBtns[0]!.textContent).toBe("Replay #45 (HOLD)");
    expect(replayBtns[1]!.textContent).toBe("Replay #42 (RED)");

    await fireEvent.click(replayBtns[0]!);
    expect(onCmd).toHaveBeenCalledWith("sim replay 45");
    expect(app.tacsim.closeModal).toHaveBeenCalled();
  });

  it("Wave JC: Simulator Console exposes aria-pressed across chassis/mode/class/doctrine/scope and renders Red vs Blue roster tally", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "sim");
    app.tacsim.trade = {
      ...app.tacsim.trade,
      simulator: {
        isShipSim: false,
        rigName: null,
        hullName: "Dray",
        relayDelayS: 0,
        relaySummary: null,
        activeDrill: null,
        myTeam: "red",
        myUnit: "line_tank",
        maxPods: 6,
        maxAiPerSide: 6,
        matchState: "forming",
        aiFill: 2,
        slots: [
          { team: "red", index: 1, pilotName: "Nick", unit: "tacsim.unit.line_tank", seated: true },
          { team: "red", index: 2, pilotName: "AI-1", unit: "tacsim.unit.scout_tank", seated: false },
          { team: "blue", index: 1, pilotName: "AI-2", unit: "tacsim.unit.heavy_tank", seated: false },
        ],
        tournaments: [
          {
            id: "gunnery",
            title: "Gunnery Drill",
            summary: "1v3 target range",
            mode: "skirmish",
            playerUnit: "line_tank",
            enemyCount: 3,
            targetS: 120,
            myBestScore: 840,
            myBestRank: 1,
            myBestMedal: "Gold",
            leaderboard: [],
          },
        ],
        lastDebrief: null,
      },
    };
    render(TacsimPortModals, { props: { app, onCmd } });

    expect(screen.getByLabelText("simulator roster tally").textContent).toBe("Red 2 vs Blue 1");
    expect(screen.getByRole("button", { name: "Line Tank" }).getAttribute("aria-pressed")).toBe("true");
    expect(screen.getByRole("button", { name: "skirmish" }).getAttribute("aria-pressed")).toBe("true");
    expect(screen.getByRole("button", { name: "hold" }).getAttribute("aria-pressed")).toBe("false");

    const aiRow = screen.getByRole("group", { name: "simulator ai fill and core class" });
    const classIBtn = within(aiRow).getByRole("button", { name: "Class I" });
    expect(classIBtn.getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(classIBtn);
    expect(classIBtn.getAttribute("aria-pressed")).toBe("true");

    const mindRow = screen.getByRole("group", { name: "simulator doctrine mind profile" });
    expect(within(mindRow).getByRole("button", { name: "AI Fill" }).getAttribute("aria-pressed")).toBe("true");
    expect(within(mindRow).getByRole("button", { name: "My Slot" }).getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(within(mindRow).getByRole("button", { name: "Hunter" }));
    expect(within(mindRow).getByRole("button", { name: "Hunter" }).getAttribute("aria-pressed")).toBe("true");

    const scopeRow = screen.getByRole("group", { name: "tournament scope filter" });
    expect(within(scopeRow).getByRole("button", { name: "ALL HULLS" }).getAttribute("aria-pressed")).toBe("true");
    await fireEvent.click(within(scopeRow).getByRole("button", { name: "THIS HULL" }));
    expect(within(scopeRow).getByRole("button", { name: "THIS HULL" }).getAttribute("aria-pressed")).toBe("true");
    expect(within(scopeRow).getByRole("button", { name: "ALL HULLS" }).getAttribute("aria-pressed")).toBe("false");
  });

  it("Wave JM: Simulator Console syncs server team/chassis, separates AI vs My Slot doctrine, guards running Start/Range, and formats multi-underscore next drill", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "sim");
    app.tacsim.trade = {
      ...app.tacsim.trade,
      simulator: {
        isShipSim: true,
        rigName: "Engineering Sim Rig",
        hullName: "Dray",
        relayDelayS: 0,
        relaySummary: null,
        activeDrill: "gunnery",
        myTeam: "blue",
        myUnit: "tacsim.unit.heavy_mk1",
        maxPods: 2,
        maxAiPerSide: 3,
        matchState: "running",
        aiFill: 2,
        slots: [],
        tournaments: [],
        lastDebrief: {
          matchId: 77,
          drillId: "gunnery",
          drillTitle: "Gunnery Drill",
          outcome: "win",
          score: 9200,
          medal: "Gold",
          nextMedal: "Ace",
          nextMedalScore: 10500,
          elapsedMs: 65000,
          kills: 3,
          hits: 8,
          shots: 10,
          integrityPct: 92,
          digest: "ab12cd34",
          rank: 2,
          isNewPb: false,
          previousBestScore: 9500,
          nextDrillId: "ford_hold_elite",
          nextDrillTitle: "Ford Hold Elite",
          relayDelayS: 0,
          finishedAtS: 1700000000,
        },
      },
    };
    render(TacsimPortModals, { props: { app, onCmd } });

    // Server team & chassis sync
    const redBtn = screen.getByRole("button", { name: "Join Red Team" });
    const blueBtn = screen.getByRole("button", { name: "Join Blue Team" });
    expect(blueBtn.getAttribute("aria-pressed")).toBe("true");
    expect(redBtn.getAttribute("aria-pressed")).toBe("false");
    expect(screen.getByRole("button", { name: "Heavy Mk1" }).getAttribute("aria-pressed")).toBe("true");
    expect(screen.getByLabelText("simulator chassis dossier").textContent).toContain("Heavy Mk1");

    await fireEvent.click(redBtn);
    expect(redBtn.getAttribute("aria-pressed")).toBe("true");
    expect(blueBtn.getAttribute("aria-pressed")).toBe("false");
    expect(onCmd).toHaveBeenCalledWith("SIM TEAM red");

    // Active running match disables Start & Range buttons
    const startBtn = screen.getByRole("button", { name: "Match Running" }) as HTMLButtonElement;
    const range3Btn = screen.getByRole("button", { name: "Target Range (3)" }) as HTMLButtonElement;
    const range1Btn = screen.getByRole("button", { name: "Range 1" }) as HTMLButtonElement;
    expect(startBtn.disabled).toBe(true);
    expect(range3Btn.disabled).toBe(true);
    expect(range1Btn.disabled).toBe(true);

    // Multi-underscore next drill label replaces all underscores
    expect(screen.getByRole("button", { name: "Next: FORD HOLD ELITE" })).toBeTruthy();

    // Independent AI Fill vs My Slot doctrine profile state
    const mindRow = screen.getByRole("group", { name: "simulator doctrine mind profile" });
    await fireEvent.click(within(mindRow).getByRole("button", { name: "Hunter" }));
    expect(within(mindRow).getByRole("button", { name: "Hunter" }).getAttribute("aria-pressed")).toBe("true");

    await fireEvent.click(within(mindRow).getByRole("button", { name: "My Slot" }));
    expect(within(mindRow).getByRole("button", { name: "Hunter" }).getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(within(mindRow).getByRole("button", { name: "Sniper" }));
    expect(within(mindRow).getByRole("button", { name: "Sniper" }).getAttribute("aria-pressed")).toBe("true");

    await fireEvent.click(within(mindRow).getByRole("button", { name: "AI Fill" }));
    expect(within(mindRow).getByRole("button", { name: "Hunter" }).getAttribute("aria-pressed")).toBe("true");
    expect(within(mindRow).getByRole("button", { name: "Sniper" }).getAttribute("aria-pressed")).toBe("false");
  });

  it("Wave JW: Sailing Plan disables Clear & Undock when ship hull is wrecked, docking, or under way", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();

    const appWreck = makeApp(quests, "sailing");
    (appWreck.tacsim as unknown as { spaceFire: { hullPct: number | null } }).spaceFire = { hullPct: 0 };
    const r1 = render(TacsimPortModals, { props: { app: appWreck, onCmd } });
    const wreckBtn = screen.getByRole("button", { name: "Hull Wrecked" }) as HTMLButtonElement;
    expect(wreckBtn.disabled).toBe(true);
    r1.unmount();

    const appDock = makeApp(quests, "sailing");
    (appDock as unknown as { picture: { spaceDockingData: unknown } }).picture = {
      spaceDockingData: { active: true },
    };
    const r2 = render(TacsimPortModals, { props: { app: appDock, onCmd } });
    const dockBtn = screen.getByRole("button", { name: "Docking Active" }) as HTMLButtonElement;
    expect(dockBtn.disabled).toBe(true);
    r2.unmount();

    const appWay = makeApp(quests, "sailing");
    appWay.tacsim.trade = {
      ...appWay.tacsim.trade,
      voyage: {
        status: "under_way",
        origin: "Ceres Freeport",
        destination: "Stickney Yards",
        leg: 1,
        legs: 2,
        etaIcDays: "11.4",
        etaUtc: "19:20 UTC",
        etaRealSeconds: 600,
        progressPermille: 400,
        capturedAtMs: Date.now(),
        summary: "Under way for Stickney Yards",
      },
    };
    const r3 = render(TacsimPortModals, { props: { app: appWay, onCmd } });
    const wayBtn = screen.getByRole("button", { name: "Under Way" }) as HTMLButtonElement;
    expect(wayBtn.disabled).toBe(true);
    r3.unmount();
  });

  it("Wave KG: Ground Sim modal disables drill launches, debrief refly/next, mode, AI fill/class, and quick presets during running match or wrecked ship bay while keeping station OOC center usable", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();

    const makeSimBayApp = (matchState: string, hullPct: number, isShipSim = true) => {
      const app = makeApp(quests, "sim");
      (app.tacsim as unknown as { spaceFire: { hullPct: number | null } }).spaceFire = { hullPct };
      app.tacsim.trade = {
        ...app.tacsim.trade,
        simulator: {
          isShipSim,
          rigName: "Engineering Sim Rig",
          hullName: "Drift Kestrel",
          relayDelayS: 0,
          relaySummary: null,
          activeDrill: "gunnery",
          myTeam: "red",
          myUnit: "tacsim.unit.line_tank",
          maxPods: 2,
          maxAiPerSide: 3,
          matchState,
          aiFill: 2,
          slots: [],
          tournaments: [
            {
              id: "gunnery",
              title: "Belt Gunnery Qualification",
              summary: "1v3 gunnery drill",
              mode: "skirmish",
              playerUnit: "tacsim.unit.line_tank",
              enemyCount: 3,
              targetS: 60,
              myBestScore: 9400,
              myBestRank: 2,
              myBestMedal: "Gold",
              leaderboard: [],
            },
            {
              id: "gauntlet",
              title: "Scout Screen Skirmish",
              summary: "1v2 scout screen",
              mode: "skirmish",
              playerUnit: "tacsim.unit.line_tank",
              enemyCount: 2,
              targetS: 90,
              myBestScore: null,
              myBestRank: null,
              myBestMedal: null,
              leaderboard: [],
            },
          ],
          lastDebrief: {
            matchId: 88,
            drillId: "gunnery",
            drillTitle: "Belt Gunnery Qualification",
            outcome: "win",
            score: 9400,
            medal: "Gold",
            nextMedal: "Ace",
            nextMedalScore: 10500,
            elapsedMs: 62000,
            kills: 3,
            hits: 9,
            shots: 10,
            integrityPct: 94,
            digest: "cc33dd44",
            rank: 2,
            isNewPb: false,
            previousBestScore: 9500,
            nextDrillId: "gauntlet",
            nextDrillTitle: "Scout Screen Skirmish",
            relayDelayS: 0,
            finishedAtS: 1700000000,
          },
        },
      };
      return app;
    };

    // 1. Running match disables drill launches, debrief refly/next, recommended drill, mode, AI fill/class, and quick presets
    const rRun = render(TacsimPortModals, { props: { app: makeSimBayApp("running", 95), onCmd } });
    for (const label of [
      "Re-fly Drill",
      "Next: GAUNTLET",
      "Launch Next: Scout Screen Skirmish",
      "Drill: Gunnery (1v3)",
      "Drill: Gauntlet (1v2)",
      "Drill: Hold Ford (2v2)",
      "Drill: Biped Duel (1v1)",
      "Match Running",
      "Target Range (3)",
      "Range 1",
      "skirmish",
      "hold",
      "1v1",
      "2v2",
      "1v1 Duel",
    ]) {
      const btn = screen.getByRole("button", { name: label }) as HTMLButtonElement;
      expect(btn.disabled, `${label} must disable while match is running`).toBe(true);
    }
    expect((screen.getByRole("button", { name: "Leaderboard" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Abort" }) as HTMLButtonElement).disabled).toBe(false);
    rRun.unmount();

    // 2. Idle match in wrecked Ship Sim Bay disables launches & shows Hull Wrecked on start button
    const rWreck = render(TacsimPortModals, { props: { app: makeSimBayApp("idle", 0, true), onCmd } });
    expect((screen.getByRole("button", { name: "Hull Wrecked" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Drill: Gunnery (1v3)" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Re-fly Drill" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "skirmish" }) as HTMLButtonElement).disabled).toBe(true);
    rWreck.unmount();

    // 3. Station OOC Simulator Center stays enabled even when ship hullPct is 0
    const rCenter = render(TacsimPortModals, { props: { app: makeSimBayApp("idle", 0, false), onCmd } });
    expect((screen.getByRole("button", { name: "Start Match (SIM START)" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "skirmish" }) as HTMLButtonElement).disabled).toBe(false);
    // B-471: the server refuses every drill there, and answers the leaderboard.
    expect(screen.queryAllByRole("button", { name: /^(Drill:|Re-fly Drill|Next:|Launch Next:)/ })).toEqual([]);
    expect(screen.getByRole("button", { name: "Leaderboard" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Copy Receipt" })).toBeTruthy();
    // The console says where drills are flown, and an empty board does not point at buttons that are not there.
    expect(screen.getByLabelText("async tournament drills").textContent).toContain(
      "Drills launch from the simulator bay in your ship's Engineering.",
    );
    const board = screen.getByLabelText("async tournament leaderboard");
    await fireEvent.click(screen.getByRole("tab", { name: "GAUNTLET" }));
    expect(board.textContent).toContain("No verified runs posted yet.");
    expect(board.textContent).not.toContain("above");
    await fireEvent.click(screen.getByRole("button", { name: "THIS HULL" }));
    expect(board.textContent).toContain("Switch scope.");
    rCenter.unmount();
  });

  it("Wave KR: guards Inventory turnaround and Sailing Step Ashore on wrecked, docking, closed-docking, and under-way states", () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();

    const makeInvApp = (opts: {
      hullPct?: number;
      spaceMode?: string;
      spaceDockingData?: unknown;
      voyage?: unknown;
    }) => {
      const app = makeApp(quests, "inventory", {
        cargoKg: 0,
        cargoMaxKg: 100_000,
        cargoL: 0,
        cargoMaxL: 120_000,
        propellantKg: 10_000,
        propellantMaxKg: 80_000,
        provisionsCrewDays: 0,
        provisionsMaxCrewDays: 120,
        cargoLines: [],
      });
      app.tacsim.trade.creditsMinor = 500_000;
      app.tacsim.trade.asks = [
        {
          listingId: 501,
          side: "ask",
          goodId: "propellant",
          itemName: "Reaction Mass",
          vendorName: "Occator",
          venue: "ceres",
          quantity: 100,
          unit: "t",
          unitPriceMinor: 1200,
          unitPriceText: "12.00cr",
          funded: true,
        },
        {
          listingId: 502,
          side: "ask",
          goodId: "provisions",
          itemName: "Voyage Provisions",
          vendorName: "Co-op",
          venue: "ceres",
          quantity: 100,
          unit: "d",
          unitPriceMinor: 1500,
          unitPriceText: "15.00cr",
          funded: true,
        },
      ];
      (app.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire =
        typeof opts.hullPct === "number" ? { hullPct: opts.hullPct } : undefined;
      (app as unknown as { picture?: { spaceMode?: string; spaceDockingData?: unknown } }).picture = {
        spaceMode: opts.spaceMode,
        spaceDockingData: opts.spaceDockingData ?? null,
      };
      app.tacsim.trade.voyage = (opts.voyage ?? null) as never;
      return app;
    };

    // 1. Wrecked hull blocks Inventory docked turnaround controls
    const rWreck = render(TacsimPortModals, { props: { app: makeInvApp({ hullPct: 0 }), onCmd } });
    expect(screen.getByLabelText("docked turnaround bar").textContent).toContain("Hull Wrecked — turnaround unavailable");
    expect(screen.queryByRole("button", { name: /Top Up Fuel/i })).toBeNull();
    expect(screen.queryByRole("button", { name: /Turnaround All/i })).toBeNull();
    rWreck.unmount();

    // 2. A live docking frame blocks Inventory turnaround controls
    const rDock = render(TacsimPortModals, { props: { app: makeInvApp({ hullPct: 90, spaceMode: "docking", spaceDockingData: { active: true } }), onCmd } });
    expect(screen.getByLabelText("docked turnaround bar").textContent).toContain("Docking Active — turnaround unavailable");
    expect(screen.queryByRole("button", { name: /Top Up Fuel/i })).toBeNull();
    rDock.unmount();

    // 3. Closed/inactive docking object does NOT falsely block turnaround or Clear & Undock
    const rClosed = render(TacsimPortModals, {
      props: { app: makeInvApp({ hullPct: 90, spaceMode: "cockpit", spaceDockingData: { active: false, closed: true } }), onCmd },
    });
    expect(screen.getByRole("button", { name: /Top Up Fuel/i })).toBeTruthy();
    rClosed.unmount();

    // 4. Under-way voyage blocks Inventory turnaround controls
    const rWay = render(TacsimPortModals, {
      props: { app: makeInvApp({ hullPct: 90, voyage: { status: "under_way", destination: "Stickney Yards" } }), onCmd },
    });
    expect(screen.getByLabelText("docked turnaround bar").textContent).toContain("Under Way — turnaround unavailable");
    expect(screen.queryByRole("button", { name: /Top Up Fuel/i })).toBeNull();
    rWay.unmount();

    // 5. Sailing Plan respects a live docking frame and hides Step Ashore (+ship/leave) while docking
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2]!,
          title: "Metals Down the Corridor",
          next_step: "Sell metals at Stickney",
          checkpoints: [{ id: "deliver", title: "Deliver metals to Stickney", checked: false, live_ready: false }],
        },
      ],
      available: [],
      completed: [],
    });
    const sailDockApp = makeApp(quests, "sailing", {
      cargoKg: 5000,
      cargoMaxKg: 100_000,
      cargoL: 2000,
      cargoMaxL: 120_000,
      propellantKg: 0,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "metals", label: "Metals", qty: 5, unit: "t", massKg: 5000 }],
    });
    sailDockApp.tacsim.isAboardShip = true;
    (sailDockApp as unknown as { picture?: { spaceMode?: string; spaceDockingData?: unknown } }).picture = {
      spaceMode: "docking",
      spaceDockingData: { active: true },
    };
    const rSailDock = render(TacsimPortModals, { props: { app: sailDockApp, onCmd } });
    expect((screen.getByRole("button", { name: "Docking Active" }) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.queryByRole("button", { name: /Step Ashore/i })).toBeNull();
    rSailDock.unmount();
  });

  it("Wave LC: Sailing Plan disables File Sailing Plan & Queue Depart Leg, suppresses aboard [QUEST ARRIVED], and Rig Bay hides Return +ship/plan & restock hints on wreck/docking/departing", async () => {
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2]!,
          title: "Metals Down the Corridor",
          next_step: "Sell metals at Stickney",
          checkpoints: [{ id: "deliver", title: "Deliver metals to Stickney", checked: false, live_ready: false }],
        },
      ],
      available: [],
      completed: [],
    });
    const onCmd = vi.fn();

    // 1. Sailing Plan while aboard at destination port with wrecked hull: disables File Sailing Plan, suppresses [QUEST ARRIVED], disables Queue Leg on depart
    const wreckSailApp = makeApp(quests, "sailing", {
      cargoKg: 5000,
      cargoMaxKg: 100_000,
      cargoL: 2000,
      cargoMaxL: 120_000,
      propellantKg: 20_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "metals", label: "Metals", qty: 5, unit: "t", massKg: 5000 }],
    });
    wreckSailApp.tacsim.isAboardShip = true;
    wreckSailApp.tacsim.trade.venueId = "stickney";
    wreckSailApp.tacsim.ambient.port = "stickney";
    (wreckSailApp.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 0 };

    const rWreckSail = render(TacsimPortModals, { props: { app: wreckSailApp, onCmd } });
    const planBtn = screen.getByRole("button", { name: /File Sailing Plan/i }) as HTMLButtonElement;
    expect(planBtn.disabled).toBe(true);
    expect(planBtn.title).toContain("Hull wrecked");
    expect(document.body.textContent).not.toContain("[QUEST ARRIVED]");
    // Switch leg builder to Depart -> Queue Leg must be disabled
    await fireEvent.click(screen.getByRole("button", { name: "Depart" }));
    const queueLegBtn = screen.getByRole("button", { name: "Queue Leg" }) as HTMLButtonElement;
    expect(queueLegBtn.disabled).toBe(true);
    rWreckSail.unmount();

    // 2. Rig Bay modal on settled pad shows Return → ... when healthy, and hides it when hull is wrecked
    const emptyQuests = new QuestsStore();
    const rigHealthyApp = makeApp(emptyQuests, "rig", {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 2000,
      cargoMaxL: 120_000,
      propellantKg: 20_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "carbon_ore", label: "Carbon Ore", qty: 2, unit: "t", massKg: 2000 }],
    });
    rigHealthyApp.tacsim.isAboardShip = true;
    rigHealthyApp.tacsim.ambient.settledPad = true;
    (rigHealthyApp.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 90 };

    const rRigHealthy = render(TacsimPortModals, { props: { app: rigHealthyApp, onCmd } });
    expect(screen.getByRole("button", { name: /Return →/i })).toBeTruthy();
    rRigHealthy.unmount();

    const rigWreckApp = makeApp(emptyQuests, "rig", {
      cargoKg: 2000,
      cargoMaxKg: 100_000,
      cargoL: 2000,
      cargoMaxL: 120_000,
      propellantKg: 20_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "carbon_ore", label: "Carbon Ore", qty: 2, unit: "t", massKg: 2000 }],
    });
    rigWreckApp.tacsim.isAboardShip = true;
    rigWreckApp.tacsim.ambient.settledPad = true;
    (rigWreckApp.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 0 };

    const rRigWreck = render(TacsimPortModals, { props: { app: rigWreckApp, onCmd } });
    expect(screen.queryByRole("button", { name: /Return →/i })).toBeNull();
    rRigWreck.unmount();
  });

  it("Wave LU: exchange search, quick filters, ask affordability & projected profit, bid P/L & max sell stepper, and hold pane payouts", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 9000,
      cargoMaxKg: 100_000,
      cargoL: 10_300,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 15,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.trade.stowage.cargoLines = [
      {
        good: "industrial_parts",
        label: "Industrial Parts",
        qty: 2, movableQty: 2,
        unit: "t",
        massKg: 2000,
        volumeL: 4600,
        avgCostMinor: 45_000,
        avgCostText: "450.00cr",
        costSource: "purchased",
      },
      {
        good: "carbon_ore",
        label: "Carbon Ore",
        qty: 4, movableQty: 4,
        unit: "t",
        massKg: 4000,
        volumeL: 4800,
        avgCostMinor: 0,
        avgCostText: "0.00cr",
        costSource: "mined",
      },
      {
        good: "structural_alloys",
        label: "Structural Alloys",
        qty: 3, movableQty: 3,
        unit: "t",
        massKg: 3000,
        volumeL: 900,
        avgCostMinor: 40_000,
        avgCostText: "400.00cr",
        costSource: "purchased",
      },
    ];
    app.tacsim.trade.creditsMinor = 50_000;
    app.tacsim.trade.creditsText = "500.00 Cr";
    Object.assign(app.tacsim.trade, { venueId: "ceres", hullDocked: true, hullPort: "ceres_port" });
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 18,
      publishedIcSecs: 1_555_200,
      ageIcHours: 2,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 28_000,
            bestBidText: "280.00cr",
            bidQty: 500,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
        volatiles: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 9_000,
            bestBidText: "90.00cr",
            bidQty: 400,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };
    app.tacsim.trade.asks = [
      {
        listingId: 63,
        side: "ask",
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Ceres Ore Factor",
        venue: "ceres",
        quantity: 25,
        unit: "t",
        unitPriceMinor: 20_000,
        unitPriceText: "200.00 Cr",
        funded: true,
      },
      {
        listingId: 64,
        side: "ask",
        goodId: "volatiles",
        itemName: "Water Ice",
        vendorName: "Freeport Ice Desk",
        venue: "ceres",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 11_000,
        unitPriceText: "110.00 Cr",
        funded: true,
      },
    ];
    app.tacsim.trade.bids = [
      {
        listingId: 71,
        side: "bid",
        goodId: "industrial_parts",
        itemName: "Industrial Parts",
        vendorName: "Ceres Yard Quartermaster",
        venue: "ceres",
        quantity: 10,
        unit: "t",
        unitPriceMinor: 60_000,
        unitPriceText: "600.00 Cr",
        funded: true,
      },
      {
        listingId: 72,
        side: "bid",
        goodId: "carbon_ore",
        itemName: "Carbon Ore",
        vendorName: "Smelter Intake",
        venue: "ceres",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 8_000,
        unitPriceText: "80.00 Cr",
        funded: true,
      },
      {
        listingId: 73,
        side: "bid",
        goodId: "structural_alloys",
        itemName: "Structural Alloys",
        vendorName: "Lowball Salvager",
        venue: "ceres",
        quantity: 8,
        unit: "t",
        unitPriceMinor: 30_000,
        unitPriceText: "300.00 Cr",
        funded: true,
      },
      {
        listingId: 74,
        side: "bid",
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Empty Buyer",
        venue: "ceres",
        quantity: 12,
        unit: "t",
        unitPriceMinor: 18_000,
        unitPriceText: "180.00 Cr",
        funded: true,
      },
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });

    // 1. Stepping Metals ask (#63) to qty 3 (600cr > 500cr credits) shows projected total profit & credit shortfall
    const incMetals = screen.getByRole("button", { name: "Increase quantity for Metal Concentrate" });
    await fireEvent.click(incMetals);
    await fireEvent.click(incMetals);
    expect(document.body.textContent).toContain("Est. +240.00 Cr total at Stickney Yards");
    expect(document.body.textContent).toContain("Short 100.00 Cr");

    // 2. Standing Bids show live line revenue, P/L vs cost basis (profit, mined, loss), (none in hold), and Max sell stepper
    expect(document.body.textContent).toContain("Est. +150.00 Cr profit");
    expect(document.body.textContent).toContain("Mined (+80.00 Cr net)");
    expect(document.body.textContent).toContain("Est. -100.00 Cr loss");
    expect(document.body.textContent).toContain("(none in hold)");

    const maxSellParts = screen.getByRole("button", { name: "Max sell quantity for Industrial Parts" });
    await fireEvent.click(maxSellParts);
    expect(document.body.textContent).toContain("=+1,200.00 Cr");
    expect(document.body.textContent).toContain("Est. +300.00 Cr profit");

    // 3. Hold pane displays live sell payout labels & local sell P/L
    const holdPane = screen.getByLabelText("your hold and credits");
    expect(holdPane.textContent).toContain("Sell 1 (+600cr)");
    expect(holdPane.textContent).toContain("Sell All (+1200cr)");
    expect(holdPane.textContent).toContain("Local sell: Est. +300.00 Cr profit");

    // 4. Exchange search input isolates by vendor/item/#id and preserves distinct aria-label
    const searchInput = screen.getByLabelText("filter exchange listings") as HTMLInputElement;
    await fireEvent.input(searchInput, { target: { value: "Smelter" } });
    expect(document.body.textContent).toContain("Smelter Intake");
    expect(document.body.textContent).not.toContain("Ceres Ore Factor");
    expect(document.body.textContent).not.toContain("Lowball Salvager");
    await fireEvent.click(screen.getByRole("button", { name: "clear exchange filter" }));

    // 5. Quick filter chips: In Hold & Profitable
    const quickGroup = screen.getByRole("group", { name: "exchange quick filters" });
    await fireEvent.click(quickGroup.querySelectorAll("button")[1]!); // In Hold
    expect(document.body.textContent).toContain("Industrial Parts");
    expect(document.body.textContent).not.toContain("Water Ice");

    await fireEvent.click(quickGroup.querySelectorAll("button")[2]!); // Profitable
    expect(document.body.textContent).toContain("Ceres Ore Factor");
    expect(document.body.textContent).toContain("Ceres Yard Quartermaster");
    expect(document.body.textContent).toContain("Smelter Intake");
    expect(document.body.textContent).not.toContain("Freeport Ice Desk");
    expect(document.body.textContent).not.toContain("Lowball Salvager");

    r.unmount();
  });

  it("Wave LX: inventory portfolio valuation banner, 1-click plot best sell port, and search/sorting", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "inventory", {
      cargoKg: 18_000,
      cargoMaxKg: 100_000,
      cargoL: 11_000,
      cargoMaxL: 120_000,
      propellantKg: 20_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 20,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.stowage.cargoLines = [
      {
        good: "structural_alloys",
        label: "Alloy Stock",
        category: "alloys",
        qty: 2,
        unit: "t",
        massKg: 2000,
        volumeL: 600,
        avgCostMinor: 48_000,
        avgCostText: "480.00cr",
        totalCostMinor: 96_000,
        costSource: "purchased",
      },
      {
        good: "metals",
        label: "Metal Concentrate",
        category: "metals",
        qty: 10,
        unit: "t",
        massKg: 10_000,
        volumeL: 4000,
        avgCostMinor: 20_000,
        avgCostText: "200.00cr",
        totalCostMinor: 200_000,
        costSource: "purchased",
      },
      {
        good: "carbon_ore",
        label: "Carbon Ore",
        category: "ore",
        stowage: "stow.ore",
        qty: 6,
        unit: "t",
        massKg: 6000,
        volumeL: 7200,
        avgCostMinor: 0,
        avgCostText: "0.00cr",
        totalCostMinor: 0,
        costSource: "mined",
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 22,
      publishedIcSecs: 1_900_800,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 28_000, bestBidText: "280.00cr", bidQty: 1000, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
        carbon_ore: [
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 9_000, bestBidText: "90.00cr", bidQty: 500, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
          { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 5_000, bestBidText: "50.00cr", bidQty: 500, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: true },
        ],
        structural_alloys: [
          { venue: "luna", portId: "luna", portName: "Aitken Highport", bestBidMinor: 50_000, bestBidText: "500.00cr", bidQty: 100, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });

    // 1. Portfolio valuation banner aggregates cost basis, best market value, net P/L, and best single sell port
    const portfolio = screen.getByLabelText("cargo portfolio valuation");
    expect(portfolio.textContent).toContain("2,960.00 Cr");
    expect(portfolio.textContent).toContain("4,340.00 Cr");
    expect(portfolio.textContent).toContain("Est. Net +1,380.00 Cr");
    expect(portfolio.textContent).toContain("Stickney Yards");

    // 2. Sorting switches order: Value puts Metal Concentrate first; Name puts Alloy Stock first
    const sortGroup = screen.getByRole("group", { name: "inventory sort order" });
    await fireEvent.click(within(sortGroup).getByRole("button", { name: "Value" }));
    const listPane = screen.getByLabelText("stowed inventory list");
    expect(listPane.querySelectorAll("button.inv-card")[0]?.textContent).toContain("Metal Concentrate");

    await fireEvent.click(within(sortGroup).getByRole("button", { name: "Name" }));
    expect(listPane.querySelectorAll("button.inv-card")[0]?.textContent).toContain("Alloy Stock");

    // 3. Instant search isolates Carbon Ore (preserving distinct aria-label)
    const searchInput = screen.getByLabelText("filter inventory items") as HTMLInputElement;
    await fireEvent.input(searchInput, { target: { value: "carbon" } });
    expect(listPane.querySelectorAll("button.inv-card").length).toBe(1);
    expect(listPane.textContent).toContain("Carbon Ore");
    await fireEvent.click(screen.getByRole("button", { name: "clear inventory filter" }));

    // 4. Clicking Plot -> Stickney Yards switches to Sailing modal and emits +ship/plan stickney
    const plotBtn = within(portfolio).getByRole("button", { name: /Plot → Stickney Yards/i });
    await fireEvent.click(plotBtn);
    expect(app.tacsim.selectedDestination).toBe("stickney");
    expect(app.tacsim.activeModal).toBe("sailing");
    expect(onCmd).toHaveBeenCalledWith("+ship/plan stickney");
    r.unmount();

    // 5. Wrecked hull disables Plot Best Port CTA
    app.tacsim.activeModal = "inventory";
    (app.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 0 };
    const rWreck = render(TacsimPortModals, { props: { app, onCmd } });
    const portfolioWreck = screen.getByLabelText("cargo portfolio valuation");
    expect((within(portfolioWreck).getByRole("button", { name: "Hull Wrecked" }) as HTMLButtonElement).disabled).toBe(true);
    rWreck.unmount();
  });

  it("Wave MA: renders multi-port Daily Bulletin Spread Matrix with From Here scope, Filter Buy jump, and wrecked-hull plot guards", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 20_000,
      cargoMaxKg: 100_000,
      cargoL: 20_000,
      cargoMaxL: 120_000,
      propellantKg: 60_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.asks = [
      {
        listingId: 801,
        side: "ask",
        goodId: "metals",
        itemName: "Metals",
        vendorName: "Occator Foundry",
        venue: "ceres",
        quantity: 50,
        unit: "t",
        unitPriceMinor: 20_000,
        unitPriceText: "200.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 27,
      publishedIcSecs: 2_332_800,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: null, bestBidText: null, bidQty: 0, bestAskMinor: 20_000, bestAskText: "200.00cr", askQty: 80, isCurrentPort: true },
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 30_000, bestBidText: "300.00cr", bidQty: 60, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
        industrial_parts: [
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: null, bestBidText: null, bidQty: 0, bestAskMinor: 40_000, bestAskText: "400.00cr", askQty: 25, isCurrentPort: false },
          { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 62_000, bestBidText: "620.00cr", bidQty: 40, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: true },
        ],
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });

    // 1. Toggle Spreads (2) -> displays both corridors sorted by hold-scaled profit
    const spreadsToggle = screen.getByRole("button", { name: "Spreads (2)" });
    await fireEvent.click(spreadsToggle);
    const matrix = screen.getByLabelText("multi-port bulletin spread matrix");
    expect(matrix.textContent).toContain("Metals");
    expect(matrix.textContent).toContain("+100cr/t (+50%)");
    expect(matrix.textContent).toContain("Hold 60t → Est. +6000cr");
    expect(matrix.textContent).toContain("Industrial Parts");
    expect(matrix.textContent).toContain("+220cr/t (+55%)");
    expect(matrix.textContent).toContain("Hold 25t → Est. +5500cr");

    // 2. Buy From Here scope isolates Ceres-origin Metals run
    const scopeGroup = within(matrix).getByRole("group", { name: "spread matrix scope" });
    await fireEvent.click(within(scopeGroup).getByRole("button", { name: "Buy From Here" }));
    expect(matrix.textContent).toContain("Metals");
    expect(matrix.textContent).not.toContain("Industrial Parts");

    // 3. Clicking Filter Buy closes spread view and prefills Exchange search with Metals
    await fireEvent.click(within(matrix).getByRole("button", { name: "Filter Buy" }));
    expect(screen.queryByLabelText("multi-port bulletin spread matrix")).toBeNull();
    const searchInput = screen.getByLabelText("filter exchange listings") as HTMLInputElement;
    expect(searchInput.value).toBe("Metals");

    // 4. Reopen Spreads (All Corridors) and click Plot Sell (ceres) on remote corridor -> emits +ship/plan ceres
    await fireEvent.input(searchInput, { target: { value: "" } });
    await fireEvent.click(screen.getByRole("button", { name: "Spreads (2)" }));
    const matrix2 = screen.getByLabelText("multi-port bulletin spread matrix");
    await fireEvent.click(within(matrix2).getByRole("button", { name: "All Corridors" }));
    await fireEvent.click(within(matrix2).getByRole("button", { name: "Plot Sell (ceres)" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/plan ceres");
    r.unmount();

    // 5. Wrecked hull disables Plot Buy / Plot Sell in Spread Matrix
    app.tacsim.activeModal = "trade";
    (app.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 0 };
    const rW = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Spreads (2)" }));
    const matrixW = screen.getByLabelText("multi-port bulletin spread matrix");
    expect((within(matrixW).getByRole("button", { name: "Plot Buy (stickney)" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(matrixW).getByRole("button", { name: "Plot Sell (stickney)" }) as HTMLButtonElement).disabled).toBe(true);
    rW.unmount();
  });

  it("Wave MB: Sailing Plan shows burn-adjusted net trip margin, round-trip fuel check, and empty-hold outbound load prompt with underway/wrecked guards", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "sailing", {
      cargoKg: 10_000,
      cargoMaxKg: 100_000,
      cargoL: 4_000,
      cargoMaxL: 120_000,
      propellantKg: 60_000,
      propellantMaxKg: 120_000,
      provisionsCrewDays: 20,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.creditsMinor = 100_000;
    app.tacsim.trade.stowage.cargoLines = [
      {
        good: "metals",
        label: "Metal Concentrate",
        qty: 10,
        unit: "t",
        massKg: 10_000,
        avgCostMinor: 20_000,
        totalCostMinor: 200_000,
        costSource: "purchased",
      },
    ];
    app.tacsim.trade.asks = [
      { listingId: 901, side: "ask", goodId: "propellant", itemName: "Reaction Mass", vendorName: "Occator Tank", venue: "ceres", quantity: 200, unit: "t", unitPriceMinor: 1_000, unitPriceText: "10.00cr", funded: true },
      { listingId: 902, side: "ask", goodId: "provisions", itemName: "Crew Provisions", vendorName: "Freeport Stores", venue: "ceres", quantity: 100, unit: "d", unitPriceMinor: 2_000, unitPriceText: "20.00cr", funded: true },
      { listingId: 903, side: "ask", goodId: "metals", itemName: "Metal Concentrate", vendorName: "Occator Foundry", venue: "ceres", quantity: 20, unit: "t", unitPriceMinor: 20_000, unitPriceText: "200.00cr", funded: true },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 28,
      publishedIcSecs: 2_419_200,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 30_000, bestBidText: "300.00cr", bidQty: 200, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
      },
    };
    (app as unknown as { chart: unknown }).chart = {
      frame: {
        chart: {
          vantage: { body: "ceres", port: "Ceres Freeport" },
          routes: [
            {
              to: "stickney",
              venue: "stickney",
              body: "phobos",
              legs: [{ from: "ceres", to: "stickney" }],
              loaded: { total_s: 356_451, burn_t: 50, crew_days: 5 },
              empty: { total_s: 356_451, burn_t: 45, crew_days: 5 },
            },
          ],
        },
      },
    };

    // 1. Loaded ship: Round trip short (+40t), Cargo Net +1000cr, Burn ~600cr -> Net Trip +400cr
    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    const summary = screen.getByRole("status", { name: "selected route preflight summary" });
    expect(summary.textContent).toContain("Round trip short (+40t)");
    expect(summary.textContent).toContain("Est. ~3000cr (+1000cr net)");
    expect(summary.textContent).toContain("Burn ~600cr → Net Trip +400cr");
    r1.unmount();

    // 2. Empty hold with 100t fuel: nothing is cleared + 1-click Load 5t Metal Concentrate CTA
    app.tacsim.trade.stowage.cargoKg = 0;
    app.tacsim.trade.stowage.cargoLines = [];
    app.tacsim.trade.stowage.propellantKg = 100_000;
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    const summary2 = screen.getByRole("status", { name: "selected route preflight summary" });
    expect(summary2.textContent).toContain("[RUN +SHIP/PLAN]");
    expect(summary2.textContent).toContain("Empty hull: Fuel 100/50t");
    expect(summary2.textContent).not.toMatch(/\bOK\b|READY|Round trip/);
    expect(summary2.classList.contains("ready")).toBe(false);
    const emptyPrompt = screen.getByLabelText("empty hold outbound trade prompt");
    expect(emptyPrompt.textContent).toContain("Metal Concentrate");
    expect(emptyPrompt.textContent).toContain("+100cr/t, est. +500cr for 5t");
    await fireEvent.click(within(emptyPrompt).getByRole("button", { name: "Load 5t Metal Concentrate" }));
    expect(onCmd).not.toHaveBeenCalledWith("+market/buy #903=5 go max=100000");
    await fireEvent.click(within(emptyPrompt).getByRole("button", { name: "Confirm Buy 5t (1000cr)" }));
    expect(onCmd).toHaveBeenCalledWith("+market/buy #903=5 go max=100000");
    r2.unmount();

    // 3. Wrecked hull hides empty-hold outbound load prompt
    (app.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 0 };
    const r3 = render(TacsimPortModals, { props: { app, onCmd } });
    expect(screen.queryByLabelText("empty hold outbound trade prompt")).toBeNull();
    r3.unmount();
  });

  it("Wave ME: 24-Week History renders Buy/Sell signals and 24w averages, and Port Works renders refining value-add and hold input readiness", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 13_000,
      cargoMaxKg: 100_000,
      cargoL: 5_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metal_ore", label: "Metal Ore", qty: 10, unit: "t", massKg: 10_000 },
        { good: "carbon_ore", label: "Carbon Ore", qty: 3, unit: "t", massKg: 3_000 },
      ],
    });
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 30,
      publishedIcSecs: 2_592_000,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 31_000,
            bestBidText: "310.00cr",
            bidQty: 120,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
        metal_ore: [
          {
            venue: "ceres",
            portId: "ceres",
            portName: "Ceres Freeport",
            bestBidMinor: 7_000,
            bestBidText: "70.00cr",
            bidQty: 200,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: true,
          },
        ],
      },
    };
    app.tacsim.marketHistoryLines = [
      "House prices of Volatiles here, by IC week, newest first (4):",
      "  this IC week: ask 80.00 cr, bid 70.00 cr",
      "  last IC week: ask 100.00 cr, bid 85.00 cr",
      "  2 IC weeks ago: ask 110.00 cr, bid 90.00 cr",
      "  3 IC weeks ago: ask 110.00 cr, bid 95.00 cr",
    ];

    // 1. Price History Buy Signal + dynamic sample window ("4w avg", Review B-139)
    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    const sig1 = screen.getByLabelText("24-week market price signal");
    expect(sig1.textContent).toContain("Buy Signal (-20% vs 4w avg)");
    expect(document.body.textContent).toContain("24w Avg: 100.00 cr");

    // 2. Port Works refining value-add & hold readiness
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    const metalsMargin = screen.getByLabelText("refining margin for metals");
    expect(metalsMargin.textContent).toContain("Inputs Ready");
    expect(metalsMargin.textContent).toContain("+540.00 Cr before works fee");
    expect(metalsMargin.textContent).toContain("700.00 Cr in → 1,240.00 Cr @ Stickney Yards");

    const carbonMargin = screen.getByLabelText("refining margin for carbon_feedstock");
    expect(carbonMargin.textContent).toContain("Hold 3/5 Carbon Ore");
    r1.unmount();

    // 3. Price History Sell Signal when latest bid surges above 4w average
    app.tacsim.marketHistoryLines = [
      "House prices of Metals here, by IC week, newest first (4):",
      "  this IC week: ask 340.00 cr, bid 300.00 cr",
      "  last IC week: ask 290.00 cr, bid 250.00 cr",
      "  2 IC weeks ago: ask 280.00 cr, bid 230.00 cr",
      "  3 IC weeks ago: ask 270.00 cr, bid 220.00 cr",
    ];
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    const sig2 = screen.getByLabelText("24-week market price signal");
    expect(sig2.textContent).toContain("Sell Signal (+20% vs 4w avg)");
    expect(document.body.textContent).toContain("24w Avg: 250.00 cr");
    r2.unmount();
  });

  it("Wave MG: Jobs board ranks route-synergy contracts first, displays cr/t yield and hold-fit alerts, and summarizes stackable payout", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 80_000,
      cargoMaxKg: 100_000,
      cargoL: 32_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metals", label: "Metals", qty: 80, unit: "t", massKg: 80_000 },
      ],
    });
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.jobBoardLines = [
      "Jobs on this board (3):",
      "Haul: carry 10 water ice to Aitken Highport. Pays 300.00cr, bond 50.00cr.",
      "  4 IC days from acceptance; posted by Aitken Trade. Take it: +haul/accept 101",
      "Haul: carry 30 metal concentrate to Stickney Yards. Pays 1200.00cr, bond 200.00cr.",
      "  5 IC days from acceptance; posted by Phobos Dock. Take it: +haul/accept 102",
      "Haul: carry 15 structural alloy stock to Stickney Yards. Pays 900.00cr, bond 150.00cr.",
      "  5 IC days from acceptance; posted by Stickney Yard. Take it: +haul/accept 103",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));

    const synBar = screen.getByRole("status", { name: "route synergy jobs summary" });
    expect(synBar.textContent).toContain("Route Synergy · 2 contracts → Stickney Yards (+2100cr stackable)");

    const cardsSection = screen.getByLabelText("open job board cards");
    const cards = [...cardsSection.querySelectorAll(".action-card")];
    expect(cards.length).toBe(3);

    // Card 0: 15t to Stickney (synergy + fits hold + 60cr/t) sorts FIRST
    expect(cards[0]?.textContent).toContain("Route Synergy");
    expect(cards[0]?.textContent).toContain("60cr/t");
    expect(cards[0]?.textContent).toContain("Fits hold (15/20t free)");
    expect(cards[0]?.textContent).toContain("carry 15 structural alloy stock to Stickney Yards");

    // Card 1: 30t to Stickney (synergy + over hold +10t short) sorts SECOND
    expect(cards[1]?.textContent).toContain("Route Synergy");
    expect(cards[1]?.textContent).toContain("40cr/t");
    expect(cards[1]?.textContent).toContain("Over hold (+10t short)");

    // Card 2: 10t to Aitken Highport (non-synergy + 30cr/t) sorts LAST
    expect(cards[2]?.textContent).toContain("30cr/t");
    expect(cards[2]?.textContent).toContain("Fits hold (10/20t free)");
    expect(cards[2]?.textContent).not.toContain("Route Synergy");

    r.unmount();
  });

  it("Wave MH: Port Locker displays market valuation, per-lot resale hints, arrears alert with Check Debts CTA, and dual-pane commodity filter", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "inventory", {
      cargoKg: 15_000,
      cargoMaxKg: 100_000,
      cargoL: 6_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metal_ore", label: "Metal Ore", qty: 10, unit: "t", massKg: 10_000 },
        { good: "volatiles", label: "Volatiles", qty: 5, unit: "t", massKg: 5_000 },
      ],
    });
    app.tacsim.trade.stowage.vaultId = 401;
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.portName = "Ceres Freeport";
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 32,
      publishedIcSecs: 2_764_800,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 31_000,
            bestBidText: "310.00cr",
            bidQty: 120,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
        carbon_ore: [
          {
            venue: "ceres",
            portId: "ceres",
            portName: "Ceres Freeport",
            bestBidMinor: 6_500,
            bestBidText: "65.00cr",
            bidQty: 250,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: true,
          },
        ],
      },
    };
    app.tacsim.trade.locker = {
      open: true,
      venue: "ceres",
      vaultId: 501,
      massKg: 14_000,
      massLimitKg: 20_000,
      volumeL: 6_000,
      volumeLimitL: 40_000,
      rateMinor: 1_400,
      rateText: "14.00cr",
      arrearsMinor: 4_200,
      arrearsText: "42.00cr",
      items: [
        { good: "metals", label: "Metals", qty: 10, unit: "t", massKg: 10_000, volumeL: 4_000 },
        { good: "carbon_ore", label: "Carbon Ore", qty: 4, unit: "t", massKg: 4_000, volumeL: 2_000 },
      ],
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: /Port Locker/i }));

    // 1. Valuation banner shows total est. locker value (3,360.00 Cr), Best Sell (Stickney Yards), and Arrears Due (42.00cr) + Check Debts button
    const valBar = screen.getByRole("status", { name: "port locker valuation and arrears" });
    expect(valBar.textContent).toContain("Est. Locker Value: 3,360.00 Cr");
    expect(valBar.textContent).toContain("Best Sell: Stickney Yards");
    expect(valBar.textContent).toContain("Arrears Due: 42.00cr");
    await fireEvent.click(within(valBar).getByRole("button", { name: "Check Debts (+debts)" }));
    expect(onCmd).toHaveBeenCalledWith("+debts");

    // 2. Per-lot resale values appear in Port Locker list
    const lockerList = screen.getByLabelText("port locker transfer list");
    expect(lockerList.textContent).toContain("~3,100.00 Cr @ Stickney Yards");
    expect(lockerList.textContent).toContain("~260.00 Cr @ Ceres Freeport");

    // 3. Dual-pane commodity filter narrows both Ship Hold and Port Locker lists
    const filterInput = screen.getByLabelText("filter port locker and hold") as HTMLInputElement;
    await fireEvent.input(filterInput, { target: { value: "ore" } });
    const holdList = screen.getByLabelText("ship hold transfer list");
    expect(holdList.textContent).toContain("Metal Ore");
    expect(holdList.textContent).not.toContain("Volatiles");
    expect(lockerList.textContent).toContain("Carbon Ore");
    expect(lockerList.textContent).not.toContain("Metals");

    r.unmount();
  });

  it("Wave MJ: Personal Market Post Listing shows live book pricing assistant, hold lot quick-select, undercut/match presets, and submits +market/post", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 10_000,
      cargoMaxKg: 100_000,
      cargoL: 4_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metals", label: "Metals", qty: 10, unit: "t", massKg: 10_000 },
      ],
    });
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.asks = [
      {
        listingId: 501,
        side: "ask",
        goodId: "tacsim:metals",
        itemName: "Metals",
        vendorName: "House",
        venue: "ceres",
        quantity: 50,
        unit: "t",
        unitPriceMinor: 25_000,
        unitPriceText: "250.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.bids = [
      {
        listingId: 502,
        side: "bid",
        goodId: "tacsim:metals",
        itemName: "Metals",
        vendorName: "Buyer",
        venue: "ceres",
        quantity: 30,
        unit: "t",
        unitPriceMinor: 21_000,
        unitPriceText: "210.00cr",
        funded: true,
      },
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Post Listing" }));

    // 1. Click hold price-ref chip Metals (10t) -> seeds undercut price 247cr WITHOUT putting bare slug into target input (Review B-58)
    const assistant = screen.getByRole("status", { name: "personal listing pricing assistant" });
    await fireEvent.click(within(assistant).getByRole("button", { name: "Metals (10t)" }));

    expect(assistant.textContent).toContain("Best Ask 250.00 Cr");
    expect(assistant.textContent).toContain("Best Bid 210.00 Cr");
    expect(assistant.textContent).toContain("Undercuts best ask (-1%)");
    // Review B-79: Hold proceeds are net of 1% listing fee + 3% operator cut + 1% sink levy (95% of 2,470 = 2,346.50 Cr).
    expect(assistant.textContent).toContain("Hold 10t ≈ 2,346.50 Cr");

    // 2. Entering bare slug "metals" keeps Post Ask disabled & shows warning; valid 16-hex lot ID submits +market/post lot#... price=24700 days=7
    const postRow = screen.getByLabelText("post personal market listing");
    const targetInput = within(postRow).getByLabelText("listing lot or hull ref") as HTMLInputElement;
    const postBtn = within(postRow).getByRole("button", { name: "Post Ask" }) as HTMLButtonElement;
    expect(targetInput.value).not.toBe("metals");
    await fireEvent.input(targetInput, { target: { value: "metals" } });
    expect(postBtn.disabled).toBe(true);
    expect(screen.getByRole("alert", { name: "invalid personal post target" }).textContent).toContain("16-hex lot ID");

    await fireEvent.input(targetInput, { target: { value: "lot#0123456789abcdef" } });
    expect(postBtn.disabled).toBe(false);
    await fireEvent.click(postBtn);
    expect(onCmd).toHaveBeenCalledWith("+market/post lot#0123456789abcdef price=24700 days=7");

    // 3. Click Match Bid (210cr) -> Review B-79: recommends selling into bid to avoid 1% listing fee (never "Instant fill")
    await fireEvent.click(within(assistant).getByRole("button", { name: "Match Bid (210cr)" }));
    expect(assistant.textContent).not.toContain("Instant fill");
    expect(assistant.textContent).toContain("At/below best bid — sell into bid to avoid 1% listing fee");

    r.unmount();
  });

  it("Wave MK: Co-op Charter modal projects hold liquidation buyout closure with Plot CTA and lay-adjusted corridor runs remaining", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "coop", {
      cargoKg: 10_000,
      cargoMaxKg: 100_000,
      cargoL: 4_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.trade.hullId = "#990";
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.stowage.cargoLines = [
      {
        good: "metals",
        label: "Metals",
        qty: 10,
        unit: "t",
        massKg: 10_000,
        avgCostMinor: 20_000,
        totalCostMinor: 200_000,
        costSource: "purchased",
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 34,
      publishedIcSecs: 2_937_600,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "ceres",
            portId: "ceres",
            portName: "Ceres Freeport",
            bestAskMinor: 20_000,
            bestAskText: "200.00cr",
            askQty: 20,
            bestBidMinor: null,
            bestBidText: null,
            bidQty: 0,
            isCurrentPort: true,
          },
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 30_000,
            bestBidText: "300.00cr",
            bidQty: 20,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };
    app.tacsim.coopStatementLines = [
      "Statement: the Salt Moth (DR-01), First Captain program.",
      "  Terms: stake 20,000.00cr; 150‰ of trading margin; buyout 20,000.00cr.",
      "  Sales: 4; margin 5,000.00cr; Co-op share paid 750.00cr.",
      "  Cash: 18,000.00cr available; the buyout is 20,000.00cr.",
      "  Charter: in force.",
    ];

    // 1. Loaded hold closes buyout (+850cr surplus) and exposes 1-click Plot Stickney Yards CTA
    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    const bar1 = screen.getByRole("status", { name: "coop charter buyout forecast" });
    expect(bar1.textContent).toContain("Hold cargo closes buyout!");
    expect(bar1.textContent).toContain("Stickney Yards (~2850cr net after 15% lay) leaves +850cr surplus");
    await fireEvent.click(within(bar1).getByRole("button", { name: "Plot Stickney Yards" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/plan stickney");
    r1.unmount();

    // 2. Empty hold estimates lay-adjusted corridor runs (~2 runs at ~1700cr/run net)
    app.tacsim.trade.stowage.cargoKg = 0;
    app.tacsim.trade.stowage.cargoLines = [];
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    const bar2 = screen.getByRole("status", { name: "coop charter buyout forecast" });
    expect(bar2.textContent).toContain("~2 runs to buyout on Metals (Ceres Freeport → Stickney Yards) (~1700cr/run net after 15% lay)");
    r2.unmount();
  });

  it("Wave ML: Filed Sailing Plan shows multi-leg P/L forecast and guarded 1-click Queue Top Loop from Daily Bulletins", async () => {
    featureSwitches.tradeLoops = true;
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "sailing", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.trade.hullId = "#995";
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 35,
      publishedIcSecs: 3_024_000,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "ceres",
            portId: "ceres",
            portName: "Ceres Freeport",
            bestAskMinor: 20_000,
            bestAskText: "200.00cr",
            askQty: 25,
            bestBidMinor: null,
            bestBidText: null,
            bidQty: 0,
            isCurrentPort: true,
          },
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 30_000,
            bestBidText: "300.00cr",
            bidQty: 25,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };
    app.tacsim.sailingOrderLines = [
      "Sailing plan for Loop Freighter (rev 2, active):",
      "  1. buy metal concentrate, 20 t, not over 210.00cr/t — next",
      "  2. depart for Stickney Yards now — pending",
      "  3. sell metal concentrate, all, not under 280.00cr/t — pending",
    ];

    // 1. Shows Plan Forecast + clickable Queue Top Loop CTA emitting 3 legs + +ship/orders
    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    const pnlBar = screen.getByRole("status", { name: "filed sailing plan profit forecast" });
    expect(pnlBar.textContent).toContain("Plan Forecast: Buy ~4000cr → Sell ~6000cr (Est. +2000cr net across 3 legs)");

    const legBuilder = screen.getByLabelText("sailing order leg builder");
    const loopBtn = within(legBuilder).getByRole("button", {
      name: /Queue Top Loop: 25t Metals → Stickney Yards \(\+2500cr\)/i,
    }) as HTMLButtonElement;
    expect(loopBtn.disabled).toBe(false);
    await fireEvent.click(loopBtn);
    fileEachOrder(app);
    const cmds = onCmd.mock.calls.map((c) => String(c[0]));
    expect(cmds.some((c) => c.startsWith("+ship/order buy metals 25"))).toBe(true);
    expect(cmds).toContain("+ship/order depart stickney");
    expect(cmds.some((c) => c.startsWith("+ship/order sell metals all"))).toBe(true);
    expect(cmds).toContain("+ship/orders");
    r1.unmount();

    // 2. Wrecked hull disables Queue Top Loop button
    (app.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 0 };
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    const legBuilder2 = screen.getByLabelText("sailing order leg builder");
    const wreckedBtn = within(legBuilder2).getByRole("button", { name: "Hull Wrecked" }) as HTMLButtonElement;
    expect(wreckedBtn.disabled).toBe(true);
    r2.unmount();
  });

  it("Wave MO: Exchange Sell Cargo strip shows bulk multi-lot liquidation, realized net P/L, Hold-Back alert, and guarded 2-click Sell All", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 30_000,
      cargoMaxKg: 100_000,
      cargoL: 30_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "strategic_ore", label: "Strategic Ore", qty: 10, movableQty: 10, unit: "t", massKg: 10_000, costSource: "mined" } as unknown as { good: string; label: string; qty: number; unit: string; massKg: number },
        { good: "metals", label: "Metal Concentrate", qty: 20, movableQty: 20, unit: "t", massKg: 20_000, avgCostMinor: 20_000, totalCostMinor: 400_000 } as unknown as { good: string; label: string; qty: number; unit: string; massKg: number },
      ],
    });
    app.tacsim.goodsById = buildFallbackGoodsTable();
    Object.assign(app.tacsim.trade, { venueId: "ceres", hullDocked: true, hullPort: "ceres_port" });
    app.tacsim.trade.creditsMinor = 100_000;
    app.tacsim.trade.bids = [
      {
        listingId: 801,
        side: "bid",
        goodId: "strategic_ore",
        itemName: "Strategic Ore",
        vendorName: "Freeport Ore Desk",
        venue: "ceres",
        quantity: 50,
        unit: "t",
        unitPriceMinor: 60_000,
        unitPriceText: "600.00cr",
        funded: true,
      },
      {
        listingId: 802,
        side: "bid",
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Ceres Foundry",
        venue: "ceres",
        quantity: 50,
        unit: "t",
        unitPriceMinor: 30_000,
        unitPriceText: "300.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 38,
      publishedIcSecs: 3_283_200,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        strategic_ore: [
          { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 60_000, bestBidText: "600.00cr", bidQty: 50, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: true },
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 85_000, bestBidText: "850.00cr", bidQty: 200, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
        metals: [
          { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 30_000, bestBidText: "300.00cr", bidQty: 50, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: true },
        ],
      },
    };

    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    const sellBanner = screen.getByRole("status", { name: "sell cargo payday" });

    // 1. Shows Est. Net +8000cr, All 2 lots: +12000cr, and Hold Back alert for Strategic Ore (+2500cr more at Stickney Yards)
    expect(sellBanner.textContent).toContain("Est. Net +8000cr");
    expect(sellBanner.textContent).toContain("All 2 lots: +12000cr");
    expect(sellBanner.textContent).toContain("Hold Back: Strategic Ore pays +2500cr more at Stickney Yards");

    // 2. 2-click armed Sell All: 1st click arms without sending commands, 2nd click sends both +market/sell commands
    const sellAllBtn = sellBanner.querySelector("button.sell-all-lots-btn") as HTMLButtonElement;
    expect(sellAllBtn).toBeTruthy();
    expect(sellAllBtn.disabled).toBe(false);
    expect(sellAllBtn.textContent).toContain("Sell All 2 Lots (+12000cr)");

    await fireEvent.click(sellAllBtn);
    expect(onCmd).not.toHaveBeenCalled();
    expect(sellAllBtn.textContent).toContain("Confirm Sell All (2)");

    await fireEvent.click(sellAllBtn);
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(onCmd).toHaveBeenCalledWith("+market/sell 801=all");
    app.tacsim.notifyBatchReceipt();
    expect(onCmd).toHaveBeenCalledWith("+market/sell 802=all");
    r1.unmount();

    // 3. Wrecked hull disables Sell All button
    (app.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 0 };
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    const wreckedBanner = screen.getByRole("status", { name: "sell cargo payday" });
    const wreckedBtn = wreckedBanner.querySelector("button.sell-all-lots-btn") as HTMLButtonElement;
    expect(wreckedBtn.disabled).toBe(true);
    expect(wreckedBtn.textContent).toContain("Hull Wrecked");
    r2.unmount();
  });

  it("Wave MP: Multi-Port Bulletin Spread Matrix finds two-leg Round-Trip Trade Loops (A -> B -> A) and queues both legs", async () => {
    // Trade loops ship switched off (53a B-002); this keeps the finder working for unit CL.7.
    featureSwitches.tradeLoops = true;
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 60_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 40,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.goodsById = buildFallbackGoodsTable();
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.creditsMinor = 500_000;
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 39,
      publishedIcSecs: 3_369_600,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestAskMinor: 20_000, bestAskText: "200.00cr", askQty: 25, bestBidMinor: null, bestBidText: null, bidQty: 0, isCurrentPort: true },
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 30_000, bestBidText: "300.00cr", bidQty: 25, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
        industrial_parts: [
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestAskMinor: 40_000, bestAskText: "400.00cr", askQty: 20, bestBidMinor: null, bestBidText: null, bidQty: 0, isCurrentPort: false },
          { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 55_000, bestBidText: "550.00cr", bidQty: 20, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: true },
        ],
      },
    };

    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    // Open Spreads view
    const spreadsTabBtn = screen.getByRole("button", { name: /Spreads \(2\)/i });
    await fireEvent.click(spreadsTabBtn);

    // 1. Shows Round-Trip Loop: Ceres Freeport → Stickney Yards → Ceres Freeport (Out +2500cr, Back +3000cr, Combined +5500cr)
    const rtBar = screen.getByRole("status", { name: "best round-trip trade loop" });
    expect(rtBar.textContent).toContain("Ceres Freeport → Stickney Yards → Ceres Freeport");
    expect(rtBar.textContent).toContain("Out: 25t metal concentrate (+2500cr)");
    expect(rtBar.textContent).toContain("Back: 20t yard fittings, crated (+3000cr)");
    expect(rtBar.textContent).toContain("Combined: +5500cr");

    // 2. Two-click confirm on Queue Round-Trip (+5500cr): first click arms, second click emits all 6 legs + +ship/orders and opens Sailing modal
    const qBtn = within(rtBar).getByRole("button", { name: /Queue Round-Trip \(\+5500cr\)/i }) as HTMLButtonElement;
    expect(qBtn.disabled).toBe(false);
    await fireEvent.click(qBtn);
    expect(onCmd).not.toHaveBeenCalled();
    const confirmRtBtn = within(rtBar).getByRole("button", { name: /Confirm Round-Trip \(\+5500cr\)/i }) as HTMLButtonElement;
    await fireEvent.click(confirmRtBtn);
    fileEachOrder(app);
    const cmds = onCmd.mock.calls.map((c) => String(c[0]));
    expect(cmds.some((c) => c.startsWith("+ship/order buy metals 25"))).toBe(true);
    expect(cmds).toContain("+ship/order depart stickney");
    expect(cmds.some((c) => c.startsWith("+ship/order sell metals all"))).toBe(true);
    expect(cmds.some((c) => c.startsWith("+ship/order buy industrial_parts 20"))).toBe(true);
    expect(cmds).toContain("+ship/order depart ceres");
    expect(cmds.some((c) => c.startsWith("+ship/order sell industrial_parts all"))).toBe(true);
    expect(cmds).toContain("+ship/orders");
    expect(app.tacsim.activeModal).toBe("sailing");
    r1.unmount();

    // 3. Wrecked hull disables Queue Round-Trip button
    app.tacsim.activeModal = "trade";
    (app.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 0 };
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: /Spreads \(2\)/i }));
    const wreckedRtBar = screen.getByRole("status", { name: "best round-trip trade loop" });
    const wreckedBtn = wreckedRtBar.querySelector("button.rtl-queue-btn") as HTMLButtonElement;
    expect(wreckedBtn.disabled).toBe(true);
    expect(wreckedBtn.textContent).toContain("Hull Wrecked");
    r2.unmount();
  });

  it("Wave MV: Sailing Plan shows Destination Top Bids, Best Backhaul to origin, and guarded Queue Backhaul CTA", async () => {
    featureSwitches.tradeLoops = true;
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "sailing");
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.trade = {
      ...app.tacsim.trade,
      venueId: "ceres",
      marketBulletins: {
        publishedIcDay: 45,
        publishedIcSecs: 3_888_000,
        ageIcHours: 1,
        cadence: "daily",
        byGood: {
          strategic_ore: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 82_000, bestBidText: "820.00cr", bidQty: 100, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
          ],
          industrial_parts: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: null, bestBidText: null, bidQty: 0, bestAskMinor: 20_000, bestAskText: "200.00cr", askQty: 120, isCurrentPort: false },
            { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 32_000, bestBidText: "320.00cr", bidQty: 120, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: true },
          ],
        },
      },
    };

    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    const bhBar = screen.getByRole("status", { name: "destination market and backhaul brief" });
    expect(bhBar.textContent).toContain("Top Bids (Stickney Yards):");
    expect(bhBar.textContent).toContain("820cr");
    expect(bhBar.textContent).toContain("industrial parts @ 200cr → Ceres Freeport @ 320cr (+120cr/t · +60% · Est. +12000cr for 100t)");

    const qBtn = within(bhBar).getByRole("button", { name: "Queue Backhaul (+12000cr)" }) as HTMLButtonElement;
    expect(qBtn.disabled).toBe(false);
    await fireEvent.click(qBtn);
    expect(onCmd).not.toHaveBeenCalled();
    const confirmBhBtn = within(bhBar).getByRole("button", { name: "Confirm Depart + Backhaul (+12000cr)" }) as HTMLButtonElement;
    await fireEvent.click(confirmBhBtn);
    fileEachOrder(app);
    const cmds = onCmd.mock.calls.map((c) => String(c[0]));
    expect(cmds[0]).toBe("+ship/order depart stickney");
    expect(cmds[1]?.startsWith("+ship/order buy industrial_parts 100")).toBe(true);
    expect(cmds[2]).toBe("+ship/order depart ceres");
    expect(cmds[3]?.startsWith("+ship/order sell industrial_parts all")).toBe(true);
    expect(cmds).toContain("+ship/orders");
    r1.unmount();

    // Wrecked hull disables Queue Backhaul while keeping Wave JW's singular Hull Wrecked button intact
    (app.tacsim as unknown as { spaceFire?: { hullPct: number } }).spaceFire = { hullPct: 0 };
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    const wreckedBar = screen.getByRole("status", { name: "destination market and backhaul brief" });
    const wreckedBtn = within(wreckedBar).getByRole("button", { name: "Queue Backhaul (+12000cr)" }) as HTMLButtonElement;
    expect(wreckedBtn.disabled).toBe(true);
    r2.unmount();
  });

  it("Wave MX: Inventory Inspector shows Ore Refining value-add advisor, Open Works jump, and Sell Here filter", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "inventory", {
      cargoKg: 30_000,
      cargoMaxKg: 100_000,
      cargoL: 12_200,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 40,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metal_ore", label: "Metal Ore", qty: 20, unit: "t", massKg: 20_000, volumeL: 8400, stowage: "stow.ore" },
        { good: "strategic_ore", label: "Strategic Ore", qty: 10, unit: "t", massKg: 10_000, volumeL: 3800, stowage: "stow.ore" },
      ] as unknown as Array<{ good: string; label: string; qty: number; unit: string; massKg: number }>,
    });
    app.tacsim.selectedInventoryGood = "metal_ore";
    app.tacsim.trade = {
      ...app.tacsim.trade,
      venueId: "ceres",
      bids: [
        {
          listingId: 701,
          side: "bid",
          venue: "ceres",
          goodId: "metal_ore",
          itemName: "Metal Ore",
          vendorName: "Ceres Works",
          quantity: 200,
          unit: "t",
          unitPriceMinor: 7_000,
          unitPriceText: "70.00cr",
          funded: true,
        },
      ],
      marketBulletins: {
        publishedIcDay: 46,
        publishedIcSecs: 3_974_400,
        ageIcHours: 1,
        cadence: "daily",
        byGood: {
          metal_ore: [
            { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 7_000, bestBidText: "70.00cr", bidQty: 240, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: true },
          ],
          metals: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 26_000, bestBidText: "260.00cr", bidQty: 150, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
          ],
          strategic_ore: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 82_000, bestBidText: "820.00cr", bidQty: 100, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
          ],
        },
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });

    // 1. 20t metal_ore -> 8t Metals at exact recipes-v2.json 10:4 ratio (~2080cr @ Stickney Yards vs ~1400cr raw -> +680cr value-add)
    const refBar = screen.getByRole("status", { name: "ore refining value-add advisor" });
    expect(refBar.textContent).toContain("Refining (10:4)");
    expect(refBar.textContent).toContain("20t → 8t Metals (~2080cr @ Stickney Yards vs ~1400cr raw)");
    expect(refBar.textContent).toContain("+680cr before works fee");

    // 2. Sell Here (1) chip filters stowed list down to Metal Ore only
    const sellHereBtn = screen.getByRole("button", { name: "Sell Here (1)" });
    await fireEvent.click(sellHereBtn);
    const listPane = screen.getByLabelText("stowed inventory list");
    expect(listPane.textContent).toContain("Metal Ore");
    expect(listPane.textContent).not.toContain("Strategic Ore");

    // 3. Clicking Open Works (+680cr) jumps to Trade modal Works sub-view and emits +works
    const worksBtn = within(refBar).getByRole("button", { name: "Open Works" });
    await fireEvent.click(worksBtn);
    expect(app.tacsim.activeModal).toBe("trade");
    expect(onCmd).toHaveBeenCalledWith("+works");
    r.unmount();
  });

  it("Wave NB: Port Works displays multi-batch hold capacity, total value-add, and 1-click Quote Nx / Book Nx controls", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 50_000,
      cargoMaxKg: 100_000,
      cargoL: 25_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metal_ore", label: "Metal Ore", qty: 50, unit: "t", massKg: 50_000 },
      ],
    });
    app.tacsim.trade.asks = [
      {
        listingId: 901,
        side: "ask",
        goodId: "metal_ore",
        itemName: "Metal Ore",
        vendorName: "Ceres Market",
        venue: "ceres",
        quantity: 100,
        unit: "t",
        unitPriceMinor: 7_000,
        unitPriceText: "70.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 48,
      publishedIcSecs: 4_147_200,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 31_000, bestBidText: "310.00cr", bidQty: 200, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));

    // 1. 50t metal_ore fits 5x Mill Metals batches (10t -> 4t each; +540cr/batch -> +2,700.00 Cr total)
    const metalsMargin = screen.getByLabelText("refining margin for metals");
    expect(metalsMargin.textContent).toContain("Hold fits 5x (+2,700.00 Cr total before works fee)");

    // 2. Quote 5x & Book 5x buttons emit +works/quote metals 5 and +works/order metals 5
    await fireEvent.click(screen.getByRole("button", { name: "Quote 5 batches of Metal ore milling" }));
    expect(onCmd).toHaveBeenCalledWith("+works/quote metals 5");

    await fireEvent.click(screen.getByRole("button", { name: "Book max 5 batches of Metal ore milling" }));
    expect(onCmd).toHaveBeenCalledWith("+works/order metals 5");
    r.unmount();
  });

  it("Wave NE: Port Locker displays 7-day rent burn and capacity-aware bulk Stow All / Load All controls guarded on charter lock", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "inventory", {
      cargoKg: 16_000,
      cargoMaxKg: 100_000,
      cargoL: 4_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metal_ore", label: "Metal Ore", qty: 10, movableQty: 10, unit: "t", massKg: 10_000 },
        { good: "carbon_ore", label: "Carbon Ore", qty: 6, movableQty: 6, unit: "t", massKg: 6_000 },
      ],
    });
    app.tacsim.trade.stowage.vaultId = 401;
    app.tacsim.trade.stowage.charterLocked = false;
    app.tacsim.trade.locker = {
      open: true,
      venue: "ceres",
      vaultId: 502,
      massKg: 8_000,
      massLimitKg: 20_000,
      volumeL: 4_000,
      volumeLimitL: 40_000,
      rateMinor: 800,
      rateText: "8.00cr",
      arrearsMinor: 0,
      arrearsText: "0.00cr",
      items: [
        { good: "metals", label: "Metal Concentrate", qty: 5, movableQty: 5, unit: "t", massKg: 5_000, volumeL: 1_500 },
        { good: "volatiles", label: "Volatiles", qty: 3, movableQty: 3, unit: "t", massKg: 3_000, volumeL: 2_500 },
      ],
    };

    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: /Port Locker/i }));

    // 1. 7-day rent burn pill (8.00cr/d * 7 = 56.00 Cr)
    const valBar = screen.getByRole("status", { name: "port locker valuation and arrears" });
    expect(valBar.textContent).toContain("7d Rent: ~56.00 Cr");

    // 2. Stow All fits 10t Metal Ore + 2t Carbon Ore into 12t remaining locker mass (Review B-86 receipt-paced)
    const stowAllBtn = screen.getByRole("button", { name: "Stow All (2 · 12t) →" }) as HTMLButtonElement;
    expect(stowAllBtn.disabled).toBe(false);
    await fireEvent.click(stowAllBtn);
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(onCmd).toHaveBeenCalledWith("@inv/move 401/metal_ore:10=502");
    app.tacsim.notifyBatchReceipt();
    expect(onCmd).toHaveBeenCalledWith("@inv/move 401/carbon_ore:2=502");
    app.tacsim.notifyBatchReceipt();

    // 3. Load All fits both locker lots (5t Metals + 3t Volatiles = 8t) into hold (receipt-paced)
    onCmd.mockClear();
    const loadAllBtn = screen.getByRole("button", { name: "← Load All (2 · 8t)" }) as HTMLButtonElement;
    expect(loadAllBtn.disabled).toBe(false);
    await fireEvent.click(loadAllBtn);
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(onCmd).toHaveBeenCalledWith("@inv/move 502/metals:5=401");
    app.tacsim.notifyBatchReceipt();
    expect(onCmd).toHaveBeenCalledWith("@inv/move 502/volatiles:3=401");
    app.tacsim.notifyBatchReceipt();
    r1.unmount();

    // 4. Charter-locked hold disables Stow All with Charter Locked label
    app.tacsim.trade.stowage.charterLocked = true;
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: /Port Locker/i }));
    const lockedBtn = screen.getByRole("button", { name: "Charter Locked" }) as HTMLButtonElement;
    expect(lockedBtn.disabled).toBe(true);
    r2.unmount();
  });

  it("Wave NF: Active Works orders offer 1-click Deliver from Hold (+works/deliver) and Collect All Ready batch collection", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 30_000,
      cargoMaxKg: 100_000,
      cargoL: 15_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metal_ore", label: "Metal Ore", qty: 30, movableQty: 30, unit: "t", massKg: 30_000 },
      ],
    });
    Object.assign(app.tacsim.trade, { venueId: "ceres", hullDocked: true, hullPort: "ceres_port" });
    app.tacsim.industryOrderLines = [
      "The works here: 3 slots, 1 free.",
      "  Order 14: metals x5, booked, short 50 metal_ore.",
      "  Order 15: carbon_feedstock x2, delivered, ready to collect.",
      "  Order 16: volatiles x1, delivered, ready to collect.",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));

    // 1. Order 14 needs 50 metal_ore and hold carries 30t -> Deliver 30/50 metal_ore emits +works/deliver 14=metal_ore 30
    const deliverBtn = screen.getByRole("button", { name: "Deliver 30/50 metal_ore" });
    await fireEvent.click(deliverBtn);
    expect(onCmd).toHaveBeenCalledWith("+works/deliver 14=metal_ore 30");

    // 2. Collect All Ready (2) paces +works/collect 15 then +works/collect 16 on server receipt (Review B-86)
    onCmd.mockClear();
    const collectAllBtn = screen.getByRole("button", { name: "Collect All Ready (2)" });
    await fireEvent.click(collectAllBtn);
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(onCmd).toHaveBeenCalledWith("+works/collect 15");
    app.tacsim.notifyBatchReceipt();
    expect(onCmd).toHaveBeenCalledWith("+works/collect 16");
    r.unmount();
  });

  it("Wave NG: 24-Week Price History surfaces Live Book vs 24w avg, hold valuation, best remote bid, and 1-click Buy/Sell jump to Exchange", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 12_000,
      cargoMaxKg: 100_000,
      cargoL: 6_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metals", label: "Refined Metals", qty: 12, unit: "t", massKg: 12_000 },
      ],
    });
    app.tacsim.trade.creditsMinor = 100_000;
    app.tacsim.trade.venueId = "ceres";
    (app.tacsim as { marketHistorySource?: unknown }).marketHistorySource = { goodId: "metals", venueId: "ceres" };
    app.tacsim.trade.asks = [
      {
        listingId: 701,
        side: "ask",
        goodId: "tacsim:metals",
        itemName: "Refined Metals",
        vendorName: "Ceres House",
        venue: "ceres",
        quantity: 30,
        unit: "t",
        unitPriceMinor: 9_000,
        unitPriceText: "90.00cr",
        funded: true,
      },
      {
        listingId: 703,
        side: "ask",
        goodId: "tacsim:volatiles",
        itemName: "Volatiles & Ice",
        vendorName: "Ceres House",
        venue: "ceres",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 4_000,
        unitPriceText: "40.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.bids = [
      {
        listingId: 702,
        side: "bid",
        goodId: "tacsim:metals",
        itemName: "Refined Metals",
        vendorName: "Ceres House",
        venue: "ceres",
        quantity: 25,
        unit: "t",
        unitPriceMinor: 8_500,
        unitPriceText: "85.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 34,
      publishedIcSecs: 2_937_600,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          {
            portId: "ceres",
            portName: "Ceres Freeport",
            venue: "ceres",
            bestAskMinor: 9_000,
            bestAskText: "90.00cr",
            askQty: 30,
            bestBidMinor: 8_500,
            bestBidText: "85.00cr",
            bidQty: 25,
            isCurrentPort: true,
          },
          {
            portId: "stickney",
            portName: "Stickney Yards",
            venue: "stickney",
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            bestBidMinor: 13_500,
            bestBidText: "135.00cr",
            bidQty: 80,
            isCurrentPort: false,
          },
        ],
      },
    };
    app.tacsim.marketHistoryLines = [
      "House prices of metals here, by IC week, newest first (2):",
      "  this IC week: ask 90.00cr, bid 85.00cr",
      "  last IC week: ask 110.00cr, bid 105.00cr",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    await fireEvent.click(screen.getByRole("button", { name: "Refined Metals" }));

    // 1. Live Exchange Book Context strip shows live ask/bid vs 24w avg, hold valuation, and best remote bid spread
    const strip = screen.getByRole("region", { name: "live exchange book context" });
    expect(strip.textContent).toContain("90.00 Cr");
    expect(strip.textContent).toContain("-10% vs 24w");
    expect(strip.textContent).toContain("afford 11");
    expect(strip.textContent).toContain("Hold: 12t");
    expect(strip.textContent).toContain("~1020cr here");
    expect(strip.textContent).toContain("135.00 Cr");
    expect(strip.textContent).toContain("Stickney Yards");
    expect(strip.textContent).toContain("+45cr/t");

    // 2. Clicking Buy on Exchange jumps straight to Exchange Book filtered to "metals" (filtering out Volatiles)
    await fireEvent.click(screen.getByRole("button", { name: "Buy on Exchange" }));
    expect(r.container.textContent).toContain("Refined Metals");
    expect(r.container.textContent).not.toContain("Volatiles & Ice");

    // 3. Returning to 24-Week History and clicking Sell Held (12t) jumps straight to Exchange Book filtered to held metals
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    await fireEvent.click(screen.getByRole("button", { name: "Sell Held (12t)" }));
    expect(r.container.textContent).toContain("Refined Metals");
    expect(r.container.textContent).not.toContain("Volatiles & Ice");
    r.unmount();
  });

  it("Wave NJ: My Market Desk audits personal listings vs live book (Top of Book / Undercut / Outbid) with 1-click Withdraw & Reprice and Withdraw All Undercut", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade");
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.asks = [
      {
        listingId: 42,
        side: "ask",
        goodId: "tacsim:metals",
        itemName: "Refined Metals",
        vendorName: "Me",
        venue: "ceres",
        quantity: 10,
        unit: "t",
        unitPriceMinor: 12_500,
        unitPriceText: "125.00cr",
        funded: true,
      },
      {
        listingId: 10,
        side: "ask",
        goodId: "tacsim:metals",
        itemName: "Refined Metals",
        vendorName: "Ceres House",
        venue: "ceres",
        quantity: 30,
        unit: "t",
        unitPriceMinor: 11_000,
        unitPriceText: "110.00cr",
        funded: true,
      },
      {
        listingId: 43,
        side: "ask",
        goodId: "tacsim:volatiles",
        itemName: "Volatiles",
        vendorName: "Me",
        venue: "ceres",
        quantity: 5,
        unit: "t",
        unitPriceMinor: 3_500,
        unitPriceText: "35.00cr",
        funded: true,
      },
      {
        listingId: 11,
        side: "ask",
        goodId: "tacsim:volatiles",
        itemName: "Volatiles",
        vendorName: "Ceres House",
        venue: "ceres",
        quantity: 40,
        unit: "t",
        unitPriceMinor: 4_000,
        unitPriceText: "40.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.bids = [
      {
        listingId: 44,
        side: "bid",
        goodId: "tacsim:metals",
        itemName: "Refined Metals",
        vendorName: "Me",
        venue: "ceres",
        quantity: 15,
        unit: "t",
        unitPriceMinor: 8_000,
        unitPriceText: "80.00cr",
        funded: true,
      },
      {
        listingId: 12,
        side: "bid",
        goodId: "tacsim:metals",
        itemName: "Refined Metals",
        vendorName: "Ceres House",
        venue: "ceres",
        quantity: 50,
        unit: "t",
        unitPriceMinor: 9_200,
        unitPriceText: "92.00cr",
        funded: true,
      },
    ];
    app.tacsim.personalMarketLines = [
      "Your listings:",
      "#42 Refined Metals — 10 × 125.00cr [ceres]",
      "#43 Volatiles — 5 × 35.00cr [ceres]",
      "#44 Refined Metals — wanted 15 × 80.00cr [ceres]",
      "You hold 3 of the 10 listings a seller may.",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    const desk = screen.getByLabelText("my listings and open quotes");

    // 1. Competitive audit pills render accurately for all three listings (excluding own listing IDs)
    expect(desk.textContent).toContain("Undercut (+15.00cr vs 110.00cr)");
    expect(desk.textContent).toContain("Top of Book (-5.00cr vs next)");
    expect(desk.textContent).toContain("Outbid (-12.00cr vs 92.00cr)");

    // 2. Review B-58: Destructive Withdraw & Reprice is removed; undercut ask displays non-destructive Target ~108cr hint instead
    expect(within(desk).queryByRole("button", { name: /Withdraw & Reprice/i })).toBeNull();
    expect(desk.textContent).toContain("Target ~108cr");

    // 3. Two-click confirm on Withdraw All Undercut (2) paces #42 then #44 on server receipt while sparing Top-of-Book #43 (Review B-86)
    onCmd.mockClear();
    const withdrawAllBtn = within(desk).getByRole("button", { name: "Withdraw All Undercut (2)" });
    await fireEvent.click(withdrawAllBtn);
    expect(onCmd).not.toHaveBeenCalled();
    const confirmWithdrawAllBtn = within(desk).getByRole("button", { name: "Confirm Withdraw All (2)" });
    await fireEvent.click(confirmWithdrawAllBtn);
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(onCmd).toHaveBeenCalledWith("+market/withdraw 42");
    app.tacsim.notifyBatchReceipt();
    expect(onCmd).toHaveBeenCalledWith("+market/withdraw 44");
    expect(onCmd).not.toHaveBeenCalledWith("+market/withdraw 43");
    r.unmount();
  });

  it("Wave NL: 24-Week History renders visual Public Market Depth order-book ladder with VWAP, cumulative qty, and cross-port venue selector", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade");
    (app.tacsim as unknown as { marketDepthLines: string[] }).marketDepthLines = [
      "tacsim:metals in stickney",
      "  last trade: 95.00cr   band: 88.00cr..112.00cr   volume (7 d): 14200.00cr",
      "  depth: 90.00cr×30  94.00cr×10  102.00cr×40",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    await fireEvent.click(screen.getByRole("button", { name: "Refined Metals" }));

    // 1. Visual Public Market Depth order-book ladder renders 7d tape, VWAP (96.50 Cr), and cumulative levels
    const ladder = screen.getByRole("region", { name: "public market depth ladder" });
    expect(ladder.textContent).toContain("Public Depth — metals @ stickney");
    expect(ladder.textContent).toContain("Last: 95.00cr");
    expect(ladder.textContent).toContain("7d Band: 88.00cr–112.00cr");
    expect(ladder.textContent).toContain("7d Vol: 14200.00cr");
    expect(ladder.textContent).toContain("Depth: 80 units · VWAP 96.50 Cr");
    expect(ladder.textContent).toContain("90.00cr");
    expect(ladder.textContent).toContain("×30");
    expect(ladder.textContent).toContain("cum 30");
    expect(ladder.textContent).toContain("cum 40");
    expect(ladder.textContent).toContain("cum 80");

    // 2. Selecting remote venue Stickney emits cross-port +market/depth tacsim:metals market=stickney
    onCmd.mockClear();
    const venueSelect = screen.getByLabelText("public depth venue") as HTMLSelectElement;
    await fireEvent.change(venueSelect, { target: { value: "stickney" } });
    expect(onCmd).toHaveBeenCalledWith("+market/depth tacsim:metals market=stickney");
    r.unmount();
  });

  it("Wave NM: Shipper Haul pre-flight readiness guards locker stock, offers 1-click Open Locker & Stow to Locker fixes, and previews 25% hauler bond & destination bid net", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 10_000,
      cargoMaxKg: 100_000,
      cargoL: 12_000,
      cargoMaxL: 120_000,
      propellantKg: 40_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 40,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "volatiles", label: "Volatiles", qty: 10, movableQty: 10, unit: "t", massKg: 10_000 },
      ],
    });
    app.tacsim.trade.stowage.vaultId = 101;
    app.tacsim.trade.stowage.charterLocked = false;
    app.tacsim.goodsById = new Map();
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.creditsMinor = 50_000;
    app.tacsim.selectedDestination = "luna";

    // 1. Unopened Port Locker -> blocks Post Haul and provides 1-click Open Locker (+locker/open)
    app.tacsim.trade.locker = {
      open: false,
      venue: "ceres",
      vaultId: null,
      massKg: 0,
      massLimitKg: 20_000,
      volumeL: 0,
      volumeLimitL: 40_000,
      rateMinor: 500,
      rateText: "5.00cr",
      arrearsMinor: 0,
      arrearsText: "0.00cr",
      items: [],
    };

    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const box1 = screen.getByRole("status", { name: "shipper haul readiness" });
    expect(box1.textContent).toContain("Haul Blocked");
    expect(box1.textContent).toContain("No Port Locker open here");
    const postBtn1 = screen.getByRole("button", { name: /Post Haul \(volatiles → luna\)/i }) as HTMLButtonElement;
    expect(postBtn1.disabled).toBe(true);
    await fireEvent.click(within(box1).getByRole("button", { name: "Open Locker" }));
    expect(onCmd).toHaveBeenCalledWith("+locker/open");
    r1.unmount();

    // 2. Open locker short on stock (4/10t) while hold carries 10t -> offers 1-click Stow 6t to Locker (@inv/move 101/volatiles:6=202)
    onCmd.mockClear();
    app.tacsim.trade.locker = {
      open: true,
      venue: "ceres",
      vaultId: 202,
      massKg: 4_000,
      massLimitKg: 20_000,
      volumeL: 4_000,
      volumeLimitL: 40_000,
      rateMinor: 500,
      rateText: "5.00cr",
      arrearsMinor: 0,
      arrearsText: "0.00cr",
      items: [
        { good: "volatiles", label: "Volatiles", qty: 4, movableQty: 4, unit: "t", massKg: 4_000, referenceMinor: 12_000 },
      ],
    };

    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const box2 = screen.getByRole("status", { name: "shipper haul readiness" });
    expect(box2.textContent).toContain("Haul Blocked");
    expect(box2.textContent).toContain("Locker has 4/10t volatiles");
    const stowBtn = within(box2).getByRole("button", { name: "Stow 6t to Locker" });
    await fireEvent.click(stowBtn);
    expect(onCmd).toHaveBeenCalledWith("@inv/move 101/volatiles:6=202");
    r2.unmount();

    // 3. Ready locker (12t) + Luna Freeport bulletin bid (180.00cr) -> enables Post Haul and previews 25% Hauler Bond & Net after fee
    onCmd.mockClear();
    app.tacsim.trade.locker = {
      open: true,
      venue: "ceres",
      vaultId: 202,
      massKg: 12_000,
      massLimitKg: 20_000,
      volumeL: 12_000,
      volumeLimitL: 40_000,
      rateMinor: 500,
      rateText: "5.00cr",
      arrearsMinor: 0,
      arrearsText: "0.00cr",
      items: [
        { good: "volatiles", label: "Volatiles", qty: 12, movableQty: 12, unit: "t", massKg: 12_000, referenceMinor: 12_000 },
      ],
    };
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 42,
      publishedIcSecs: 3_628_800,
      ageIcHours: 2,
      cadence: "daily",
      byGood: {
        volatiles: [
          {
            venue: "luna",
            portId: "luna",
            portName: "Luna Freeport",
            bestBidMinor: 18_000,
            bestBidText: "180.00cr",
            bidQty: 50,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };

    const r3 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const box3 = screen.getByRole("status", { name: "shipper haul readiness" });
    expect(box3.textContent).toContain("Haul Ready");
    expect(box3.textContent).toContain("Fee 250cr (25.0cr/t)");
    expect(box3.textContent).toContain("25% Bond ~300.00 Cr");
    expect(box3.textContent).toContain("Val ~1,200.00 Cr");
    expect(box3.textContent).toContain("Luna Freeport Bid ~1,800.00 Cr");
    expect(box3.textContent).toContain("Net +1,550.00 Cr");
    const postBtn3 = screen.getByRole("button", { name: /Post Haul \(volatiles → luna\)/i }) as HTMLButtonElement;
    expect(postBtn3.disabled).toBe(false);
    await fireEvent.click(postBtn3);
    expect(onCmd).toHaveBeenCalledWith("+haul/post 10 volatiles to=luna fee=250 go");
    r3.unmount();
  });

  it("Wave NO: Sailing Plan custom order leg builder previews hold mass/volume fit, credit affordability, destination margin, and offers 1-click Clamp", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "sailing", {
      cargoKg: 80_000,
      cargoMaxKg: 100_000,
      cargoL: 96_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 60,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "volatiles", label: "Volatiles", qty: 12, unit: "t", massKg: 12_000 },
      ],
    });
    (app.tacsim.trade.stowage.cargoLines[0] as { avgCostMinor?: number }).avgCostMinor = 10_000;
    app.tacsim.goodsById = buildFallbackGoodsTable();
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.creditsMinor = 300_000;
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.trade.asks = [
      {
        listingId: 501,
        side: "ask",
        goodId: "tacsim:metals",
        itemName: "Refined Metals",
        vendorName: "Ceres House",
        venue: "ceres",
        quantity: 50,
        unit: "t",
        unitPriceMinor: 20_000,
        unitPriceText: "200.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 44,
      publishedIcSecs: 3_801_600,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 28_000,
            bestBidText: "280.00cr",
            bidQty: 80,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
        volatiles: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 16_000,
            bestBidText: "160.00cr",
            bidQty: 60,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });

    // 1. Entering qty 25 for metals exceeds 20t hold AND 15t credit budget -> shows Leg Check + Short 2,000.00 Cr + Clamp to 15
    const qtyInput = screen.getByLabelText("order leg quantity") as HTMLInputElement;
    await fireEvent.input(qtyInput, { target: { value: "25" } });
    const strip = screen.getByRole("status", { name: "order leg budget and margin preview" });
    expect(strip.textContent).toContain("Leg Check");
    expect(strip.textContent).toContain("Over Hold");
    expect(strip.textContent).toContain("Short 2,000.00 Cr");
    expect(strip.textContent).toContain("Stickney Yards Bid 280.00 Cr (+80.00 Cr/t · Est +2,000.00 Cr)");

    // 2. Clicking Clamp to 15 adjusts draft to 15t -> flips to Leg Fit (Est +1,200.00 Cr) and Queue Leg emits +ship/order buy metals 15 short=partial
    await fireEvent.click(within(strip).getByRole("button", { name: "Clamp to 15" }));
    expect(qtyInput.value).toBe("15");
    expect(strip.textContent).toContain("Leg Fit");
    expect(strip.textContent).toContain("Est 3,000.00 Cr");
    expect(strip.textContent).toContain("Est +1,200.00 Cr");

    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Queue Leg" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/order buy metals 15 short=partial");

    // 3. Switching to Sell volatiles while qty is 15 exceeds 12t held -> shows Exceeds Hold + Clamp to 12; clamping shows Leg Fit + Net +720.00 Cr
    await fireEvent.click(screen.getByRole("button", { name: "Sell" }));
    const goodSel = screen.getByLabelText("order leg commodity") as HTMLSelectElement;
    await fireEvent.change(goodSel, { target: { value: "volatiles" } });
    expect(strip.textContent).toContain("Leg Check");
    expect(strip.textContent).toContain("Exceeds Hold (15/12t held)");
    await fireEvent.click(within(strip).getByRole("button", { name: "Clamp to 12" }));
    expect(strip.textContent).toContain("Leg Fit");
    expect(strip.textContent).toContain("Hold 12t (selling 12t)");
    expect(strip.textContent).toContain("Est 1,920.00 Cr @ Stickney Yards (Net +720.00 Cr)");
    r.unmount();
  });

  it("Wave NR: My Market Desk audits Open Buyer Quotes against credits, guards unaffordable quotes, and supports 2-click Accept All Open", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade");
    app.tacsim.trade.creditsMinor = 150_000;
    app.tacsim.personalMarketLines = [
      "#701 10 × 100.00cr = 1000.00cr — open (expires in 15m)",
      "#702 8 × 100.00cr = 800.00cr — open (expires in 12m)",
      "#703 5 × 50.00cr = 250.00cr — expired",
    ];

    // 1. Combined 1,800.00 Cr exceeds 1,500.00 Cr balance -> flags Short 300.00 Cr and disables Accept All Open
    const r1 = render(TacsimPortModals, { props: { app, onCmd } });
    const bar1 = screen.getByRole("status", { name: "open buyer quotes summary" });
    expect(bar1.textContent).toContain("Open Quotes (2): Total 1,800.00 Cr");
    expect(bar1.textContent).toContain("Short 300.00 Cr (1,500.00 Cr avail)");
    const disBtn = within(bar1).getByRole("button", { name: "Insufficient Credits" }) as HTMLButtonElement;
    expect(disBtn.disabled).toBe(true);
    r1.unmount();

    // 2. Balance 900.00 Cr -> Quote #701 (1,000.00 Cr) disables individually as Short Credits while Quote #702 (800.00 Cr) stays Affordable
    app.tacsim.trade.creditsMinor = 90_000;
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    const desk2 = screen.getByLabelText("my listings and open quotes");
    expect(desk2.textContent).toContain("Short 100.00 Cr");
    const shortBtn = within(desk2).getByRole("button", { name: "Short Credits" }) as HTMLButtonElement;
    expect(shortBtn.disabled).toBe(true);
    const okBtn = within(desk2).getByRole("button", { name: "Accept Quote" }) as HTMLButtonElement;
    expect(okBtn.disabled).toBe(false);
    r2.unmount();

    // 3. Balance 2,500.00 Cr -> All Affordable; 2-click armed Accept All Open arms on click 1 and sends both +market/accept commands on click 2
    onCmd.mockClear();
    app.tacsim.trade.creditsMinor = 250_000;
    const r3 = render(TacsimPortModals, { props: { app, onCmd } });
    const bar3 = screen.getByRole("status", { name: "open buyer quotes summary" });
    expect(bar3.textContent).toContain("All Affordable (2,500.00 Cr avail)");
    const batchBtn = within(bar3).getByRole("button", { name: "Accept All Open (2 · 1,800.00 Cr)" }) as HTMLButtonElement;
    expect(batchBtn.disabled).toBe(false);

    await fireEvent.click(batchBtn);
    expect(onCmd).not.toHaveBeenCalled();
    expect(batchBtn.textContent?.trim()).toBe("Confirm Accept All (2)");

    await fireEvent.click(batchBtn);
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(onCmd).toHaveBeenCalledWith("+market/accept #701");
    app.tacsim.notifyBatchReceipt();
    expect(onCmd).toHaveBeenCalledWith("+market/accept #702");
    r3.unmount();
  });

  it("Wave NS: Job Board audits hauler bond affordability & ROI, disables Over Hold / Short Bond accept buttons, and adds Takeable Only filter", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 80_000,
      cargoMaxKg: 100_000,
      cargoL: 96_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 60,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.creditsMinor = 30_000;
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.jobBoardLines = [
      "Haul: 15 t alloys to Stickney Yards. Pays 600.00cr, bond 200.00cr.",
      "  5 IC days from acceptance; posted by Yard A. Take it: +haul/accept 201",
      "Haul: 10 t metals to Stickney Yards. Pays 900.00cr, bond 500.00cr.",
      "  5 IC days from acceptance; posted by Yard B. Take it: +haul/accept 202",
      "Haul: 30 t volatiles to Stickney Yards. Pays 1200.00cr, bond 150.00cr.",
      "  5 IC days from acceptance; posted by Yard C. Take it: +haul/accept 203",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));

    const sec = screen.getByLabelText("open job board cards");
    const cards = [...sec.querySelectorAll(".action-card")];
    expect(cards.length).toBe(3);

    // 1. Card 0 (#201): fits hold (15/20t) + Bond OK (300% ROI) -> Takeable & enabled
    expect(cards[0]?.textContent).toContain("Bond OK (300% ROI)");
    const accept0 = within(cards[0] as HTMLElement).getByRole("button", { name: "Accept Haul" }) as HTMLButtonElement;
    expect(accept0.disabled).toBe(false);

    // 2. Short Bond (#202) and Over Hold (#203) disable Accept buttons cleanly while keeping Terms enabled
    const shortBondBtn = within(sec).getByRole("button", { name: "Short Bond" }) as HTMLButtonElement;
    expect(shortBondBtn.disabled).toBe(true);
    expect(sec.textContent).toContain("Short Bond (-200.00cr)");
    const overHoldBtn = within(sec).getByRole("button", { name: "Over Hold" }) as HTMLButtonElement;
    expect(overHoldBtn.disabled).toBe(true);

    // 3. Clicking Takeable Only (1/3) filters down to ONLY the 1 takeable contract (#201)
    const filterBtn = within(sec).getByRole("button", { name: "Takeable Only (1/3)" });
    await fireEvent.click(filterBtn);
    const filteredCards = [...sec.querySelectorAll(".action-card")];
    expect(filteredCards.length).toBe(1);
    expect(filteredCards[0]?.textContent).toContain("15 t alloys to Stickney Yards");
    r.unmount();
  });

  it("Wave NT: Sailing Plan preserves queue order, guards inflight reorder (+ship/order move), builds Await Rigs legs, enforces 16/16 cap & 2-click Clear Plan", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const onSilentCmd = vi.fn();
    const app = makeApp(quests, "sailing");
    app.tacsim.sailingOrderLines = [
      "The Slack Water's sailing plan (DR-02), revision 7: running.",
      "  5. buy 10t metals — at the counter, at Ceres Freeport",
      "  3. await every rig, at most 24 IC h — pending",
      "  4. depart stickney — pending",
      "Next due: order 5 at Ceres Freeport",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd, onSilentCmd } });
    const itinerary = screen.getByLabelText("filed sailing plan orders");

    // 1. Shows 3/16 capacity and preserves server execution order (#5, #3, #4)
    expect(itinerary.textContent).toContain("(3/16 legs)");
    const seqs = [...itinerary.querySelectorAll(".order-seq")].map((el) => el.textContent?.trim());
    expect(seqs).toEqual(["#5", "#3", "#4"]);

    // Inflight order #5 has NO move/skip/strike buttons; #3 cannot move up past inflight #5, CAN move down to pos 3
    expect(within(itinerary).queryByLabelText("Move order #5 up")).toBeNull();
    const up3 = within(itinerary).getByLabelText("Move order #3 up") as HTMLButtonElement;
    const down3 = within(itinerary).getByLabelText("Move order #3 down") as HTMLButtonElement;
    expect(up3.disabled).toBe(true);
    expect(down3.disabled).toBe(false);

    const up4 = within(itinerary).getByLabelText("Move order #4 up") as HTMLButtonElement;
    const down4 = within(itinerary).getByLabelText("Move order #4 down") as HTMLButtonElement;
    expect(up4.disabled).toBe(false);
    expect(down4.disabled).toBe(true);

    await fireEvent.click(up4);
    expect(onCmd).toHaveBeenCalledWith("+ship/order move 4=2");
    onCmd.mockClear();

    // 2. Await Rigs leg builder formats canonical +ship/order await tv <slot|all> [until=<N>h]
    const builder = screen.getByLabelText("sailing order leg builder");
    await fireEvent.click(within(builder).getByRole("button", { name: "Await Rigs" }));
    const rigSelect = within(builder).getByLabelText("await rig target") as HTMLSelectElement;
    await fireEvent.change(rigSelect, { target: { value: "2" } });
    const hoursInput = within(builder).getByLabelText("await rig max IC hours") as HTMLInputElement;
    await fireEvent.input(hoursInput, { target: { value: "24" } });
    await fireEvent.click(within(builder).getByRole("button", { name: "Queue Leg" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/order await tv 2 until=24h");
    onCmd.mockClear();

    // 3. 2-click Clear Plan safety guard
    await fireEvent.click(within(itinerary).getByRole("button", { name: "Clear Plan" }));
    expect(onCmd).not.toHaveBeenCalledWith("+ship/order clear");
    await fireEvent.click(within(itinerary).getByRole("button", { name: "Confirm Clear?" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/order clear");
    r.unmount();

    // 4. Full 16/16 queue disables Queue Leg and Auto-Refuel & Stores
    onCmd.mockClear();
    const fullApp = makeApp(quests, "sailing");
    fullApp.tacsim.sailingOrderLines = [
      "The Slack Water's sailing plan (DR-02), revision 9: running.",
      ...Array.from({ length: 16 }, (_, i) => `  ${i + 1}. stop — ${i === 0 ? "next" : "pending"}`),
    ];
    const r2 = render(TacsimPortModals, { props: { app: fullApp, onCmd, onSilentCmd } });
    const fullItin = screen.getByLabelText("filed sailing plan orders");
    expect(fullItin.textContent).toContain("(16/16 legs)");
    expect(fullItin.textContent).toContain("Queue Full");
    const fullQueueBtn = within(fullItin).getByRole("button", { name: "Queue Full (16/16)" }) as HTMLButtonElement;
    expect(fullQueueBtn.disabled).toBe(true);
    const refuelBtn = within(fullItin).getByRole("button", { name: "+ Auto-Refuel & Stores" }) as HTMLButtonElement;
    expect(refuelBtn.disabled).toBe(true);
    r2.unmount();
  });

  it("Wave NU: Active Works & Shipyard orders offer Deliver All Held, bill buy-in & credit shortfall audit, Past Half cancel lock, and 2-click Confirm Cancel", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 25_000,
      cargoMaxKg: 100_000,
      cargoL: 20_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metals", label: "Refined Metals", qty: 15, movableQty: 15, unit: "t", massKg: 15_000 },
        { good: "volatiles", label: "Volatiles", qty: 10, movableQty: 10, unit: "t", massKg: 10_000 },
      ],
    });
    app.tacsim.trade.creditsMinor = 250_000;
    app.tacsim.trade.asks = [
      { listingId: 901, side: "ask", goodId: "metals", itemName: "Refined Metals", vendorName: "Ceres House", venue: "ceres", quantity: 100, unit: "t", unitPriceMinor: 20_000, unitPriceText: "200.00cr", funded: true },
      { listingId: 902, side: "ask", goodId: "volatiles", itemName: "Volatiles", vendorName: "Occator", venue: "ceres", quantity: 100, unit: "t", unitPriceMinor: 10_000, unitPriceText: "100.00cr", funded: true },
    ];
    Object.assign(app.tacsim.trade, { venueId: "ceres", hullDocked: true, hullPort: "ceres_port" });
    app.tacsim.industryOrderLines = [
      "The works here: 3 slots, 0 free.",
      "  Order 21: fittings x1, booked, short 20 metals, 10 volatiles.",
      "  Order 22: metals x2, running, 6 of 10 work units.",
      "  Order 23: metals x2, running, 5 of 10 work units.",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));

    const sec = screen.getByLabelText("active industry orders");
    const cards = [...sec.querySelectorAll(".action-card")];
    expect(cards.length).toBe(3);

    // 1. Order #21: Deliver All Held (2) emits both +works/deliver lines; Bill ~5000.00cr & Hold saves ~4000.00cr; Short Bill disabled
    const card21 = cards[0] as HTMLElement;
    expect(card21.textContent).toContain("Bill ~5000.00cr");
    expect(card21.textContent).toContain("Hold saves ~4000.00cr");
    expect(card21.textContent).toContain("Short 1500.00cr");
    const shortBillBtn = within(card21).getByRole("button", { name: "Short Bill" }) as HTMLButtonElement;
    expect(shortBillBtn.disabled).toBe(true);

    onCmd.mockClear();
    const deliverAllBtn = within(card21).getByRole("button", { name: "Deliver All Held (2)" });
    await fireEvent.click(deliverAllBtn);
    // Review B-153: Multi-item works/yard delivery emits one atomic `=all` server verb.
    expect(onCmd).toHaveBeenCalledTimes(1);
    expect(onCmd).toHaveBeenCalledWith("+works/deliver 21=all");
    onCmd.mockClear();

    // 2. Order #22 (6/10 -> 12 > 10): Cancel is locked as Past Half; Order #23 (5/10 -> 10 <= 10) remains cancelable
    const card22 = cards[1] as HTMLElement;
    expect(card22.textContent).toContain("Past 50% (Cancel Locked)");
    const pastHalfBtn = within(card22).getByRole("button", { name: "Past Half" }) as HTMLButtonElement;
    expect(pastHalfBtn.disabled).toBe(true);

    const card23 = cards[2] as HTMLElement;
    const cancel23 = within(card23).getByRole("button", { name: "Cancel" }) as HTMLButtonElement;
    expect(cancel23.disabled).toBe(false);

    // 3. 2-click Confirm Cancel forfeit guard on Order #21
    await fireEvent.click(within(card21).getByRole("button", { name: "Cancel" }));
    expect(onCmd).not.toHaveBeenCalledWith("+works/cancel 21");
    await fireEvent.click(within(card21).getByRole("button", { name: "Confirm Cancel?" }));
    expect(onCmd).toHaveBeenCalledWith("+works/cancel 21");
    r.unmount();
  });

  it("Review LQ-NR PR 1: server-authentic B-58 notice, B-63 bid_qty cap, B-64 remote round-trip guard, B-65 real order rows, and B-66 unit-mass hauls", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();

    // 1. B-58: Server +market/post usage error surfaces in My Market Desk
    const app1 = makeApp(quests, "trade");
    app1.tacsim.personalMarketLines = [
      "Usage: +market/post <lot|#object> price=<minor> [days=<N>] [to=<who>]",
    ];
    const r1 = render(TacsimPortModals, { props: { app: app1, onCmd } });
    const notice = screen.getByRole("alert", { name: "personal market server notice" });
    expect(notice.textContent).toContain("Usage: +market/post");
    r1.unmount();

    // 2. B-64: Round-trip loop starting at another port disables Queue Round-Trip button
    featureSwitches.tradeLoops = true;
    const app2 = makeApp(quests, "trade");
    app2.tacsim.trade = {
      ...app2.tacsim.trade,
      venueId: "ceres",
      hullId: "#911",
      marketBulletins: {
        publishedIcDay: 45,
        publishedIcSecs: 3_888_000,
        ageIcHours: 1,
        cadence: "daily",
        byGood: {
          metals: [
            { venue: "luna", portId: "luna", portName: "Aitken Highport", bestAskMinor: 10_000, bestAskText: "100.00cr", askQty: 30, bestBidMinor: null, bestBidText: null, bidQty: 0, isCurrentPort: false },
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestAskMinor: null, bestAskText: null, askQty: 0, bestBidMinor: 25_000, bestBidText: "250.00cr", bidQty: 30, isCurrentPort: false },
          ],
          industrial_parts: [
            { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestAskMinor: 20_000, bestAskText: "200.00cr", askQty: 20, bestBidMinor: null, bestBidText: null, bidQty: 0, isCurrentPort: false },
            { venue: "luna", portId: "luna", portName: "Aitken Highport", bestAskMinor: null, bestAskText: null, askQty: 0, bestBidMinor: 38_000, bestBidText: "380.00cr", bidQty: 20, isCurrentPort: false },
          ],
        },
      },
    };
    const r2 = render(TacsimPortModals, { props: { app: app2, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: /Spreads \(2\)/i }));
    const remoteRtBar = screen.getByRole("status", { name: "best round-trip trade loop" });
    const remoteRtBtn = remoteRtBar.querySelector("button.rtl-queue-btn") as HTMLButtonElement;
    expect(remoteRtBtn.disabled).toBe(true);
    expect(remoteRtBtn.textContent).toContain("Starts at");
    r2.unmount();

    // 3. B-66 / B-176: Real server haul subject with unit-counted bulk ammo (2000 * 1kg = 2t) to Voltaire Anchorage (deimos),
    //    while 500 voyage provisions accurately trips the 120d provisions locker cap (90d free -> Over locker).
    const app3 = makeApp(quests, "trade", {
      cargoKg: 95_000,
      cargoMaxKg: 100_000,
      cargoL: 20_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app3.tacsim.selectedDestination = "deimos";
    app3.tacsim.jobBoardLines = [
      "Jobs on this board (2):",
      "Haul: carry 2000 30 mm AP rounds to Voltaire Anchorage (duty 5%). Pays 1,200.00cr, bond 400.00cr.",
      "  3 IC days from acceptance; posted by Station. Take it: +haul/accept 88",
      "Haul: carry 500 voyage provisions to Voltaire Anchorage (duty 5%). Pays 1,200.00cr, bond 400.00cr.",
      "  3 IC days from acceptance; posted by Station. Take it: +haul/accept 89",
    ];
    const r3 = render(TacsimPortModals, { props: { app: app3, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const synBar3 = screen.getByRole("status", { name: "route synergy jobs summary" });
    expect(synBar3.textContent).toContain("Voltaire Anchorage");
    const cards3 = [...screen.getByLabelText("open job board cards").querySelectorAll(".action-card")];
    expect(cards3[0]?.textContent).toContain("600cr/t");
    expect(cards3[0]?.textContent).toContain("Fits hold (2/5t free)");
    expect(cards3[1]?.textContent).toContain("Over locker (+410d short)");
    r3.unmount();
  });

  it("Review B-84 & B-140: depth selector lists only shipped commercial venues, 0 credits flags open quotes short, and empty haul draft disables Post Haul", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();

    // 1. B-84: Depth venue dropdown lists the 6 shipped commercial venues (no vesta/pallas/hygiea/europa)
    const app1 = makeApp(quests, "trade");
    const r1 = render(TacsimPortModals, { props: { app: app1, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    const venueSel = screen.getByLabelText("public depth venue") as HTMLSelectElement;
    const venueCodes = [...venueSel.options].map((o) => o.value);
    expect(venueCodes).toEqual(["", "ceres", "stickney", "luna", "deimos", "isidis", "titan"]);
    r1.unmount();

    // 2. B-140: 0 credits treats open quotes as short (not unknown/affordable)
    const app2 = makeApp(quests, "trade");
    app2.tacsim.trade.creditsMinor = 0;
    app2.tacsim.trade.creditsText = "0.00cr";
    app2.tacsim.personalMarketLines = [
      "#801 5 × 100.00cr = 500.00cr — open (expires in 15m)",
      "#802 5 × 100.00cr = 500.00cr — open (expires in 12m)",
    ];
    const r2 = render(TacsimPortModals, { props: { app: app2, onCmd } });
    const bar2 = screen.getByRole("status", { name: "open buyer quotes summary" });
    expect(bar2.textContent).toContain("Short 1,000.00 Cr (0.00 Cr avail)");
    const shortBatchBtn = within(bar2).getByRole("button", { name: "Insufficient Credits" }) as HTMLButtonElement;
    expect(shortBatchBtn.disabled).toBe(true);
    r2.unmount();

    // 3. B-140: Empty/zero haul qty closes the Haul Post gate
    const app3 = makeApp(quests, "trade");
    const r3 = render(TacsimPortModals, { props: { app: app3, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const qtyInput = screen.getByLabelText("haul quantity tonnes") as HTMLInputElement;
    await fireEvent.input(qtyInput, { target: { value: "0" } });
    const postHaulBtn = screen.getByRole("button", { name: /Post Haul/i }) as HTMLButtonElement;
    expect(postHaulBtn.disabled).toBe(true);
    r3.unmount();
  });

  it("Review PR 3 / T-22: UI enforces 0cr bond block, Need Hull exclusion, mixed 16-order sailing queue, Clear Plan disarm, and AwaitingDelivery 100% cancel lock", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();

    // 1. B-157 + B-175: 0cr known balance blocks bonded haul & missing hull excludes Escort from Takeable Only
    const app1 = makeApp(quests, "trade");
    (app1.tacsim as unknown as { activeHullRef: string }).activeHullRef = "";
    app1.tacsim.trade.creditsMinor = 0;
    app1.tacsim.trade.creditsText = "0.00cr";
    app1.tacsim.trade.hasCreditBalance = true;
    app1.tacsim.jobBoardLines = [
      "Haul: carry 5 metal concentrate to Stickney Yards. Pays 500.00cr, bond 100.00cr.",
      "  3 IC days; posted by Yard. Take it: +haul/accept 401",
      "Escort: escort Slack Water to Stickney Yards. Pays 900.00cr.",
      "  3 IC days; posted by Capt. Take it: +escort/accept 402 with=<hull>",
    ];
    const r1 = render(TacsimPortModals, { props: { app: app1, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    const sec1 = screen.getByLabelText("open job board cards");
    expect(within(sec1).getByRole("button", { name: "Takeable Only (0/2)" })).toBeTruthy();
    expect((within(sec1).getByRole("button", { name: "Short Bond" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(sec1).getByRole("button", { name: "Need Hull" }) as HTMLButtonElement).disabled).toBe(true);
    r1.unmount();

    // 2. B-159 + B-181: 16 sailing rows with 12 done + 4 pending leaves 12 free slots, and mutating disarms Clear Plan
    const app2 = makeApp(quests, "sailing");
    app2.tacsim.sailingOrderLines = [
      "The Slack Water's sailing plan (DR-02), revision 15: running.",
      ...Array.from({ length: 12 }, (_, i) => `  ${i + 1}. stop — done`),
      ...Array.from({ length: 4 }, (_, i) => `  ${i + 13}. stop — ${i === 0 ? "next" : "pending"}`),
    ];
    const r2 = render(TacsimPortModals, { props: { app: app2, onCmd } });
    const itin2 = screen.getByLabelText("filed sailing plan orders");
    expect(itin2.textContent).toContain("(4/16 legs · 12 done)");
    const queueLegBtn2 = within(itin2).getByRole("button", { name: "Queue Leg" }) as HTMLButtonElement;
    expect(queueLegBtn2.disabled).toBe(false);
    // Arm Clear Plan, then click Pause Plan -> Clear Plan must disarm back to "Clear Plan"
    await fireEvent.click(within(itin2).getByRole("button", { name: "Clear Plan" }));
    expect(within(itin2).getByRole("button", { name: "Confirm Clear?" })).toBeTruthy();
    await fireEvent.click(within(itin2).getByRole("button", { name: "Pause Plan" }));
    expect(within(itin2).getByRole("button", { name: "Clear Plan" })).toBeTruthy();
    r2.unmount();

    // 3. B-173 + B-180: "done, delivering" renders 100% bar & locked Past Half button; Works Status disarms armed Cancel
    const app3 = makeApp(quests, "trade");
    app3.tacsim.industryOrderLines = [
      "The yard here: 2 slots, 0 free.",
      "  Order 50: dray x1, done, delivering.",
      "  Order 51: dray x1, booked, short 1 tacsim.part.plant.hauler_mk1.",
    ];
    const r3 = render(TacsimPortModals, { props: { app: app3, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    const indSec = screen.getByLabelText("active industry orders");
    const indCards = [...indSec.querySelectorAll(".action-card")];
    expect(indCards[0]?.textContent).toContain("Done · Delivering (Cancel Locked)");
    expect((within(indCards[0] as HTMLElement).getByRole("button", { name: "Past Half" }) as HTMLButtonElement).disabled).toBe(true);
    const barFill = indCards[0]?.querySelector(".ord-fill") as HTMLElement | null;
    expect(barFill?.getAttribute("style")).toContain("width: 100%");
    // Arm Cancel on Order #51, then click Works Status -> Cancel must disarm
    await fireEvent.click(within(indCards[1] as HTMLElement).getByRole("button", { name: "Cancel" }));
    expect(within(indCards[1] as HTMLElement).getByRole("button", { name: "Confirm Cancel?" })).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Works Status" }));
    expect(within(indCards[1] as HTMLElement).getByRole("button", { name: "Cancel" })).toBeTruthy();
    r3.unmount();
  });

  it("Review B-197 + T-20: manual Pay Debt requires 2-click confirm and blessed port_trade.json renders live Exchange", async () => {
    const fs = await import("node:fs");
    const path = await import("node:path");
    const { decodePortTradeFeed, emptyPortTradeSnapshot } = await import("../lib/tacsim/trade");
    const rawFixture = JSON.parse(
      fs.readFileSync(path.resolve(process.cwd(), "src/lib/fixtures/port/port_trade.json"), "utf8"),
    );
    const decoded = decodePortTradeFeed(rawFixture, new Map(), emptyPortTradeSnapshot());
    expect(decoded).not.toBeNull();

    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade");
    app.tacsim.trade = decoded!;
    const r = render(TacsimPortModals, { props: { app, onCmd } });
    // Blessed fixture hydrates Exchange listings cleanly
    expect(screen.getAllByText(/Exchange/i).length).toBeGreaterThan(0);

    // Switch to History tab -> manual Pay Debt fallback enforces B-28 2-click confirmation
    await fireEvent.click(screen.getByRole("button", { name: /History/i }));
    const debtInput = screen.getByLabelText("debt obligation id") as HTMLInputElement;
    await fireEvent.input(debtInput, { target: { value: "99" } });
    onCmd.mockClear();
    const payBtn = screen.getByRole("button", { name: "Pay Debt" });
    await fireEvent.click(payBtn);
    expect(onCmd).not.toHaveBeenCalledWith("+debts/pay 99");
    const confirmBtn = screen.getByRole("button", { name: "Confirm Pay #99" });
    await fireEvent.click(confirmBtn);
    expect(onCmd).toHaveBeenCalledWith("+debts/pay 99");
    r.unmount();
  });

  it("B-031: a payment whose destination changes after the first press asks again", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "coop");
    render(TacsimPortModals, { props: { app, onCmd } });
    const box = within(screen.getByRole("group", { name: "treasury transfer and escrow hold composer" }));
    const fill = (label: string, value: string) =>
      fireEvent.input(box.getByLabelText(label), { target: { value } });
    await fill("treasury source account id", "1");
    await fill("treasury destination account id", "12");
    await fireEvent.click(box.getByRole("button", { name: /^Pay/ }));
    expect(box.getByRole("button", { name: /^Confirm Pay/ })).toBeTruthy();

    await fill("treasury destination account id", "13");
    await fireEvent.click(box.getByRole("button", { name: /^Pay/ }));
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(box.getByRole("button", { name: /^Confirm Pay/ }));
    expect(onCmd.mock.calls).toHaveLength(1);
    expect(onCmd.mock.calls[0]![0]).toContain("13");
  });

  it("B-032: a refused order stops the plan before its departure", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "sailing");
    render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "+ Auto-Refuel & Stores" }));
    const orders = () => onCmd.mock.calls.map((c) => String(c[0])).filter((c) => c.startsWith("+ship/order "));
    expect(orders()).toEqual(["+ship/order buy propellant fill short=partial"]);

    // A line that is no answer to the order moves nothing.
    app.tacsim.batchDispatcher.observeServerLine("The Lark docks at Ceres.");
    expect(orders()).toHaveLength(1);
    // A refusal is told by the server's own mark, whatever its words.
    app.tacsim.batchDispatcher.observeServerLine("You may fly the Lark, not trade her hold.", true);
    expect(orders()).toHaveLength(1);
    // The dialog's log says what stopped the run and how many orders were not sent (B-089).
    expect(app.tacsim.logStoppedBatch).toHaveBeenCalledWith("You may fly the Lark, not trade her hold.", expect.any(Number));
    expect(onCmd).toHaveBeenLastCalledWith("+ship/orders");
  });

  it("B-035 and B-036: another organizer's plan never fills the desk's draft, and consent names its draft", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "trade");
    const own = [
      "Draft 1, revision 1, organizer #7 — +sortie/plan 7:1",
      "Discard: +sortie/discard 1:1",
    ];
    const invited = [
      "Draft 1, revision 1, organizer #42 — +sortie/plan 42:1",
      "+sortie/accept 42:1:1:abcdef1234",
      "+sortie/decline 42:1:1:abcdef1234",
    ];
    app.tacsim.sortiePlanningLines = own;
    const first = render(TacsimPortModals, { props: { app, onCmd } });
    const open = () => fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    await open();
    const discard = () => screen.getByRole("button", { name: "Discard Draft" }) as HTMLButtonElement;
    expect(discard().disabled).toBe(false);
    first.unmount();

    app.tacsim.sortiePlanningLines = [...own, ...invited];
    const second = render(TacsimPortModals, { props: { app, onCmd } });
    await open();
    for (const inspect of screen.getAllByRole("button", { name: "Inspect Plan" })) {
      await fireEvent.click(inspect);
      expect(discard().disabled).toBe(true);
    }
    const consent = screen.getByLabelText("signed sortie consent actions");
    expect(consent.textContent).toContain("for draft #1 of organizer #42, revision 1");
    second.unmount();

    // A plan that offers nothing takes the earlier plan's consent off the screen.
    app.tacsim.sortiePlanningLines = [...own, ...invited, ...own];
    render(TacsimPortModals, { props: { app, onCmd } });
    await open();
    expect(screen.queryByLabelText("signed sortie consent actions")).toBeNull();
    expect(screen.queryByRole("button", { name: "Accept Assignment" })).toBeNull();
    expect(discard().disabled).toBe(false);
  });

  it("B-035: the launch board acts on the player's own draft only, and asks again", async () => {
    const onCmd = vi.fn();
    const app = makeApp(new QuestsStore(), "trade");
    // An invitation that bears the same numbers as the player's own draft.
    const own = "Draft 1, revision 1, organizer #7 — +sortie/plan 7:1";
    const invited = "Draft 1, revision 1, organizer #42 — +sortie/plan 42:1";
    let lines: string[] = [];
    for (const line of [
      own,
      "Discard: +sortie/discard 1:1",
      "Prepared detachment for draft 1, activation revision 3 (source draft revision 1, duty Mining).",
      "Release: +sortie/deactivate 1:3",
      // The list is read again, and the invitation comes last.
      own,
      invited,
    ]) {
      lines = foldSortieBoardLines(lines, line) ?? lines;
    }
    app.tacsim.sortieBoardLines = lines;
    render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    onCmd.mockClear();
    const cards = [...screen.getByLabelText("sortie plan drafts").children] as HTMLElement[];
    expect(cards.map((c) => c.textContent!.match(/Organizer #\d+/)![0])).toEqual(["Organizer #7", "Organizer #42"]);
    const invitation = within(cards[1]!);
    for (const act of [/Activate/, /Recovery/, /Discard/]) {
      expect(invitation.queryByRole("button", { name: act })).toBeNull();
    }
    await fireEvent.click(within(cards[0]!).getByRole("button", { name: "Discard" }));
    expect(onCmd).not.toHaveBeenCalled();
    expect(screen.getByText(/Press again to send: discards your draft #1, revision 1/)).toBeTruthy();
    await fireEvent.click(within(cards[0]!).getByRole("button", { name: "Confirm Discard" }));
    expect(onCmd.mock.calls).toEqual([["+sortie/discard 1:1"]]);

    onCmd.mockClear();
    const board = within(screen.getByLabelText("sortie roster and launch board"));
    await fireEvent.click(board.getByRole("button", { name: "Release Roster" }));
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(board.getByRole("button", { name: "Confirm Release" }));
    expect(onCmd.mock.calls).toEqual([["+sortie/deactivate 1:3"]]);
  });

  it("B-035: an invitation's roster with the player's own numbers offers no act on their detachment", async () => {
    const head = "Prepared detachment for draft 1, activation revision 1 (source draft revision 1, duty Mining).";
    const own = [
      "Draft 1, revision 1, organizer #7 — +sortie/plan 7:1",
      "Discard: +sortie/discard 1:1",
      head,
      "Slot 1: unit #88 — NPC #501.",
      "Arrange NPC station: +sortie/seat 1:1=1",
      "Inspect launch: +sortie/preflight 1:1",
      "Release: +sortie/deactivate 1:1",
    ];
    // What the server prints to a slot holder who is not the organizer.
    const theirs = [
      "Draft 1, revision 1, organizer #42 — +sortie/plan 42:1",
      head,
      "Slot 1: unit #99 — player #7.",
      "Slot 2: unit #98 — NPC #502.",
      "Detachment IC chat: +sortie/chat 42:1:1",
    ];
    const acts = /^(Run Preflight|Preflight|Launch|Launch All|Seat NPC|Release Roster|Deactivate|Operation Status)$/;
    const show = async (lines: string[]) => {
      const app = makeApp(new QuestsStore(), "trade");
      for (const line of lines) {
        app.tacsim.sortieBoardLines = foldSortieBoardLines(app.tacsim.sortieBoardLines, line) ?? app.tacsim.sortieBoardLines;
      }
      app.tacsim.sortiePlanningLines = lines;
      const r = render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
      await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
      const board = screen.getByLabelText("sortie roster and launch board");
      const text = board.textContent!;
      const onBoard = within(board).queryAllByRole("button", { name: acts }).length;
      await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
      const endOp = screen.getByRole("button", { name: "End Op" }) as HTMLButtonElement;
      const canEnd = !endOp.disabled;
      r.unmount();
      return { text, onBoard, canEnd };
    };
    const mine = await show(own);
    expect(mine.onBoard).toBe(6);
    expect(mine.canEnd).toBe(true);
    const shown = await show([...own, ...theirs]);
    expect(shown.text).toContain("Unit #99");
    expect(shown.onBoard).toBe(0);
    expect(shown.canEnd).toBe(false);
  });

  it("Wave NV: 28-recipe Works & 17-hull Shipyard workbench supports category filters, refining chains, BoM quote drawer, per-good buy, org commissioning, Stickney fund, and rig stow handoff", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 35_000,
      cargoMaxKg: 100_000,
      cargoL: 35_000,
      cargoMaxL: 120_000,
      propellantKg: 60_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 60,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metal_ore", label: "Metal Ore", qty: 30, unit: "t", massKg: 30_000 },
        { good: "structural_alloys", label: "Structural Alloys", qty: 5, unit: "t", massKg: 5_000 },
      ],
    });
    app.tacsim.trade.hullId = "#10";
    app.tacsim.trade.venueId = "stickney";
    app.tacsim.trade.portName = "Stickney Yards";
    app.tacsim.industryOrderLines = [
      "The yard here: 3 slots, 2 free.",
      "Order 14: tv_prospector x1, short 5 structural_alloys, 2 industrial_parts.",
      "tv_prospector x1: bill 5 structural_alloys, 2 industrial_parts, 1 tacsim.part.plant.light_mk1; 2 IC days (48 work units); fee 480.00cr; booking fee 50.00cr.",
      "Order 11: the yard commissions her as PROS-09; she is handed over when the work is done.",
      "Stickney Clerk lists you 2 industrial_parts at 120.00cr each for order 14; buy again to take it.",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));

    // 1. Ore-to-Goods Refining Value Chains visible with 30t Metal Ore = 3x batch
    const chains = screen.getByLabelText("ore refining chains");
    expect(chains.textContent).toContain("Metal Ore (10t batch)");
    expect(chains.textContent).toContain("Hold 30t (3x)");
    expect(chains.textContent).toContain("Smelted Alloys");

    // 2. Post-commission Rig Stow handoff banner emits +bay/stow PROS-09=#10
    const commBox = screen.getByLabelText("commissioned hull handoff");
    expect(commBox.textContent).toContain("PROS-09");
    await fireEvent.click(screen.getByRole("button", { name: "Stow to Carrier Bay" }));
    expect(onCmd).toHaveBeenCalledWith("+bay/stow PROS-09=#10");

    // 3. BoM Quote Inspector parses hull part bill and books quoted hull
    const bomBox = screen.getByLabelText("industry bill of materials quote");
    expect(bomBox.textContent).toContain("tv_prospector ×1");
    expect(bomBox.textContent).toContain("[PART] tacsim.part.plant.light_mk1: 0/1");
    expect(bomBox.textContent).toContain("structural_alloys: 5/5");

    // 4. Per-good shortfall buy button emits +yard/buy 14=industrial_parts
    const sfRow = screen.getByLabelText("shortfalls for order 14");
    await fireEvent.click(sfRow.querySelectorAll("button")[1] as HTMLButtonElement);
    expect(onCmd).toHaveBeenCalledWith("+yard/buy 14=industrial_parts");

    // 5. Private Ask Listed notice emits +yard/buy 14=industrial_parts
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Take Listed Ask" }));
    expect(onCmd).toHaveBeenCalledWith("+yard/buy 14=industrial_parts");

    // 6. Category filter for Light Yard shows 6 hulls including Prospector hull
    const yardFilters = screen.getByLabelText("shipyard category filters");
    await fireEvent.click(yardFilters.querySelectorAll("button")[1] as HTMLButtonElement);
    expect(document.body.textContent).toContain("Prospector hull");
    expect(document.body.textContent).toContain("Wrecker hull");
    expect(document.body.textContent).not.toContain("Tycho lifter hull");

    // 7. Batch qty + Org beneficiary appends =HouseVane and arms Stickney +yard/fund
    const orgInput = screen.getByLabelText("industry organization beneficiary") as HTMLInputElement;
    await fireEvent.input(orgInput, { target: { value: "HouseVane" } });
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Book Quoted (HouseVane)" }));
    expect(onCmd).toHaveBeenCalledWith("+yard/order tv_prospector=HouseVane");

    const fundButtons = screen.getAllByRole("button", { name: "Fund Org" });
    onCmd.mockClear();
    await fireEvent.click(fundButtons[0]!);
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Org Fund?" }));
    expect(onCmd).toHaveBeenCalledWith("+yard/fund dray=HouseVane");

    r.unmount();
  });

  it("Wave NW: Bay Workbench parses full +bay quotes/bale/rights, composes selective repair orders, exposes berth/stow/fit/strip/scrap/return, and adds permanent Co-op Dray <-> Dray-P Drydock", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 86_000,
      cargoL: 0,
      cargoMaxL: 98_000,
      propellantKg: 40_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "tacsim.part.weapon.laser_mk1", label: "Laser Mount", qty: 1, unit: "u", massKg: 1000 },
      ],
    });
    app.tacsim.trade.hullId = "#10";
    app.tacsim.trade.hullClass = "dray_p";
    app.tacsim.trade.hullDocked = true;
    app.tacsim.bayReportLines = [
      "At your risk: the claim on her is open, and a failed claim repays nothing.",
      "Salt Moth (#99) stands in a workshop.",
      "Condition: operational.",
      "  hull           damaged   42/100",
      "      laser_mount  broken",
      "      torpedo_bay  nominal   2/6 rounds",
      "      drive        intact",
      "  armor hull                           120.00cr  2h30",
      "  replace laser_mount                  600.00cr  4h00",
      "    the part                           320.00cr  from the workshop's stores",
      "  rearm torpedo_bay (4 rounds, 2 torpedo)  30.00cr  0h30",
      "  all                                  750.00cr  7h00",
      "  floor                                210.00cr  the berth's cost, before margin",
      "  From the carrier's hold, all of it: 1 structural_alloys, 1 industrial_parts.",
      "  Rounds from her hold: 2 torpedo.",
      "  Her bale after it: 450 kg of alloys and 600 kg of fittings left.",
      "  Your right: title (everything).",
      "  Berthed in this workshop; +bay/stow returns her to her carrier.",
    ];

    const r = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));

    const bayPanel = screen.getByLabelText("ship bay and ordnance status");
    expect(bayPanel.textContent).toContain("At your risk: salvage claim on this hull is open");
    expect(bayPanel.textContent).toContain("Berth floor: 210.00cr");
    expect(bayPanel.textContent).toContain("Bale after: 450 kg alloys · 600 kg fittings");
    expect(bayPanel.textContent).toContain("Part in stores: 320.00cr");
    // B-034: the server calls a sound component intact.
    expect([...bayPanel.querySelectorAll(".bay-comp-chip")].map((c) => c.classList.contains("warn"))).toEqual([true, true, false]);

    // 1. Selective work order via quoted job checkboxes
    const jobsBox = screen.getByLabelText("bay quoted jobs");
    const cbs = jobsBox.querySelectorAll("input[type='checkbox']");
    expect(cbs.length).toBe(3);
    await fireEvent.click(cbs[0]!);
    await fireEvent.click(cbs[2]!);
    onCmd.mockClear();
    await fireEvent.click(within(jobsBox).getByRole("button", { name: "Order Selected (2)" }));
    expect(onCmd).toHaveBeenCalledWith("+bay/order #99=hull,torpedo_bay");

    // 2. Drydock & fitting controls: Stow, Return Bale, Fit Part, 2-click Strip, 2-click Scrap
    const drydockBar = screen.getByLabelText("bay drydock and fitting controls");
    onCmd.mockClear();
    await fireEvent.click(within(drydockBar).getByRole("button", { name: "Stow to Carrier" }));
    expect(onCmd).toHaveBeenCalledWith("+bay/stow #99");

    onCmd.mockClear();
    await fireEvent.click(within(drydockBar).getByRole("button", { name: "Return Bale" }));
    expect(onCmd).toHaveBeenCalledWith("+bay/return #99");

    await fireEvent.input(screen.getByLabelText("bay fit slot"), { target: { value: "laser_mount" } });
    await fireEvent.input(screen.getByLabelText("bay fit part or lot"), {
      target: { value: "tacsim.part.weapon.laser_mk1" },
    });
    onCmd.mockClear();
    await fireEvent.click(within(drydockBar).getByRole("button", { name: "Fit Part" }));
    expect(onCmd).toHaveBeenCalledWith("+bay/fit #99=laser_mount tacsim.part.weapon.laser_mk1");

    // 2-click armed Strip on component
    onCmd.mockClear();
    const stripBtns = within(bayPanel).getAllByRole("button", { name: "Strip" });
    await fireEvent.click(stripBtns[0]!);
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(within(bayPanel).getByRole("button", { name: "Confirm Strip?" }));
    expect(onCmd).toHaveBeenCalledWith("+bay/strip #99=laser_mount");

    // 2-click armed Scrap Hull
    onCmd.mockClear();
    await fireEvent.click(within(drydockBar).getByRole("button", { name: "Scrap Hull" }));
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(within(drydockBar).getByRole("button", { name: "Confirm Scrap?" }));
    expect(onCmd).toHaveBeenCalledWith("+bay/scrap #99");

    // 3. Permanent Co-op Drydock blocks refit while bayReport hasDamage, unlocks when nominal -> emits +coop/refit standard
    const coopDrydock = screen.getByLabelText("coop drydock refit");
    expect(coopDrydock.textContent).toContain("Current: Dray-P Prospector");
    expect(
      (within(coopDrydock).getByRole("button", { name: "Refit to Standard Dray" }) as HTMLButtonElement).disabled,
    ).toBe(true);

    r.unmount();

    // A sound hull with stores aboard -> the drydock unlocks Refit to Standard Dray (B-033, B-034)
    app.tacsim.trade.stowage!.provisionsCrewDays = 30;
    app.tacsim.trade.stowage!.cargoLines = [];
    app.tacsim.bayReportLines = [
      "Salt Moth (#10) stands in a workshop.",
      "  Condition: operational.",
      "    hull                         intact       100/100",
      "  Nothing needs doing.",
    ];
    const r2 = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    const coopDrydock2 = screen.getByLabelText("coop drydock refit");
    const stdBtn = within(coopDrydock2).getByRole("button", { name: "Refit to Standard Dray" }) as HTMLButtonElement;
    expect(stdBtn.disabled).toBe(false);
    expect(
      (within(coopDrydock2).getByRole("button", { name: "Refit to Prospector (Dray-P)" }) as HTMLButtonElement).disabled,
    ).toBe(true);
    onCmd.mockClear();
    await fireEvent.click(stdBtn);
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(within(coopDrydock2).getByRole("button", { name: "Confirm Standard Refit?" }));
    expect(onCmd).toHaveBeenCalledWith("+coop/refit standard");

    r2.unmount();
  });

  it("Wave NX: Post Buy Bid composer, Lot Inspector & operations, Listing Show / Vendor Directory, OTC/Org Post Ask, and Direct Locker Selling", async () => {
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 12_000,
      cargoMaxKg: 100_000,
      cargoL: 8_000,
      cargoMaxL: 120_000,
      propellantKg: 40_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "metals", label: "Refined Metals", qty: 12, movableQty: 12, unit: "t", massKg: 12_000 }],
    });
    app.tacsim.trade.stowage.vaultId = 101;
    app.tacsim.trade.creditsMinor = 500_000;
    app.tacsim.trade.creditsText = "5,000.00cr";
    app.tacsim.trade.locker = {
      open: true,
      venue: "ceres",
      vaultId: 202,
      massKg: 8_000,
      massLimitKg: 50_000,
      volumeL: 4_000,
      volumeLimitL: 60_000,
      rateMinor: 500,
      rateText: "5.00cr/day",
      arrearsMinor: 0,
      arrearsText: "0.00cr",
      items: [{ good: "metals", label: "Refined Metals", qty: 8, movableQty: 8, unit: "t", massKg: 8_000 }],
    };
    app.tacsim.trade.bids = [
      {
        listingId: 77,
        side: "bid",
        goodId: "metals",
        itemName: "Refined Metals",
        vendorName: "Occator Smelter",
        venue: "ceres",
        quantity: 25,
        unit: "t",
        unitPriceMinor: 24_000,
        unitPriceText: "240.00cr",
        funded: true,
        isPersonal: true,
      },
    ];
    app.tacsim.inventoryLotsLines = [
      "Lots at vault#101:",
      "  lot#0123456789abcdef — 10 metals (grade 75)",
      "  lot#fedcba9876543210 — 4 metals (grade 75)",
      "lot#0123456789abcdef — 10 metals (grade 75) at vault#101, lineage depth 2",
      "  origin: tacsim/extract/abcd1234",
    ];
    app.tacsim.marketDirectoryLines = [
      "#77 Refined Metals — wanted 25 × 240.00cr [ceres] at Occator Smelter (private offer)",
      "  supply: a standing bid, escrowed; the bidder buys this",
      "#12 Occator Smelter — ceres",
    ];

    const sellSpy = vi.fn();
    (app.tacsim as unknown as { sellListing: typeof sellSpy }).sellListing = sellSpy;
    const r = render(TacsimPortModals, { props: { app, onCmd } });

    // 1. Post Buy Bid composer with Locker destination & escrow check
    await fireEvent.click(screen.getByRole("button", { name: "Post Bid" }));
    const bidBox = screen.getByLabelText("post player buy bid composer");
    expect(bidBox.textContent).toContain("Port Locker (#202)");
    await fireEvent.change(screen.getByLabelText("buy bid commodity"), { target: { value: "metal_ore" } });
    await fireEvent.input(screen.getByLabelText("buy bid quantity"), { target: { value: "10" } });
    await fireEvent.input(screen.getByLabelText("buy bid unit price credits"), { target: { value: "80" } });
    await fireEvent.input(screen.getByLabelText("buy bid duration days"), { target: { value: "5" } });
    await fireEvent.input(screen.getByLabelText("buy bid private seller"), { target: { value: "Sera" } });
    await fireEvent.input(screen.getByLabelText("buy bid venue"), { target: { value: "ceres" } });
    onCmd.mockClear();
    await fireEvent.click(within(bidBox).getByRole("button", { name: "Post Buy Bid" }));
    expect(onCmd).toHaveBeenCalledWith(
      "+market/bid tacsim:metal_ore qty=10 price=8000 into=202 days=5 to=Sera market=ceres",
    );

    // 2. Lot Inspector: Crystallize, Use for Post Ask (+ OTC/Org/Venue), Lineage, Split, Merge, 2-click Dissolve
    const lotsBox = screen.getByLabelText("inventory lot inspector and operations");
    expect(lotsBox.textContent).toContain("lot#0123456789abcdef");
    expect(lotsBox.textContent).toContain("origin: tacsim/extract/abcd1234");

    onCmd.mockClear();
    await fireEvent.click(within(lotsBox).getByRole("button", { name: "Crystallize Lot" }));
    expect(onCmd).toHaveBeenCalledWith("@inv/crystallize 101/metals=5");

    // Pick lot into Post Ask + fill Private To, Org Seller, Venue
    const postAskBtns = within(lotsBox).getAllByRole("button", { name: "Post Ask" });
    await fireEvent.click(postAskBtns[0]!);
    await fireEvent.input(screen.getByLabelText("ask private buyer name or ref"), { target: { value: "Vex" } });
    await fireEvent.input(screen.getByLabelText("ask seller org"), { target: { value: "house_kestrel" } });
    await fireEvent.input(screen.getByLabelText("ask venue override"), { target: { value: "stickney" } });
    const postForm = screen.getByLabelText("post personal market listing");
    onCmd.mockClear();
    await fireEvent.click(within(postForm).getByRole("button", { name: "Post Ask" }));
    expect(onCmd).toHaveBeenCalledWith(
      "+market/post lot#0123456789abcdef price=25000 days=7 to=Vex as=house_kestrel market=stickney",
    );

    // Split, Merge, 2-click Dissolve
    onCmd.mockClear();
    await fireEvent.click(within(lotsBox).getAllByRole("button", { name: "Split" })[0]!);
    expect(onCmd).toHaveBeenCalledWith("@inv/split lot#0123456789abcdef=5");

    const mergeToggles = within(lotsBox).getAllByRole("button", { name: "Merge +" });
    await fireEvent.click(mergeToggles[0]!);
    await fireEvent.click(mergeToggles[1]!);
    onCmd.mockClear();
    await fireEvent.click(within(lotsBox).getByRole("button", { name: "Merge Selected (2)" }));
    expect(onCmd).toHaveBeenCalledWith("@inv/merge lot#0123456789abcdef,lot#fedcba9876543210");

    onCmd.mockClear();
    const dissolveBtns = within(lotsBox).getAllByRole("button", { name: "Dissolve" });
    await fireEvent.click(dissolveBtns[0]!);
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(within(lotsBox).getByRole("button", { name: "Confirm Dissolve" }));
    expect(onCmd).toHaveBeenCalledWith("@inv/dissolve lot#0123456789abcdef");

    // 3. Listing Detail & Vendor Directory cards + Vendors query
    const dirBox = screen.getByLabelText("listing details and market vendors");
    expect(dirBox.textContent).toContain("Supply: a standing bid, escrowed; the bidder buys this");
    expect(dirBox.textContent).toContain("#12 Occator Smelter [ceres]");

    // 4. Direct Sell From Locker toggle on Standing Bids -> passes locker vaultId 202
    const srcGroup = screen.getByRole("group", { name: "bid sell source vault" });
    await fireEvent.click(within(srcGroup).getByRole("button", { name: "From Locker (#202)" }));
    expect(document.body.textContent).toContain("In Locker: 8");
    sellSpy.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Sell 1 (Locker)" }));
    expect(sellSpy).toHaveBeenCalledWith(expect.objectContaining({ listingId: 77 }), 1, false, 202);

    r.unmount();

    // 5. Direct Sell Locker button inside Inventory Port Locker pane
    app.tacsim.activeModal = "inventory";
    const rInv = render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: /Port Locker/i }));
    sellSpy.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Sell Locker" }));
    expect(sellSpy).toHaveBeenCalledWith(expect.objectContaining({ listingId: 77 }), 8, true, 202);
    rInv.unmount();
  });

  it("Wave NY: multi-venue History/Jobs with raw ores & munitions, Remote Quote, and route+refining-adjusted Spread Matrix with Load Plan", async () => {
    featureSwitches.tradeLoops = true;
    const quests = new QuestsStore();
    const onCmd = vi.fn();
    const app = makeApp(quests, "trade", {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 60_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    });
    app.tacsim.trade.hullId = "#42";
    app.tacsim.trade.venueId = "ceres";
    app.tacsim.trade.asks = [
      {
        listingId: 301,
        side: "ask",
        goodId: "metals",
        itemName: "Refined Metals",
        vendorName: "Ceres Factor",
        venue: "ceres",
        quantity: 20,
        unit: "t",
        unitPriceMinor: 20_000,
        unitPriceText: "200.00cr",
        funded: true,
      },
    ];
    app.tacsim.trade.marketBulletins = {
      publishedIcDay: 30,
      publishedIcSecs: 2_592_000,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: null, bestBidText: null, bidQty: 0, bestAskMinor: 20_000, bestAskText: "200.00cr", askQty: 20, isCurrentPort: true },
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 30_000, bestBidText: "300.00cr", bidQty: 20, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
        structural_alloys: [
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 52_000, bestBidText: "520.00cr", bidQty: 50, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
        industrial_parts: [
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: null, bestBidText: null, bidQty: 0, bestAskMinor: 40_000, bestAskText: "400.00cr", askQty: 15, isCurrentPort: false },
          { venue: "deimos", portId: "deimos", portName: "Voltaire Anchorage", bestBidMinor: 52_000, bestBidText: "520.00cr", bidQty: 15, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
      },
    };

    const r = render(TacsimPortModals, { props: { app, onCmd } });

    // 1. Remote Quote button on Exchange Ask emits `+market/quote 301=1 remote`
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Remote Quote" }));
    expect(onCmd).toHaveBeenCalledWith("+market/quote 301=1 remote");

    // 2. Spread Matrix shows route days, fuel cost, Net cr/day, Refining upgrade hint, Net cr/day sort, and 2-click Load Plan
    await fireEvent.click(screen.getByRole("button", { name: /Spreads \(2\)/i }));
    const spreadBox = screen.getByLabelText("multi-port bulletin spread matrix");
    expect(spreadBox.textContent).toContain("cr/d)");
    expect(spreadBox.textContent).toContain("Refine → Structural Alloys");

    // Switch sort to Net cr/day -> 1-day Stickney->Deimos industrial_parts beats 11.5-day Ceres->Stickney metals on cr/day!
    await fireEvent.click(within(spreadBox).getByRole("button", { name: "Sort: Net cr/day" }));
    const rows = spreadBox.querySelectorAll(".spread-matrix-row");
    expect(rows[0]?.textContent).toContain("Industrial Parts");

    // 2-click Load Plan on Ceres->Stickney metals queues +ship/order buy first
    onCmd.mockClear();
    const loadPlanBtn = within(spreadBox).getByRole("button", { name: "Load Plan" });
    await fireEvent.click(loadPlanBtn);
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(within(spreadBox).getByRole("button", { name: "Confirm Load Plan" }));
    expect(onCmd).toHaveBeenCalledWith("+ship/order buy metals 20 max=210 short=hold");

    // 3. 24-Week History includes Raw Ores & Munitions, and the venue is of the depth alone
    await fireEvent.click(screen.getByRole("button", { name: "24-Week History" }));
    onCmd.mockClear();
    await fireEvent.change(screen.getByLabelText("public depth venue"), { target: { value: "stickney" } });
    expect(onCmd.mock.calls).toEqual([["+market/depth tacsim:volatiles market=stickney"]]);

    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Metal Ore" }));
    expect(onCmd).toHaveBeenCalledWith("+market/history tacsim:metal_ore");

    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Space Torpedoes" }));
    expect(onCmd).toHaveBeenCalledWith("+market/history tacsim:torpedo");

    // 4. Jobs Board supports Crew Hiring filter and multi-venue board scanning
    await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
    onCmd.mockClear();
    await fireEvent.change(screen.getByLabelText("job board venue"), { target: { value: "luna" } });
    expect(onCmd).toHaveBeenCalledWith("+market/jobs market=luna");

    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Crew Hiring" }));
    expect(onCmd).toHaveBeenCalledWith("+market/jobs crew market=luna");

    r.unmount();
  });
});
