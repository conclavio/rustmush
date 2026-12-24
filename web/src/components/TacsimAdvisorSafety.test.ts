// @vitest-environment jsdom

import { readFileSync, readdirSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import type { GameApp } from "$lib/game.svelte";
import { QuestsStore, preflightTag } from "$lib/stores/quests.svelte";
import { heldFeeds } from "$lib/fixtures/heldFeeds";
import { shipWith } from "$lib/fixtures/hulls";
import { TacsimPortStore } from "$lib/stores/tacsim.svelte";
import { featureSwitches } from "$lib/tacsim/featureSwitches";
import { SequentialBatchDispatcher } from "$lib/tacsim/economy";
import { buildFallbackGoodsTable } from "$lib/tacsim/trade";
import { TRADE_HELP_PAGES } from "$lib/tacsim/tradeHelp";

const quote = (
  portId: string,
  portName: string,
  side: { ask?: number; bid?: number },
  isCurrentPort: boolean,
) => ({
  venue: portId,
  portId,
  portName,
  bestAskMinor: side.ask ?? null,
  bestAskText: null,
  askQty: side.ask ? 25 : 0,
  bestBidMinor: side.bid ?? null,
  bestBidText: null,
  bidQty: side.bid ? 25 : 0,
  isCurrentPort,
});

/** Ceres, Stickney and Luna with quotes that every loop finder turns into a paying loop. */
function makeApp(destination = "stickney"): GameApp {
  return {
    quests: new QuestsStore(),
    portFeeds: heldFeeds({ "port.fleet/hulls": shipWith() }),
    minds: { proving: null, error: "", readProving: vi.fn() },
    tacsim: {
      activeModal: "trade",
      coopSuggestedHull: "Starling",
      activeHullRef: "#99",
      selectedDestination: destination,
      selectedQtyPreset: 1,
      goodsById: buildFallbackGoodsTable(),
      coopStatementLines: [],
      activeRosterLines: [],
      activeContractLines: [],
      bayReportLines: [],
      coreDeskLines: [],
      accountStandingLines: [],
      pilotConditionLines: [],
      modalLog: [],
      logAsk: vi.fn(),
      logStoppedBatch: vi.fn(),
      focusedNpc: null,
      detailModal: null,
      ambient: { ownHullName: "Starling", hullName: "Starling", simSlots: [] },
      trade: {
        venueId: "ceres",
        clearedVenues: ["ahuna", "commons", "luna", "stickney"],
        portName: "Ceres Freeport",
        venueLabel: "Ceres",
        hullId: "#99",
        creditsText: "50,000.00cr",
        creditsMinor: 5_000_000,
        // Full tanks and lockers: the old preflight card cleared this ship to depart.
        stowage: {
          cargoKg: 0,
          cargoMaxKg: 100_000,
          cargoL: 0,
          cargoMaxL: 120_000,
          propellantKg: 80_000,
          propellantMaxKg: 80_000,
          provisionsCrewDays: 120,
          provisionsMaxCrewDays: 120,
          cargoLines: [],
        },
        asks: [
          { listingId: 1, side: "ask", goodId: "metals", itemName: "Metals", quantity: 25, unitPriceMinor: 20_000, funded: true },
        ],
        bids: [],
        marketBulletins: {
          publishedIcDay: 39,
          publishedIcSecs: 3_369_600,
          ageIcHours: 1,
          cadence: "daily",
          byGood: {
            metals: [
              quote("ceres", "Ceres Freeport", { ask: 20_000 }, true),
              quote("stickney", "Stickney Yards", { bid: 90_000 }, false),
            ],
            industrial_parts: [
              quote("stickney", "Stickney Yards", { ask: 40_000 }, false),
              quote("ceres", "Ceres Freeport", { bid: 155_000 }, true),
              quote("luna", "Aitken Highport", { bid: 150_000 }, false),
            ],
            structural_alloys: [
              quote("luna", "Aitken Highport", { ask: 30_000 }, false),
              quote("ceres", "Ceres Freeport", { bid: 120_000 }, true),
            ],
          },
        },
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

async function openAdvisor(onCmd = vi.fn()): Promise<ReturnType<typeof vi.fn>> {
  render(TacsimPortModals, { props: { app: makeApp(), onCmd } });
  await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
  await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
  onCmd.mockClear();
  return onCmd;
}

it("opens the help page that owns the open tab's rules (B-127, Q-53-3)", async () => {
  const onCmd = vi.fn();
  const app = makeApp();
  render(TacsimPortModals, { props: { app, onCmd } });
  const helpFor = async (tab?: string): Promise<unknown> => {
    if (tab) await fireEvent.click(screen.getByRole("button", { name: tab }));
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: /^Help: / }));
    return onCmd.mock.calls;
  };
  expect(await helpFor()).toEqual([[`help ${TRADE_HELP_PAGES.book}`]]);
  expect(await helpFor("24-Week History")).toEqual([[`help ${TRADE_HELP_PAGES.history}`]]);
  expect(await helpFor("Jobs & Crew")).toEqual([[`help ${TRADE_HELP_PAGES.jobs}`]]);
  expect(await helpFor("Works & Yard")).toEqual([[`help ${TRADE_HELP_PAGES.industry}`]]);
  document.body.innerHTML = "";

  const sailing = makeApp();
  sailing.tacsim.activeModal = "sailing";
  render(TacsimPortModals, { props: { app: sailing, onCmd } });
  expect(await helpFor()).toEqual([[`help ${TRADE_HELP_PAGES.sailing}`]]);
}, 60_000);

it("shows the whole help page in the trade dialog, line by line, and leaves the server's lines alone (Q-53-3)", async () => {
  const store = new TacsimPortStore({
    hasPanel: () => false,
    subscribePanel: () => false,
    sendCommand: () => {},
    selfCharacterId: () => null,
  });
  // As `help_cmd` answers: the title is one line, and the rest of the file is one more.
  const answer = (cmd: string): { title: string; body: string } => {
    const file = readFileSync(resolve(process.cwd(), "../docs/help", `${cmd.slice("help ".length)}.md`), "utf8");
    const [head, ...rest] = file.replace(/\r/g, "").split("\n");
    const page = { title: head!.replace("# ", ""), body: rest.join("\n").trim() };
    store.observeSys(page.title);
    store.observeSys(page.body);
    return page;
  };
  const onCmd = vi.fn();
  store.openModal("trade");
  render(TacsimPortModals, { props: { app: { quests: new QuestsStore(), portFeeds: heldFeeds(), tacsim: store } as unknown as GameApp, onCmd } });
  store.observeSys("Your order 12 is ready.");

  for (const tab of ["Commodity Exchange", "24-Week History", "Jobs & Crew", "Works & Yard", "Sailing Plan & Route"]) {
    await fireEvent.click(screen.getByRole("button", { name: tab }));
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: /^Help: / }));
    const { title, body } = answer(onCmd.mock.calls[0]![0] as string);
    const page = await screen.findByLabelText("help page");
    expect(within(page).getByRole("heading").textContent).toBe(title);
    // `pre` keeps the line breaks.
    expect(page.querySelector("pre")!.textContent).toBe(body);
    expect(screen.getByLabelText("terminal output").textContent).toBe("Your order 12 is ready.");
  }
  await fireEvent.click(screen.getByRole("button", { name: "Close Help" }));
  expect(screen.queryByLabelText("help page")).toBeNull();

  // The page of a dialog that was closed does not come back with the next one.
  answer("help orders");
  store.closeModal();
  store.openModal("trade");
  expect(store.helpPage).toBeNull();
}, 60_000);

