// @vitest-environment jsdom
// What the tracker says and where it leads by the server's own count: a payment that settles, a sale that every counter
// takes, an order at the works, and a quest that only waits to be handed in (plan PT9).
import { readFileSync } from "node:fs";

import { cleanup, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import type { RoomView } from "$lib/proto";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import {
  evaluateCheckpointLiveBadge,
  extractActiveTradeNeeds,
  GUIDED_TOUR_KEYS,
  resolveQuestPreflightDestination,
  resolveQuestShipTargetCompartment,
  TOUR_NEXT,
} from "$lib/stores/quests.svelte";
import { parseNeighborhoodPack } from "$lib/tacsim/spatial";
import QuestDialogModal from "./QuestDialogModal.svelte";
import QuestTrackerPanel from "./QuestTrackerPanel.svelte";
import RoomBand from "./RoomBand.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";
import TacsimSceneDeck from "./TacsimSceneDeck.svelte";

type Row = Record<string, unknown>;

const FREEPORT = "neighborhood.ceres_freeport";
const PACK = parseNeighborhoodPack(readFileSync(`../crates/tacsim/content/atlas/${FREEPORT}.json`, "utf8"), FREEPORT);
const [EXCHANGE, CHANDLERY, REGISTRY] = ["room.c07_exchange", "room.c08_chandlery", "room.c05_registry"] as const;

let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  server.app.tacsim.stationPack = PACK;
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const pass = async (): Promise<void> => {
  await tick();
  await vi.advanceTimersByTimeAsync(GATHER_MS + LATENCY_MS + 10);
  await tick();
};
const text = (): string => document.body.textContent!.replace(/\s+/g, " ");
const way = () => screen.queryByRole("button", { name: /^Walk → / });
const ID: Readonly<Record<string, string>> = { [EXCHANGE]: "#87", [CHANDLERY]: "#88", [REGISTRY]: "#85" };
function stand(room: string): void {
  server.app.tacsim.serverStationRoomEntry = room;
  server.app.quests.observeRoom({ id: ID[room], name: room } as RoomView);
}
const tracker = () => render(QuestTrackerPanel, { props: { app: server.app, onCmd: (line: string) => server.app.press(line) } });
const quests = (active: Row[], over: Row = {}): void =>
  void server.app.quests.applyFrame({ schema: 1, room_id: server.app.quests.roomId, active, available: [], completed: [], ...over });

function hold(qty: number, good = "industrial_parts"): void {
  const items = qty > 0 ? [{ good, label: good, qty, unit: "t", mass_kg: qty * 1_000 }] : [];
  const stowage = { cargo_kg: qty * 1_000, cargo_limit_kg: 100_000, tank_kg: 6_000, tank_limit_kg: 80_000, stores_days: 111, stores_limit_days: 180, items };
  server.app.tacsim.observePortTrade({
    enabled: true, venue: "ceres", listings: [],
    ship: { hull_id: "#411", hull_name: "Salt Moth", unit: "tacsim.unit.dray", docked: true, berth_state: "docked", port: "ceres_port", stowage },
  });
}

/** Step 8, whose sale the server leads to the Chandlery. */
const returnLoad = (progress: Row | null, over: Row = {}): Row => ({
  key: GUIDED_TOUR_KEYS[7], title: "A Return Load for Ceres", category: "guided", turn_in_name: "Ilse Oduya-Brandt",
  next_step: "Haul 20 tonnes", next_room_entry: CHANDLERY,
  checkpoints: [
    {
      id: "return_industrial_parts", title: "Haul 20 tonnes", instructions: "+ship/plan ceres", room_entry: CHANDLERY, also_rooms: [ID[EXCHANGE]],
      objective: { kind: "trade", commodity: "industrial_parts", quantity: 20, origin: "stickney", destination: "ceres" }, progress, ...over,
    },
  ],
});
const SIDE: Row = { key: "side.errand", title: "An Errand", category: "optional", next_step: "Look around", checkpoints: [{ id: "look", title: "Look around" }] };

it("a sale whose payment settles is no sale to do again", async () => {
  hold(0);
  stand(EXCHANGE);
  quests([returnLoad({ have: 0, need: 20, pending: 20, stage: "sell" }, { also_rooms: [] })]);
  tracker();
  render(RoomBand, { props: { app: server.app, onCmd: () => {} } });
  await pass();
  expect(text()).toContain("Next: Sold, payment settling...");
  expect(text()).not.toMatch(/\b0\/20\b/);
  expect(text()).not.toMatch(/Buy Cargo|Sell Cargo|Plan Ceres|Check Progress|Walk →/);
  expect(way()).toBeNull();

  // Nor does the deck of her ship, with a part of the goods aboard, or a voyage.
  quests([returnLoad({ have: 0, need: 20, pending: 15, stage: "sell" })]);
  const { active, trackedKey, trackedQuest } = server.app.quests;
  const aboard = { propellantKg: 6_000, provisionsCrewDays: 111, cargoLines: [{ good: "industrial_parts", label: "", qty: 5 }] };
  expect(resolveQuestShipTargetCompartment(active, trackedKey, "ceres", false, null, aboard)).toBeNull();
  expect(resolveQuestPreflightDestination(trackedQuest, "stickney")).toBeNull();

  // A part of it is counted, and the rest is aboard.
  hold(8);
  quests([returnLoad({ have: 12, need: 20, pending: 0, stage: "sell" }, { also_rooms: [] })]);
  await pass();
  expect(text()).toContain("[12/20 sold] [SELL HERE]");
  expect(text()).toContain("INDUSTRIAL PARTS: 8/8 u");
  expect(way()).not.toBeNull();
});

it("the quest log names no other counter while a payment settles", async () => {
  stand(EXCHANGE);
  const names = { next_room_name: "Co-op Chandlery" };
  quests([{ ...returnLoad({ have: 0, need: 20, pending: 20, stage: "sell" }), ...names }]);
  server.app.quests.openLog("active");
  render(QuestDialogModal, { props: { app: server.app, onCmd: () => {} } });
  await pass();
  const next = () => document.querySelector(".next-line")!.textContent;
  expect(next()).toBe("Next: Sold, payment settling...");
  quests([{ ...returnLoad({ have: 0, need: 20, pending: 0, stage: "sell" }), ...names }]);
  await pass();
  expect(next()).toContain("Co-op Chandlery");
});

it("a purchase whose payment settles is not to be made again", async () => {
  stand(EXCHANGE);
  const buying = (have: number, pending: number): Row => ({
    key: "side.metals", title: "Metals", category: "optional", next_step: "Buy 20 tonnes of metals", next_room_entry: EXCHANGE,
    checkpoints: [
      {
        id: "buy_metals", title: "Buy 20 tonnes of metals", instructions: "", room_entry: EXCHANGE,
        objective: { kind: "market_purchase", market: "ceres", commodity: "metals", quantity: 20 }, progress: { have, need: 20, pending },
      },
      {
        id: "deliver_metals", title: "Deliver 20 tonnes of metals", instructions: "", room_entry: "room.p07_receiving",
        objective: { kind: "trade", origin: "ceres", destination: "stickney", commodity: "metals", quantity: 20 },
        progress: { have, need: 20, pending, stage: "buy" },
      },
    ],
  });
  const wants = () => extractActiveTradeNeeds(server.app.quests.active, null).filter((need) => need.wantsBuy).map((need) => need.targetQuantity);
  tracker();
  quests([buying(0, 0)]);
  await pass();
  expect(text()).toMatch(/METALS: \d+\/20/);
  expect(wants()).toEqual([20, 20]);
  // All of it is agreed, also when a part of it is aboard.
  for (const [have, pending] of [[0, 20], [15, 5]] as const) {
    hold(have, "metals");
    quests([buying(have, pending)]);
    await pass();
    expect(text()).toContain("Next: Bought, payment settling...");
    expect(text()).not.toContain("METALS:");
    expect(wants()).toEqual([]);
  }
  // Ten are aboard and five on their way: five are left to buy.
  quests([buying(10, 5)]);
  expect(wants()).toEqual([15, 15]);
});

it("an older server is read as before", async () => {
  hold(20);
  stand(EXCHANGE);
  quests([returnLoad(null, { also_rooms: undefined })]);
  tracker();
  await pass();
  expect(text()).toContain("Haul 20 tonnes [SELL HERE]");
  expect(way()).not.toBeNull();
});

it("every counter of the port that takes the goods is the right one", async () => {
  hold(20);
  quests([returnLoad({ have: 0, need: 20, pending: 0, stage: "sell" })]);
  tracker();
  for (const [room, leads] of [[EXCHANGE, false], [CHANDLERY, false], [REGISTRY, true]] as const) {
    stand(room);
    await pass();
    expect(text()).toContain("[SELL HERE]");
    expect(way() !== null, room).toBe(leads);
  }
  expect(server.app.quests.nextGuidedOffer).toBeNull();
});

it("a step that only sells says so at its port, and its goods are stowed anywhere else", () => {
  const cp = {
    id: "sell_alloy", title: "Sell 16 t", instructions: "", roomEntry: CHANDLERY, roomName: "", checked: false, liveReady: false, detailText: null,
    objective: { kind: "market_sale", mode: "", commodity: "structural_alloys", quantity: 16, market: "ceres", recipe: "" },
  };
  const aboard = { cargoKg: 16_000, propellantKg: 0, provisionsCrewDays: 0, cargoLines: [{ good: "structural_alloys", label: "", qty: 16 }] };
  expect(evaluateCheckpointLiveBadge(cp, aboard, "ceres")?.label).toBe("[SELL HERE]");
  expect(evaluateCheckpointLiveBadge(cp, aboard, "stickney")?.label).toBe("[STOWED]");
});

const works = (progress: Row | null): Row => ({
  key: "quest.dov_milling", title: "Make your ore worth more", category: "optional", next_step: "Have 50 t of ore milled", next_room_entry: REGISTRY,
  checkpoints: [
    {
      id: "mill", title: "Have 50 t of ore milled", instructions: "Mine at +ship/plan ahuna, then +works/order metals 5", room_entry: REGISTRY,
      objective: { kind: "works_order", market: "ceres", recipe: "metals", runs: 5 }, progress,
    },
    {
      id: "sell_alloy", title: "Sell 16 t", instructions: "", room_entry: EXCHANGE,
      objective: { kind: "market_sale", market: "ceres", commodity: "structural_alloys", quantity: 16 },
    },
  ],
});

it("an order at the works says what to do now, and its button opens the works desk", async () => {
  const order = { recipe: "metals", quantity: 5, closed: null, bill: [] };
  const industry = server.frames["port.industry"]!;
  // Alloy that is aboard already is not yet the business of the quest.
  hold(16, "structural_alloys");
  stand(REGISTRY);
  tracker();
  const show = async (stage: string, pending: number, row: Row | null): Promise<string> => {
    industry["orders"] = { rows: row ? [{ ...order, ...row }] : [] };
    server.change("port.industry/orders");
    quests([works({ have: 0, need: 5, pending, stage })]);
    await pass();
    return text();
  };
  expect(await show("order", 0, null)).toContain("Next: Order 5 runs of metal ore milling");
  expect(text()).not.toMatch(/STRUCTURAL ALLOYS|Ahuna/);
  expect(await show("supply", 5, { phase: "booked", bill: [{ good: "metal_ore", shortfall: 18 }] })).toContain("Next: Bring 18 t of metal ore to the works");
  const asked = industry["now_ic"] as number;
  server.app.quests.clock.read(asked, 1);
  expect(await show("working", 5, { phase: "running", progress_units: 9, total_units: 10 })).toMatch(/The works is busy: ready in 2:\d\d/);
  await vi.advanceTimersByTimeAsync(120_000);
  await tick();
  expect(text()).toMatch(/The works is busy: ready in 0:\d\d/);
  expect(await show("collect", 5, { phase: "delivered" })).toContain("Next: Collect 20 t of metals");
  // The server's own line stands where it says something else, such as to record what is done.
  quests([{ ...works({ have: 0, need: 5, pending: 0, stage: "order" }), next_step: "Record this step (+quest/check)" }]);
  await pass();
  expect(text()).toContain("Next: Record this step (+quest/check)");

  await show("order", 0, null);
  render(TacsimPortModals, { props: { app: server.app, onCmd: (line: string) => server.app.press(line) } });
  screen.getByRole("button", { name: "Open the Works" }).click();
  await pass();
  expect(screen.getByRole("region", { name: "works and yard" })).toBeTruthy();
  expect(server.asked).toContainEqual({ feed: "port.industry", params: { sections: ["recipes"], recipe: "metals", quantity: 5 } });
  expect(server.commands).toEqual([]);
});

it("the bar of a counter room has the button of the works in gold", async () => {
  hold(0);
  render(TacsimSceneDeck, { props: { app: server.app, onCmd: (line: string) => server.app.press(line) } });
  for (const room of [EXCHANGE, CHANDLERY]) {
    const ambient = { atlas: { pack: FREEPORT, entry: room, surface: "station" } };
    server.deliver("room", { id: ID[room], name: room, desc: [], contents: [], exits: [], ambient });
    quests([works({ have: 0, need: 5, pending: 0, stage: "order" })]);
    await pass();
    expect(screen.getByRole("button", { name: /\[Q\] Open the Works/ }), room).toBeTruthy();
    quests([SIDE]);
    await pass();
    expect(text(), room).not.toContain("Open the Works");
  }
  quests([works({ have: 0, need: 5, pending: 0, stage: "order" })]);
  await pass();
  screen.getByRole("button", { name: /\[Q\] Open the Works/ }).click();
  expect(server.app.tacsim.wantsDesk).toBe("works");
});

it("the works of another port are a voyage away, and those of this one a walk", async () => {
  hold(0);
  stand(EXCHANGE);
  quests([works({ have: 0, need: 5, pending: 0, stage: "order" })]);
  tracker();
  await pass();
  expect(way()).not.toBeNull();
  expect(text()).not.toContain("Open the Works");
  const { quests: store } = server.app;
  expect(store.activeDestinationPort?.portId).toBe("ceres");
});

it("a side quest does not take the tracker from the tour, nor hide what waits to be handed in", async () => {
  const offer = { ...SIDE, giver_id: "#5", giver_name: "Wren", accept_cmd: "+quest/accept #5=tok" };
  const ready = { ...returnLoad(null, { live_ready: true }), next_room_entry: REGISTRY, next_step: "Turn in" };
  const { quests: store } = server.app;
  const done = { completed: GUIDED_TOUR_KEYS.slice(0, 7).map((key) => ({ key, title: key })) };
  stand(EXCHANGE);
  quests([returnLoad(null)], { ...done, available: [offer] });
  quests([returnLoad(null), SIDE], done);
  expect(store.trackedQuest?.key).toBe(GUIDED_TOUR_KEYS[7]);

  // The player follows it all the same.
  store.track("side.errand");
  quests([ready, SIDE], done);
  tracker();
  await pass();
  const line = "Ready to hand in: A Return Load for Ceres (Ilse Oduya-Brandt)";
  for (const room of [EXCHANGE, CHANDLERY]) {
    stand(room);
    await pass();
    expect(text()).toContain(line);
    expect(way()).toBeNull();
  }
  screen.getByRole("button", { name: new RegExp("^\\[\\?\\] Ready to hand in") }).click();
  await pass();
  expect(store.trackedQuest?.key).toBe(GUIDED_TOUR_KEYS[7]);
  expect(way()?.title).toContain("Registry");
  expect(text()).not.toContain("Ready to hand in");

  // An offer that is accepted beside another side quest is followed as before.
  store.track("side.errand");
  const second = { ...offer, key: "side.second", title: "Second" };
  quests([ready, SIDE], { ...done, available: [second] });
  quests([ready, SIDE, { ...SIDE, key: "side.second" }], done);
  expect(store.trackedQuest?.key).toBe("side.second");

  // Between two steps of the tour the tracker is on none of them, and hides none that is done.
  const errand = { ...SIDE, turn_in_name: "Wren", checkpoints: [{ id: "look", title: "Look around", live_ready: true }] };
  quests([errand], done);
  store.track(TOUR_NEXT);
  await pass();
  expect(store.trackedQuest).toBeNull();
  expect(text()).toContain("Ready to hand in: An Errand (Wren)");
});
