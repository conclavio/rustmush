// @vitest-environment jsdom
// Steps 7 and 8 of the guided tour, a haul to Stickney Yards and one back: what a pilot is shown and led to (plan PT8).
import { readFileSync } from "node:fs";

import { cleanup, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { withOrders } from "$lib/fixtures/bridgeOrders";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GUIDED_TOUR_KEYS, resolveStowageObjectiveRoom } from "$lib/stores/quests.svelte";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import ChartScreen from "./ChartScreen.svelte";
import QuarryScreen from "./QuarryScreen.svelte";
import QuestTrackerPanel from "./QuestTrackerPanel.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";
import TacsimSceneDeck from "./TacsimSceneDeck.svelte";

type Row = Record<string, unknown>;

beforeEach(() => vi.useFakeTimers());
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const pass = async (): Promise<void> => {
  await tick();
  await vi.advanceTimersByTimeAsync(GATHER_MS + LATENCY_MS + 10);
  await tick();
};

const [STEP_7, STEP_8] = [GUIDED_TOUR_KEYS[6]!, GUIDED_TOUR_KEYS[7]!];
const JONAS = { giver_id: "#331", giver_name: "Jonas", turn_in_id: "#331", turn_in_name: "Jonas" };
const done = (steps: number): Row[] => GUIDED_TOUR_KEYS.slice(0, steps).map((key) => ({ key, title: key }));
const FIRST_READINGS: Row = {
  key: "quest.qureshi_first_readings", title: "Wide first, then close", category: "optional", next_step: "Complete an ordinary surface scan",
  checkpoints: [{ id: "scan", title: "Scan", instructions: "+tv/1 scan go", checked: false, live_ready: false }],
};
const objective = { mode: "", commodity: "metals", quantity: 60 };
/** Step 7. The purchase is not recorded: the server names its room, at Ceres. */
const METALS: Row = {
  key: STEP_7, title: "Metals Down the Corridor", category: "guided", next_step: "Buy 60 tonnes of metals", next_room_entry: "room.c07_exchange",
  finish_cmd: "+quest/finish #331=tok", ...JONAS,
  checkpoints: [
    {
      id: "buy_metals", title: "Buy 60 tonnes of metals", instructions: "+market/buy metals 60 go", room_entry: "room.c07_exchange",
      checked: false, live_ready: false, objective: { ...objective, kind: "market_purchase" },
    },
    {
      id: "deliver_metals", title: "Deliver 60 tonnes of metals", instructions: "+ship/plan stickney", room_entry: "room.p07_receiving",
      checked: false, live_ready: false, objective: { ...objective, kind: "trade" },
    },
  ],
};
const RETURN_OFFER: Row = {
  key: STEP_8, title: "A Return Load for Ceres", category: "guided", ...JONAS, accept_cmd: "+quest/accept #331=tok", checkpoints: [],
};
const RETURN_LOAD: Row = {
  ...RETURN_OFFER, next_step: "Haul 20 tonnes of industrial parts",
  checkpoints: [
    {
      id: "return_industrial_parts", title: "Haul 20 tonnes", instructions: "+ship/plan ceres", room_entry: "room.c08_chandlery",
      checked: false, live_ready: false, objective: { ...objective, kind: "trade", commodity: "industrial_parts", quantity: 20 },
    },
  ],
};

const frame = (active: Row[], over: Row = {}): Row => ({
  schema: 1, room_id: "#90", room_name: "Receiving", active, available: [], completed: done(6), ...over,
});

const hold = (qty: number): Row => ({
  cargo_kg: qty * 1_000, cargo_limit_kg: 100_000, tank_kg: 6_000, tank_limit_kg: 80_000, stores_days: 111, stores_limit_days: 180,
  items: qty > 0 ? [{ good: "metals", label: "Metals", qty, unit: "t", mass_kg: qty * 1_000 }] : [],
});

/** The deck of her bridge, with the pilot aboard. The first look at it is that of the login. */
function bridge(server: RecordedServer, port: string | null, room = "bridge"): void {
  server.deliver("room", {
    id: room === "bridge" ? "#201" : "#202", name: `Salt Moth — ${room}`, desc: [], contents: [], exits: [],
    ambient: {
      tacsim: {
        mode: "interior", hull_id: "#411", hull_name: "Salt Moth", unit: "tacsim.unit.dray", room,
        docked: port !== null, settled_pad: false, port,
      },
    },
  });
}