const LOOP_CARDS = [
  "round-trip net profit circuits",
  /^triangle loop /,
  "multi leg trade loop autopilot sequencer",
];
const LOOP_BUTTONS = /Queue Loop|Queue Round-Trip|Plot Circuit|Quote Leg 1/;

afterEach(() => {
  featureSwitches.tradeLoops = false;
});

describe("trade loops stay hidden until the server sends real routes (B-002)", () => {
  it("is switched off as shipped", () => {
    expect(featureSwitches.tradeLoops).toBe(false);
  });

  it("shows no loop card in the advisor, and the same port data shows them all when switched on", async () => {
    await openAdvisor();
    for (const label of LOOP_CARDS) expect(screen.queryAllByLabelText(label)).toHaveLength(0);
    expect(screen.queryAllByRole("button", { name: LOOP_BUTTONS })).toHaveLength(0);
    expect(document.body.textContent).not.toMatch(/Trade Loop Finder|Loop Autopilot|Round-Trip Net Profit|top circuit/i);
    document.body.innerHTML = "";

    featureSwitches.tradeLoops = true;
    await openAdvisor();
    for (const label of LOOP_CARDS) expect(screen.queryAllByLabelText(label).length).toBeGreaterThan(0);
    expect(screen.getByRole("button", { name: /^Queue Loop/ })).toBeTruthy();
  }, 60_000);

  it("shows no round-trip banner over the bulletin spreads", async () => {
    render(TacsimPortModals, { props: { app: makeApp(), onCmd: vi.fn() } });
    await fireEvent.click(screen.getByRole("button", { name: /^Spreads \(/ }));
    expect(screen.getByLabelText("multi-port bulletin spread matrix")).toBeTruthy();
    expect(screen.queryByRole("status", { name: "best round-trip trade loop" })).toBeNull();
    expect(screen.queryAllByRole("button", { name: LOOP_BUTTONS })).toHaveLength(0);
  });

  it("queues no trade run to a port the lane may not clear, from any tab", async () => {
    const app = makeApp("luna");
    render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
    const RUN_BUTTONS = /Queue Full Run|Load Plan|Queue Top Loop|Backhaul/;
    // The same goods can still be bought, and the run plotted, which lets the server answer.
    expect(screen.getByRole("button", { name: /^Plot →/ })).toBeTruthy();
    expect(screen.queryAllByRole("button", { name: RUN_BUTTONS })).toHaveLength(0);
    await fireEvent.click(screen.getByRole("button", { name: /^Spreads \(/ }));
    expect(screen.queryAllByRole("button", { name: RUN_BUTTONS })).toHaveLength(0);
    document.body.innerHTML = "";

    // Luna has no route to Ceres, and the brief prefers a sale back at Ceres.
    const sailing = makeApp("luna");
    sailing.tacsim.activeModal = "sailing";
    render(TacsimPortModals, { props: { app: sailing, onCmd: vi.fn() } });
    const brief = screen.getByRole("status", { name: "destination market and backhaul brief" });
    expect(brief.textContent).toContain("Top Bids");
    expect(brief.textContent).not.toContain("Backhaul");
    expect(screen.queryAllByRole("button", { name: RUN_BUTTONS })).toHaveLength(0);
    document.body.innerHTML = "";

    featureSwitches.tradeLoops = true;
    render(TacsimPortModals, { props: { app: makeApp("luna"), onCmd: vi.fn() } });
    expect(screen.getByRole("button", { name: "Queue Full Run" })).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /^Spreads \(/ }));
    expect(screen.getAllByRole("button", { name: "Load Plan" }).length).toBeGreaterThan(0);
    document.body.innerHTML = "";
    const sailingOn = makeApp("luna");
    sailingOn.tacsim.activeModal = "sailing";
    render(TacsimPortModals, { props: { app: sailingOn, onCmd: vi.fn() } });
    expect(screen.getByRole("button", { name: /^Queue Backhaul/ })).toBeTruthy();
    expect(screen.getByRole("button", { name: /^Queue Top Loop/ })).toBeTruthy();
  }, 60_000);

  it("does not advise a permanent refit against freight it did not price", async () => {
    await openAdvisor();
    const card = screen.getByLabelText("hull variant refit drydock economics");
    expect(card.textContent).not.toMatch(/Freight Loop|Switch to|Optimal/);
  });
});

