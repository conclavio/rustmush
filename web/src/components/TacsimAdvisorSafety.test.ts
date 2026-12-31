// @vitest-environment jsdom

import { readFileSync, readdirSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, screen, within } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import type { GameApp } from "$lib/game.svelte";
import { QuestsStore } from "$lib/stores/quests.svelte";
import { render } from "$lib/fixtures/passages";
import { claimsWith, ownClaim } from "$lib/fixtures/claims";
import { heldFeeds, hold } from "$lib/fixtures/heldFeeds";
import { shipWith } from "$lib/fixtures/hulls";
import { TacsimPortStore } from "$lib/stores/tacsim.svelte";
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
function makeApp(destination = "stickney", clears: readonly string[] = ["stickney", "luna"]): GameApp {
  return {
    clears,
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
      activeRosterLines: [],
      activeContractLines: [],
      pilotConditionLines: [],
      modalLog: [],
      logAsk: vi.fn(),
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
          { listingId: 1, side: "ask", goodId: "metals", itemName: "Metals", quantity: 25, unit: "t", unitPriceMinor: 20_000, funded: true },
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
              quote("titan", "Ligeia Terminal", { bid: 110_000 }, false),
            ],
          },
        },
        hasMore: false,
        nextAfterId: null,
        simulator: null,
      },
      closeModal: vi.fn(),
      requestPortTrade: vi.fn(),
      batch: { out: false, stop: vi.fn() },
      startBatch: vi.fn(),
    },
  } as unknown as GameApp;
}