function ship(server: RecordedServer, over: Row): void {
  server.app.tacsim.observePortTrade({
    enabled: true, venue: null, listings: [],
    ship: { hull_id: "#411", hull_name: "Salt Moth", unit: "tacsim.unit.dray", docked: false, berth_state: "under_way", stowage: hold(76), ...over },
  });
}
const AT_STICKNEY: Row = { docked: true, berth_state: "docked", port: "stickney_port", port_name: "Stickney Yards", voyage: null };

const tracker = (server: RecordedServer) =>
  render(QuestTrackerPanel, { props: { app: server.app, onCmd: (line: string) => server.app.press(line) } }).container;
const deck = (server: RecordedServer) =>
  render(TacsimSceneDeck, { props: { app: server.app, onCmd: (line: string) => server.app.press(line) } }).container;

describe("the next step of the tour comes before an optional quest", () => {
  it("in the tracker, from the turn-in of a step until the next one is done", async () => {
    const server = new RecordedServer();
    const { quests } = server.app;
    quests.applyFrame(frame([METALS, FIRST_READINGS]));
    const panel = tracker(server);
    expect(quests.trackedQuest?.key).toBe(STEP_7);

    // Jonas took the goods, and offers the way back.
    quests.applyFrame(frame([FIRST_READINGS], { available: [RETURN_OFFER], completed: done(7) }));
    await tick();
    expect(panel.textContent).toContain("Jonas offers: A Return Load for Ceres");
    expect(panel.textContent).not.toContain("ordinary surface scan");
    expect(quests.activeTradeNeeds).toEqual([]);
    // In another room the way leads back to him, also past somebody else who offers something.
    const errand = { key: "side.errand", title: "An Errand", category: "optional", giver_id: "#5", giver_name: "Wren" };
    for (const available of [[], [errand]]) {
      quests.applyFrame(frame([FIRST_READINGS], { available, completed: done(7) }));
      await tick();
      expect(quests.nextGuidedOffer?.key).toBe(STEP_8);
      expect(panel.textContent).toContain("Next Guided (8/8):");
      expect(panel.textContent?.includes("1 offer here")).toBe(available.length > 0);
      expect(panel.textContent).toContain("Quest Log (1)");
    }
    quests.applyFrame(frame([FIRST_READINGS, RETURN_LOAD], { completed: done(7) }));
    expect(quests.trackedQuest?.key).toBe(STEP_8);

    // With the tour done the other quest is all that is left.
    quests.applyFrame(frame([FIRST_READINGS], { completed: done(8) }));
    expect(quests.trackedQuest?.key).toBe(FIRST_READINGS["key"]);
  });

  it("until the player picks the other one, and it is a press away", () => {
    const { quests } = new RecordedServer().app;
    quests.applyFrame(frame([FIRST_READINGS]));
    expect([quests.trackedQuest, quests.nextGuidedOffer?.key]).toEqual([null, STEP_7]);
    quests.track(FIRST_READINGS["key"] as string);
    quests.applyFrame(frame([FIRST_READINGS]));
    expect([quests.trackedQuest?.key, quests.nextGuidedOffer]).toEqual([FIRST_READINGS["key"], null]);
    quests.cycleTracked();
    expect([quests.trackedQuest, quests.nextGuidedOffer?.key]).toEqual([null, STEP_7]);
    // Who accepts the step goes on with it.
    quests.track(FIRST_READINGS["key"] as string);
    quests.applyFrame(frame([FIRST_READINGS, METALS]));
    expect(quests.trackedQuest?.key).toBe(STEP_7);
  });

  it("until the player accepts the other one, from whichever window", () => {
    const { app } = new RecordedServer();
    const offer = { ...FIRST_READINGS, ...JONAS, accept_cmd: "+quest/accept #331=readings", checkpoints: [] };
    app.quests.applyFrame(frame([], { available: [offer], completed: done(7) }));
    app.press(offer.accept_cmd);
    // The next frame can be about something else.
    app.quests.applyFrame(frame([], { available: [offer], completed: done(7) }));
    app.quests.applyFrame(frame([FIRST_READINGS], { completed: done(7) }));
    expect(app.quests.trackedQuest?.key).toBe(FIRST_READINGS["key"]);
  });

  it("and not for a player who has not begun the tour", () => {
    const { quests } = new RecordedServer().app;
    quests.applyFrame(frame([FIRST_READINGS], { completed: [] }));
    expect(quests.trackedQuest?.key).toBe(FIRST_READINGS["key"]);
  });
});

it("opens what the same person offers next, whichever button turned the quest in", () => {
  const { app, commands } = new RecordedServer();
  app.quests.applyFrame(frame([{ ...METALS, can_finish_now: true }]));
  app.press("+quest/finish #331=tok");
  expect(commands).toEqual(["+quest/finish #331=tok"]);
  app.quests.applyFrame(frame([], { available: [RETURN_OFFER], completed: done(7) }));
  expect([app.quests.dialogOpen, app.quests.dialogQuestKey]).toEqual([true, STEP_8]);
});