describe("the voyage preflight clears nothing (B-027)", () => {
  it("points a fully supplied ship at +ship/plan and shows no green status", async () => {
    const onCmd = await openAdvisor();
    const card = screen.getByLabelText("voyage preflight supply checklist");
    expect(card.textContent).not.toMatch(/Cleared|Ready/i);
    expect(card.textContent).toContain("Run +ship/plan stickney for the true burn");
    expect(card.querySelector('[data-tone="ok"]')).toBeNull();
    await fireEvent.click(within(card).getByRole("button", { name: "Plot Departure" }));
    expect(onCmd.mock.calls).toEqual([["+ship/plan stickney"]]);
  });

  it("clears no departure on any other screen either", () => {
    expect(preflightTag(true)).toBe("[RUN +SHIP/PLAN]");
    expect(preflightTag(false)).toBe("[CHECK BEFORE UNDOCK]");
    const src = resolve(process.cwd(), "src");
    const files = (readdirSync(src, { recursive: true }) as string[]).filter(
      (f) => /\.(?:ts|svelte)$/.test(f) && !/\.test\.ts$/.test(f),
    );
    expect(files.length).toBeGreaterThan(100);
    // The chart plans the port's empty hull (`port/chart.rs`), so no screen may tick its figures off.
    const CLEARS = new RegExp(
      [
        "PRE-FLIGHT OK|[Cc]leared to [Dd]epart|CLEARED TO DEPART|Supplies OK|Corridor Ready|Ready to Board|ROUTE READY",
        "SHIP READY|Round-Trip Fuel OK|One-Way Only|Ready →|Ready · Fuel|Ready to Hop|1-Way OK|\\} · Ready`",
        '\\? "✓[^"]*" : "[^"]*"\\} (?:Fuel|Stores)\\b',
        "class:(?:ok|ready)=\\{[^}]*(?:fuelOk|storesOk|lowFuel|lowStores|RoutePreflight|berthReadiness|groundShipPreflight|roundTripFuelReady)",
      ].join("|"),
    );
    const clearing = files.filter((f) => CLEARS.test(readFileSync(resolve(src, f), "utf8")));
    expect(clearing).toEqual([]);
  });
});