async function openAdvisor(onCmd = vi.fn(), clears?: readonly string[]): Promise<ReturnType<typeof vi.fn>> {
  render(TacsimPortModals, { props: { app: makeApp("stickney", clears), onCmd } });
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

it("shows the whole help page in the trade dialog, with none of its marks, and leaves the server's lines alone (Q-53-3)", async () => {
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
    store.showLine(page.title);
    store.showLine(page.body);
    return page;
  };
  const onCmd = vi.fn();
  store.openModal("trade");
  render(TacsimPortModals, { props: { app: { quests: new QuestsStore(), portFeeds: heldFeeds(), tacsim: store } as unknown as GameApp, onCmd } });
  store.showLine("Your order 12 is ready.");

  for (const tab of ["Commodity Exchange", "24-Week History", "Jobs & Crew", "Works & Yard", "Sailing Plan & Route"]) {
    await fireEvent.click(screen.getByRole("button", { name: tab }));
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: /^Help: / }));
    const { title, body } = answer(onCmd.mock.calls[0]![0] as string);
    const page = await screen.findByLabelText("help page");
    expect(within(page).getByRole("heading", { level: 4 }).textContent).toBe(title);
    const text = page.querySelector(".help-text")!;
    expect(within(page).queryAllByRole("heading", { level: 2 }).map((node) => node.textContent)).toEqual(
      [...body.matchAll(/^## (.*)$/gm)].map(([, words]) => words!.replaceAll("`", "")),
    );
    expect(text.textContent).not.toMatch(/^#|\*\*|`/m);
    expect(text.textContent).toContain(body.split(/\s+/).at(-1)!.replaceAll(/[`*]/g, ""));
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

it("plots the way to a claim only while the port clears for its site (B-063)", async () => {
  for (const cleared of [true, false]) {
    const onCmd = vi.fn();
    const app = makeApp();
    hold(app, { "port.operations/claims": claimsWith([ownClaim("ahuna", "C", 10, 40)]) });
    app.tacsim.trade.clearedVenues = cleared ? ["ahuna", "stickney"] : ["stickney"];
    render(TacsimPortModals, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
    const card = within(screen.getByLabelText("mining claims urgency summary"));
    const plot = card.queryByRole("button", { name: /^Plot / });
    expect(plot !== null).toBe(cleared);
    if (plot) {
      await fireEvent.click(plot);
      expect(onCmd).toHaveBeenLastCalledWith("+ship/plan ahuna");
    }
    document.body.innerHTML = "";
  }
}, 60_000);

const LOOP_CARDS = [
  "round-trip net profit circuits",
  "multi leg trade loop autopilot sequencer",
];
const LOOP_BUTTONS = /Queue Loop|Queue Round-Trip|Plot Circuit|Quote Leg 1/;

// Which ports a run may start for, the server says (B-002, unit CL.34). The rest of it is checked when it is filed whole.
describe("trade loops start only for a port that she can clear for (B-002)", () => {
  it("shows no loop card's run without such a port, and the same port data shows them all with it", async () => {
    await openAdvisor(vi.fn(), []);
    expect(screen.queryAllByLabelText("round-trip net profit circuits")).toHaveLength(0);
    expect(screen.queryAllByLabelText(/^triangle loop /)).toHaveLength(0);
    expect(screen.queryAllByRole("button", { name: LOOP_BUTTONS })).toHaveLength(0);
    document.body.innerHTML = "";

    await openAdvisor();
    for (const label of LOOP_CARDS) expect(screen.queryAllByLabelText(label).length).toBeGreaterThan(0);
    expect(screen.getByRole("button", { name: /^Queue Loop/ })).toBeTruthy();
    // Ceres -> Stickney -> Luna -> Ceres pays, and no ship clears from Stickney for Luna, nor from Luna for Ceres.
    expect(screen.queryAllByLabelText(/^triangle loop /)).toHaveLength(0);
  }, 60_000);

  it("offers a run to Luna only when she can clear for Luna, from any tab", async () => {
    const RUN_BUTTONS = /Queue Full Run|Load Plan|Queue Top Loop|Queue Round-Trip/;
    render(TacsimPortModals, { props: { app: makeApp("luna", ["commons"]), onCmd: vi.fn() } });
    expect(screen.getByRole("button", { name: /^Plot →/ })).toBeTruthy();
    expect(screen.queryAllByRole("button", { name: RUN_BUTTONS })).toHaveLength(0);
    await fireEvent.click(screen.getByRole("button", { name: /^Spreads \(/ }));
    expect(screen.queryAllByRole("button", { name: RUN_BUTTONS })).toHaveLength(0);
    document.body.innerHTML = "";

    render(TacsimPortModals, { props: { app: makeApp("luna"), onCmd: vi.fn() } });
    expect(screen.getByRole("button", { name: "Queue Full Run" })).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /^Spreads \(/ }));
    expect(screen.getAllByRole("button", { name: "Load Plan" }).length).toBeGreaterThan(0);
    document.body.innerHTML = "";
    const sailing = makeApp("luna");
    sailing.tacsim.activeModal = "sailing";
    render(TacsimPortModals, { props: { app: sailing, onCmd: vi.fn() } });
    expect(screen.getByRole("button", { name: /^Queue Backhaul/ })).toBeTruthy();
    expect(screen.getByRole("button", { name: /^Queue Top Loop/ })).toBeTruthy();
  }, 60_000);
});

describe("the voyage preflight clears nothing (B-027)", () => {
  it("shows the server's verdict, and opens the sailing window", async () => {
    const onCmd = await openAdvisor();
    const card = screen.getByLabelText("voyage preflight supply checklist");
    expect(card.textContent).toContain("[READY TO LEAVE]");
    await fireEvent.click(within(card).getByRole("button", { name: "Plan the Passage" }));
    expect(onCmd).not.toHaveBeenCalled();
    expect(document.body.textContent).toContain("Smelt & Route Advisor");
  });

  it("clears no departure on any other screen either", () => {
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
    expect(seen).toBeGreaterThan(55);
  });

  it("sends only reading commands from the advisor's check and stock buttons", async () => {
    const onCmd = await openAdvisor();
    const buttons = screen
      .getAllByRole("button")
      .filter((b) => /\bcheck\b|\bstock$/i.test((b.textContent ?? "").trim()));
    for (const b of buttons) await fireEvent.click(b);
    const sent = onCmd.mock.calls.map((c) => String(c[0]));
    expect(sent.filter((c) => !READS.test(c))).toEqual([]);
  }, 60_000);
});