describe("at the port of sale", () => {
  async function docked(qty = 76) {
    const server = new RecordedServer();
    bridge(server, "stickney_port");
    ship(server, { ...AT_STICKNEY, stowage: hold(qty) });
    server.app.quests.applyFrame(frame([METALS]));
    await pass();
    return server;
  }

  it("the badge says to sell, and the way leads out and to the room of the sale", async () => {
    const server = await docked();
    const panel = tracker(server);
    await pass();
    expect(panel.textContent).toContain("Deliver 60 tonnes of metals [SELL HERE]");
    expect(panel.textContent).not.toContain("[LOADED -> SAIL]");
    // Also from the seat at the helm, where the ship docks.
    for (const seated of [false, true]) {
      server.app.tacsim.seatedAtBridgeHelm = seated;
      await tick();
      expect(screen.getByRole("button", { name: /^Walk → / }).title).toMatch(/to .*Airlock/);
    }
    const { active, trackedKey } = server.app.quests;
    const { stowage } = server.app.tacsim.trade;
    const room = (port: string, aboard = stowage) => resolveStowageObjectiveRoom(active, trackedKey, aboard, port);
    expect(room("stickney")).toBe("room.p07_receiving");
    expect(room("ceres")).not.toBe("room.p07_receiving");
    // With nothing aboard there is nothing to sell.
    expect(room("stickney", { ...stowage, cargoLines: [] })).toBeNull();
  });

  it("the badge of a ship that is still at Ceres says to sail", async () => {
    const server = new RecordedServer();
    bridge(server, "ceres_port");
    ship(server, { ...AT_STICKNEY, port: "ceres_port", port_name: "Ceres Freeport" });
    server.app.quests.applyFrame(frame([METALS]));
    expect(tracker(server).textContent).toContain("[LOADED -> SAIL]");
  });

  it("the way out goes to the airlock first, for the lock lets nobody out from the bridge", async () => {
    const server = await docked();
    server.app.press("+ship/leave");
    expect(server.commands.at(-1)).toBe("+ship/leave");
    expect(server.commands.length).toBeGreaterThan(1);
    server.commands.length = 0;
    bridge(server, "stickney_port", "airlock");
    server.app.press("+ship/leave");
    expect(server.commands).toEqual(["+ship/leave"]);
  });

  it("the card of the arrival is there after a login too, and goes when it is dismissed", async () => {
    const server = await docked();
    server.app.tacsim.view3dOpen = true;
    server.app.tacsim.seatedAtBridgeHelm = true;
    const view = deck(server);
    await pass();
    expect(view.querySelector('[aria-label="voyage arrival handoff"]')?.textContent).toContain("Docked at Stickney Yards");
    server.app.tacsim.dismissRecentArrival();
    await tick();
    expect(view.querySelector('[aria-label="voyage arrival handoff"]')).toBeNull();
    // The way out stays on the bar of the helm.
    const out = screen.getByRole("button", { name: /\[Q\] Step Ashore/ });
    expect(server.commands).toEqual([]);
    out.click();
    expect(server.commands.at(-1)).toBe("+ship/leave");
  });

  it("there is no such card where she lay before, nor for one who walks aboard", async () => {
    const server = new RecordedServer();
    bridge(server, "ceres_port");
    ship(server, { ...AT_STICKNEY, port: "ceres_port", port_name: "Ceres Freeport" });
    server.app.quests.applyFrame(frame([METALS]));
    server.app.tacsim.view3dOpen = true;
    const view = deck(server);
    await pass();
    expect(view.querySelector('[aria-label="voyage arrival handoff"]')).toBeNull();
  });
});