/**
 * Commands the server answers without writing. Read off each handler in `crates/`: a bare verb is
 * its status or list, and the forms with an argument print a price, a book or a plan.
 */
const READS = new RegExp(
  "^(?:" +
    [
      "@account/list",
      "\\+(?:chart(?:/ground)?|claim(?:/list)?|coop(?:/statement)?|core(?:/offers)?|credit|debts|enduser/show)",
      "\\+(?:law|license|locker|market(?:/(?:list|mine|orders|jobs|vendors))?|minds|passage|quest)",
      "\\+(?:relayfleet|relaypair|salvage|ship(?:/(?:mind|orders))?|survey|territory|tv|works|yard)",
      "\\+sortie/(?:condition|contract|crew)",
      "\\+bay(?:/quote)? \\S+",
      "\\+ship/plan \\S+",
      "\\+market/depth \\S+",
      "\\+(?:works|yard)/quote \\S+",
    ].join("|") +
    ")$",
);

describe("nothing named for a check can write (B-028)", () => {
  it("rejects the commands that write", () => {
    for (const cmd of ["+relaypair/stock", "+relayfleet/fund", "+claim/renew a B go", "+coop/buyout", "+license/buy go"]) {
      expect(cmd).not.toMatch(READS);
    }
  });

  it("gives every check and stock field a reading command", () => {
    const dir = resolve(process.cwd(), "src/lib/tacsim");
    const bad: string[] = [];
    let seen = 0;
    for (const file of readdirSync(dir)) {
      if (!file.endsWith(".ts") || file.endsWith(".test.ts")) continue;
      const src = readFileSync(resolve(dir, file), "utf8");
      const constants = new Map(
        [...src.matchAll(/^(?:export )?const (\w+) = ("[^"]*");/gm)].map((m) => [m[1]!, m[2]!]),
      );
      const field = /\b(check\w*Command|\w*[sS]tockCommand):(?! *string\b) *([^,\n]+)/g;
      for (const [, name, value] of src.matchAll(field)) {
        seen += 1;
        // A constant is followed to its text; a template counts by its fixed part.
        const named = constants.get(value!) ?? value!;
        const texts = [...named.matchAll(/"([^"]*)"|`([^`]*)`/g)].map((m) =>
          (m[1] ?? m[2]!).replace(/\$\{[^}]*\}/g, "x"),
        );
        if (texts.length === 0 && named !== "null") bad.push(`${file} ${name}: ${value}`);
        for (const text of texts) if (!READS.test(text)) bad.push(`${file} ${name}: ${text}`);
      }
    }
    expect(bad).toEqual([]);
    expect(seen).toBeGreaterThan(80);
  });

  it("sends only reading commands from the advisor's check and stock buttons", async () => {
    const onCmd = await openAdvisor();
    const buttons = screen
      .getAllByRole("button")
      .filter((b) => /\bcheck\b|\bstock$/i.test((b.textContent ?? "").trim()));
    const stock = buttons.filter((b) => /^(?:Relay|Foundry) Stock$/.test((b.textContent ?? "").trim()));
    expect(stock).toHaveLength(2);
    for (const b of buttons) await fireEvent.click(b);
    const sent = onCmd.mock.calls.map((c) => String(c[0]));
    expect(sent.filter((c) => !READS.test(c))).toEqual([]);
    onCmd.mockClear();
    for (const b of stock) await fireEvent.click(b);
    expect(onCmd.mock.calls.map((c) => c[0])).toEqual(Array(2).fill("+relaypair"));
  }, 60_000);
});