describe("while a payment settles", () => {
  const words = (view: Element, at: string) => view.querySelector(at)?.textContent?.replace(/\s+/g, " ") ?? null;
  const CHIP = ".quest-dest-chip";
  const CARD = '[aria-label="active quest destination"]';

  function draw(server: RecordedServer) {
    server.app.chart.applyKeyframe(JSON.parse(readFileSync("src/lib/fixtures/chart/sky_chart.json", "utf8")));
    const props = { app: server.app, onCmd: (line: string) => server.app.press(line) };
    return { helm: deck(server), chart: render(ChartScreen, { props }).container, quarry: render(QuarryScreen, { props }).container };
  }

  it("no screen calls the ship ready to sail with goods that are not aboard, nor shows the trade of another quest", async () => {
    const server = new RecordedServer();
    bridge(server, "ceres_port");
    ship(server, { ...AT_STICKNEY, port: "ceres_port", port_name: "Ceres Freeport", stowage: hold(0) });
    const metals = (pending: number): Row => ({
      ...METALS,
      checkpoints: (METALS["checkpoints"] as Row[]).map((step) => ({ ...step, progress: { have: 0, need: 60, pending, stage: "buy" } })),
    });
    const show = async (pending: number) => {
      server.app.quests.applyFrame(frame([metals(pending), RETURN_LOAD]));
      server.app.quests.track(STEP_7);
      await pass();
    };
    const { helm, chart } = draw(server);
    server.app.tacsim.openModal("trade");
    render(TacsimPortModals, { props: { app: server.app, onCmd: () => {} } });
    const trade = () => words(document.body, '[aria-label="active quest trade guidance"]');
    await show(0);
    expect(words(helm, CHIP)).toContain("[CARGO MISSING]");
    expect(words(chart, CARD)).toContain("[CARGO MISSING]");
    expect(trade()).toContain("60 × METALS");
    await show(60);
    expect(words(helm, CHIP)).toBeNull();
    expect(words(chart, CARD)).toBeNull();
    expect(trade()).toBeNull();
    expect(server.app.quests.activeTradeNeeds).toEqual([]);
    // Ten are not agreed yet, and those are asked for.
    await show(50);
    expect(trade()).toContain("10 × METALS");
  });

  it("nor does a mining quest lead home with ore that is sold", async () => {
    const server = new RecordedServer();
    bridge(server, "stickney_port");
    ship(server, { ...AT_STICKNEY, stowage: { ...hold(0), items: [{ good: "carbon_ore", label: "Carbon ore", qty: 5, unit: "t", mass_kg: 5_000 }] } });
    const ore = (pending: number): Row => ({
      key: "side.ore", title: "Ore", category: "optional", next_step: "Sell 9 tonnes", next_room_entry: "room.c07_exchange",
      checkpoints: [
        { id: "mine", title: "Mine", instructions: "", checked: true, live_ready: true, objective: { ...objective, kind: "surface_mine", commodity: "carbon_ore", quantity: 9 } },
        {
          id: "sell", title: "Sell 9 tonnes", instructions: "", checked: false, live_ready: false,
          objective: { ...objective, kind: "market_sale", commodity: "carbon_ore", quantity: 9 }, progress: { have: 0, need: 9, pending },
        },
      ],
    });
    const { helm, chart, quarry } = draw(server);
    const home = () => {
      // The row of the port itself is there for everybody.
      server.app.paletteQuery("/");
      const lines = server.app.paletteEntries.flatMap(({ questAction: act }) => (act?.key === "side.ore" ? [act.command] : []));
      return [words(helm, CHIP) !== null, words(chart, CARD) !== null, /Return: Ceres/.test(quarry.textContent!), lines.includes("+ship/plan ceres")];
    };
    for (const [pending, leads] of [[0, true], [4, false]] as const) {
      server.app.quests.applyFrame(frame([ore(pending)], { completed: [] }));
      await pass();
      expect(home()).toEqual([leads, leads, leads, leads]);
    }
  });
});

it("the autopilot goes on to the port that she was bound for, until the pilot picks another", async () => {
  const server = new RecordedServer();
  bridge(server, null);
  const voyage = { destination: "Stickney Yards", origin: "Ceres Freeport", status: "under_way", progress_permille: 300 };
  ship(server, { voyage });
  const { tacsim } = server.app;
  tacsim.view3dOpen = true;
  tacsim.sitAtBridgeHelm();
  const view = deck(server);
  // She is taken off her passage.
  ship(server, { voyage, berth_state: "free_flight" });
  tacsim.observeSpaceCockpit(withOrders({ bridge: {}, orders: [] }));
  await pass();
  const strip = [...view.querySelectorAll("button")].find((node) => /Tactical/.test(node.textContent ?? ""));
  if (strip?.getAttribute("aria-expanded") === "false") strip.click();
  await tick();
  // Which ended her voyage, so it was asked for twice, by the button and by its key.
  server.commands.length = 0;
  screen.getByRole("button", { name: "Decouple" }).click();
  expect(server.commands).toEqual([]);
  expect(server.app.twice.waiting?.names).toContain("takes her off her passage");
  screen.getByRole("button", { name: "Decouple" }).click();
  expect(server.commands).toEqual(["+helm/decouple"]);
  const picks = screen.getByLabelText("free-flight autopilot destination") as HTMLSelectElement;
  expect(picks.value).toBe("stickney");
});
