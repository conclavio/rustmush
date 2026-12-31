// @vitest-environment jsdom
// A pilot with a full hold of ore, on a charter, whose quest asks for sixty tonnes of metals (plan PT7).

import { render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import { BOUGHT_BEFORE, NOT_RECORDED } from "$lib/tacsim/fullHold";
import { purchaseUnrecorded, questPurchase } from "$lib/tacsim/questPurchase";
import QuestDialogModal from "./QuestDialogModal.svelte";
import QuestTrackerPanel from "./QuestTrackerPanel.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";

type Json = Record<string, unknown>;

const STAYS = "Cargo on a Co-op charter is sold from the ship, so the Co-op gets its share. It cannot go into a locker.";
const IN_THE_WAY = "No room: 25 t more to buy, 14 t free. Sell 51 t of metal ore here first (70.00cr/t).";

let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  const [metals] = stowage()["items"] as Json[];
  const item = (good: string, label: string, qty: number, bid_here: Json | null) => ({
    ...metals, good, label, qty, movable_qty: qty, total_mass_kg: qty * 1_000, total_volume_l: qty * 400, cost_source: "mined", bid_here,
  });
  const bid = (listing: number, minor: number, qty: number) => ({
    listing, qty, unit_price_minor: minor, net_unit_minor: minor, price_text: `${minor / 100}.00cr`,
  });
  Object.assign(stowage(), {
    cargo_kg: 86_000,
    cargo_l: 34_400,
    stays_aboard: STAYS,
    items: [
      { ...item("metals", "metal concentrate", 35, null), cost_source: "purchased" },
      item("metal_ore", "metal ore, run-of-mine", 51, bid(1, 7_000, 240)),
    ],
  });
  // The bid for the ore is the oldest of the board, behind three further pages.
  const [row] = trade()["listings"] as Json[];
  server.behind = Array.from({ length: 50 }, (_, i) => ({ ...row, id: 8 - i / 100, good: "carbon_ore", good_label: "carbon ore" }));
  server.behind = server.behind.map((old, i) => ({ ...old, id: i + 1 }));
  for (const listing of trade()["listings"] as Json[]) listing["id"] = (listing["id"] as number) + 100;
  trade()["next_after"] = 109;
  Object.assign(server.behind[0]!, {
    side: "bid", good: "metal_ore", good_label: "metal ore, run-of-mine", available_qty: 240, wanted_qty: 240, unit_price_minor: 7_000,
    price_text: "70.00cr",
  });
  applyQuest({});
});
afterEach(() => vi.useRealTimers());

/** `bought` is what the server says of the first step, the purchase. With null the quest has no such step. */
function applyQuest(bought: Json | null) {
  const step = (id: string, kind: string, room_entry: string) => ({
    id, title: `${id} 60 metals`, instructions: "", room_entry, room_name: "", checked: false, live_ready: false,
    objective: { kind, mode: "", commodity: "metals", quantity: 60 },
  });
  const buys = bought ? [{ ...step("buy_metals", "market_purchase", "room.c07_exchange"), ...bought }] : [];
  server.app.quests.applyFrame({
    active: [
      {
        key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", title: "Metals Down the Corridor", next_step: "Buy metals",
        checkpoints: [...buys, step("deliver_metals", "trade", "room.p07_receiving")],
      },
    ],
  });
}

const trade = () => server.frames["port.trade"]!;
const stowage = () => (trade()["ship"] as Json)["stowage"] as Json;
const pass = async (times = 1) => {
  for (let i = 0; i < times; i += 1) {
    await tick();
    vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
    await tick();
  }
};
const text = () => document.body.textContent!.replace(/\s+/g, " ");
const button = (name: string | RegExp) => screen.getByRole<HTMLButtonElement>("button", { name });
const pages = () => server.asked.filter(({ feed, params }) => feed === "port.trade" && "after" in params).map(({ params }) => params["after"]);

/** With `null` it opens on the whole port, and else on the shop with the quest's good. */
async function open(kind: "trade" | "inventory", shop?: null) {
  server.app.tacsim.openModal(kind, shop);
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  await pass(6);
}

it("reads the whole board one page after another, and puts the bids for what is aboard first", async () => {
  await open("trade");
  expect(pages()).toEqual([109, 31, 11]);
  expect(screen.queryByRole("button", { name: "Load More Listings" })).toBeNull();
  const bids = [...document.querySelectorAll(".tcol")][1]!;
  expect(bids.querySelector(".lrow")!.textContent).toContain("metal ore");

  // A change begins again with the first page, and asks for no page twice.
  server.asked.length = 0;
  server.change("port.trade/listings");
  await pass(6);
  expect(pages()).toEqual([109, 31, 11]);
});

it("reads no more than a hundred by itself, and says that there are more", async () => {
  server.behind = Array.from({ length: 150 }, (_, i) => ({ ...server.behind[1]!, id: i + 1 }));
  trade()["next_after"] = 151;
  for (const listing of trade()["listings"] as Json[]) listing["id"] = (listing["id"] as number) + 100;
  await open("trade", null);
  const count = () => server.app.tacsim.trade.asks.length + server.app.tacsim.trade.bids.length;
  const read = count();
  expect(read).toBe((trade()["listings"] as Json[]).length + 80);
  button("In Hold").click();
  await tick();
  expect(text()).toMatch(/Port Asks \(Buy Into Hold\) \(\d+\/\d+\+\)/);
  button("Load More Listings").click();
  await pass(3);
  expect(count()).toBe(read + 20);
});

it("sells the ore from the hold into the bid of this port, whatever page it is on", async () => {
  server.behind = [];
  await open("trade");
  const hold = screen.getByLabelText("your hold and credits");
  expect(hold.textContent).toContain("Sells here: 70.00cr/t");
  within(hold).getByRole("button", { name: /^Sell All/ }).click();
  expect(server.commands).toEqual(["+market/sell 1=all"]);
});

it("does not sell a good that the server says no bid takes, though an old board has one", async () => {
  (stowage()["items"] as Json[])[1]!["bid_here"] = null;
  await open("trade");
  const hold = screen.getByLabelText("your hold and credits");
  expect(within(hold).queryByRole("button", { name: /^Sell/ })).toBeNull();
  // The best price can be that of this port.
  const quote = (venue: string, minor: number, is_current_port: boolean) => ({
    venue, port_id: venue, port_name: venue, best_bid_minor: minor, best_bid_text: `${minor / 100}cr`, best_bid_qty: 90, is_current_port,
  });
  const by_good = { metal_ore: [quote("ceres", 3_200, true), quote("titan", 1_200, false)] };
  trade()["market_bulletins"] = { ...(trade()["market_bulletins"] as Json), by_good };
  server.change("port.trade/market_bulletins");
  await pass();
  expect(hold.textContent).toContain("Best port bid: ceres 32cr");
});

it("says why a purchase cannot work, and sets what can be bought", async () => {
  await open("trade");
  expect(screen.getByLabelText("active quest trade guidance").textContent).toContain(IN_THE_WAY);
  button("Set Quest Qty (14)").click();
  await tick();
  const metals = () => [...document.querySelectorAll<HTMLElement>(".lrow")].find((row) => row.textContent!.includes("metal concentrate"))!;
  const buy = () => within(metals()).getByRole<HTMLButtonElement>("button", { name: /^Buy \d+ t$/ });
  expect(buy().disabled).toBe(false);
  within(metals()).getByRole("button", { name: /^Increase/ }).click();
  await tick();
  expect(buy().disabled).toBe(true);
  expect(metals().textContent).toContain("Room for 14 t");
  // Fourteen fit, and the money pays for ten.
  Object.assign(trade(), { balance_minor: 200_000, balance_text: "2000.00cr" });
  server.change("port.trade/balance");
  await pass(2);
  button("Set Quest Qty (10)").click();
  await tick();
  expect(buy().disabled).toBe(false);
  within(metals()).getByRole("button", { name: /^Increase/ }).click();
  await tick();
  expect(metals().textContent).toContain("Short 200 cr");
});

it("shows why the cargo of a charter stays aboard, with the sale in place of the locker", async () => {
  await open("inventory");
  expect(text()).toContain("Sells here: 70.00cr/t");
  expect(text()).not.toContain("metal_ore");
  button("Sell 51 t").click();
  expect(server.commands).toEqual(["+market/sell 1=all"]);

  const locker = trade()["locker"] as Json;
  Object.assign(locker, { open: true, vault_id: 77, items: [{ ...(stowage()["items"] as Json[])[0]!, qty: 4, movable_qty: 4 }] });
  server.change("port.trade/ship");
  server.app.tacsim.requestPortTrade();
  await pass(2);
  button(/^Port Locker/).click();
  await tick();
  expect(text()).toContain(STAYS);
  expect(screen.queryByRole("button", { name: /^Store|^Stow|Charter Locked/ })).toBeNull();
  expect(button("Sell 51 t").disabled).toBe(false);
  // What is in the locker still comes into the hold.
  expect(button(/Load 1/).disabled).toBe(false);

  Object.assign(locker, { open: false, vault_id: null, items: [] });
  server.app.tacsim.requestPortTrade();
  await pass(2);
  expect(text()).toContain(STAYS);
  expect(button("Open Port Locker").className).toContain("ghost");
});

it("asks for no purchase at the port where the quest sells", () => {
  const need = {
    questTitle: "", checkpointTitle: "", commoditySlug: "metals", targetQuantity: 60, wantsBuy: true, wantsSell: true, roomEntry: "room.p07_receiving",
  };
  const { trade, goodsById } = server.app.tacsim;
  // Forty of the sixty are sold.
  const hold = { ...trade.stowage, cargoLines: [{ good: "metals", label: "metal concentrate", qty: 20, unit: "t", massKg: 20_000 }] };
  expect(questPurchase(need, hold, trade, goodsById, "stickney")).toBeNull();
  expect(questPurchase(need, hold, trade, goodsById, "ceres")).toMatchObject({ qty: 40, unit: "t" });
});

it("tells in the quest tracker what is in the way, until it is sold", async () => {
  const atlas = (entry: string) => ({ atlas: { pack: "neighborhood.ceres_freeport", entry, surface: "station" } });
  const room = (id: string, entry: string) => server.deliver("room", { id, name: "A room", desc: [], contents: [], exits: [], ambient: atlas(entry) });
  room("#105", "room.c07_exchange");
  render(QuestTrackerPanel, { props: { app: server.app, onCmd: () => {} } });
  // Nobody has said what is in the hold, so the tracker asks.
  await pass(2);
  expect(screen.getByLabelText("What is in the way").textContent).toBe(IN_THE_WAY);
  Object.assign(stowage(), { cargo_kg: 35_000, items: [(stowage()["items"] as Json[])[0]] });
  server.change("port.trade/ship");
  await pass(2);
  expect(screen.queryByLabelText("What is in the way")).toBeNull();
});

/** The tracker in the exchange hall, with no board open. */
function renderTracker() {
  const ambient = { atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c07_exchange", surface: "station" } };
  server.deliver("room", { id: "#105", name: "A room", desc: [], contents: [], exits: [], ambient });
  render(QuestTrackerPanel, { props: { app: server.app, onCmd: () => {} } });
}

async function track() {
  renderTracker();
  await pass(2);
  return screen.getByLabelText("What is in the way").textContent;
}

it("never says to sell what the quest has the player buy", async () => {
  const [metals, ore] = stowage()["items"] as Json[];
  Object.assign(metals!, { qty: 45, movable_qty: 45, total_mass_kg: 45_000, bid_here: { ...(ore!["bid_here"] as Json), listing: 2 } });
  Object.assign(ore!, { qty: 41, movable_qty: 41, total_mass_kg: 41_000 });
  expect(await track()).toBe("No room: 15 t more to buy, 14 t free. Sell 41 t of metal ore here first (70.00cr/t).");
});

it("tells in the tracker how much money is short, also when the offer is not on the first page", async () => {
  const rows = trade()["listings"] as Json[];
  trade()["listings"] = rows.filter((row) => row["good"] !== "metals");
  Object.assign(trade(), { balance_minor: 200_000, balance_text: "2000.00cr" });
  Object.assign(stowage(), { cargo_kg: 35_000, items: [(stowage()["items"] as Json[])[0]] });
  expect(await track()).toBe("Short 3,000 cr.");
  expect(pages()).toEqual([]);
  // Where the whole board has been read, only the board says what is for sale.
  const { trade: read, goodsById } = server.app.tacsim;
  const need = {
    questTitle: "", checkpointTitle: "", commoditySlug: "metals", targetQuantity: 60, wantsBuy: true, wantsSell: false, roomEntry: "room.c07_exchange",
  };
  expect(questPurchase(need, read.stowage, read, goodsById, "ceres")?.priceMinor).toBe(20_000);
  expect(questPurchase(need, read.stowage, { ...read, hasMore: false }, goodsById, "ceres")?.priceMinor).toBeNull();
});

const search = () => screen.getByLabelText<HTMLInputElement>("filter exchange listings");
const isOn = (name: string) => screen.getAllByRole("button", { name }).some((it) => it.getAttribute("aria-pressed") === "true");
const hidden = () => screen.queryByLabelText("rows that the filter hides")?.textContent?.replace(/\s+/g, " ").trim();
async function press(name: string | RegExp) {
  button(name).click();
  await tick();
}
async function type(words: string) {
  search().value = words;
  search().dispatchEvent(new Event("input", { bubbles: true }));
  await tick();
}

it("says what a filter hides, and shows it again with one press", async () => {
  await open("trade", null);
  const rows = () => document.querySelectorAll(".lrow").length;
  const all = rows();
  expect(hidden()).toBeUndefined();
  await press("In Hold");
  const [asks, bids] = hidden()!.match(/\d+/g)!.map(Number);
  expect(hidden()).toBe(`Showing only what is in your hold. ${asks} offers to buy and ${bids} bids to sell to are hidden. Show All`);
  expect(rows() + asks! + bids!).toBe(all);
  await type("concentrate");
  expect(hidden()).toContain('Showing only what is in your hold and what matches "concentrate".');
  await press("Show All");
  expect([rows(), isOn("All"), search().value, hidden()]).toEqual([all, true, "", undefined]);
  // The quest's row stands first, also where nobody buys the good for more.
  trade()["market_bulletins"] = { ...(trade()["market_bulletins"] as Json), by_good: {} };
  server.change("port.trade/market_bulletins");
  await pass();
  await press("Profitable");
  expect(hidden()).toContain("Showing only what pays a profit.");
  expect(document.querySelector(".tcol .lrow")!.textContent).toContain("[QUEST] metal concentrate");
});

it("keeps a filter neither for the next opening, nor for another tab or port", async () => {
  await open("trade");
  const filter = async () => {
    await press("In Hold");
    await type("metal");
  };
  const isWhole = () => [isOn("All"), search().value, hidden()];
  await filter();
  await press("24-Week History");
  await press("Commodity Exchange");
  expect(isWhole()).toEqual([true, "", undefined]);

  await filter();
  server.app.tacsim.closeModal();
  await tick();
  server.app.tacsim.openModal("trade");
  await tick();
  expect(isWhole()).toEqual([true, "", undefined]);

  await filter();
  Object.assign(trade(), { venue: "stickney", port_name: "Stickney Yards" });
  server.app.tacsim.requestPortTrade();
  await pass(3);
  expect(server.app.tacsim.trade.venueId).toBe("stickney");
  expect(isWhole()).toEqual([true, "", undefined]);
});

it("opens the cargo window with every row, also after Sell Here", async () => {
  await open("inventory");
  await press(/^Sell Here/);
  expect(isOn("Sell Here (1)")).toBe(true);
  server.app.tacsim.closeModal();
  await tick();
  server.app.tacsim.openModal("inventory");
  await tick();
  expect(isOn("Sell Here (1)")).toBe(false);
});

/** Only metals are aboard, and Titan pays well for what this board sells. */
function holdOnly(metals: number) {
  const [row] = stowage()["items"] as Json[];
  const items = [{ ...row, qty: metals, movable_qty: metals, total_mass_kg: metals * 1_000 }];
  Object.assign(stowage(), { cargo_kg: metals * 1_000, cargo_l: metals * 400, items });
  const quote = { venue: "titan", port_id: "titan", port_name: "Titan", best_bid_minor: 90_000, best_bid_text: "900cr", best_bid_qty: 90, is_current_port: false };
  trade()["market_bulletins"] = { ...(trade()["market_bulletins"] as Json), by_good: { carbon_ore: [quote] } };
}

it("sets what is still missing, and offers no other cargo for the room that the quest needs", async () => {
  holdOnly(35);
  await open("trade");
  expect(button("Set Quest Qty (25)").disabled).toBe(false);
  const run = () => screen.queryByRole("status", { name: "profitable corridor cargo loader" });
  expect(run()).toBeNull();
  // All of it is aboard: nothing is left to buy, and the rest of the hold is free for another cargo.
  holdOnly(60);
  server.change("port.trade/ship");
  await pass(2);
  expect(button("Set Quest Qty (0)").disabled).toBe(true);
  expect(run()!.textContent).toContain("carbon ore");
  // The server may count none of it, so it does not look settled.
  const banner = () => screen.getByLabelText("active quest trade guidance");
  const isGreen = () => [banner(), screen.getByLabelText("quest cargo readiness")].map((it) => it.classList.contains("ready"));
  expect(banner().textContent).toContain(NOT_RECORDED);
  expect(isGreen()).toEqual([false, false]);
  // The purchase is recorded, and only the delivery is left.
  applyQuest({ checked: true });
  await pass();
  expect(banner().textContent).not.toContain(BOUGHT_BEFORE);
  expect(isGreen()).toEqual([true, true]);
  // A quest that has no step for the purchase never hears that it is recorded.
  applyQuest(null);
  await pass();
  expect(banner().textContent).toContain(BOUGHT_BEFORE);
  expect(banner().textContent).not.toContain(NOT_RECORDED);
  expect(isGreen()).toEqual([false, false]);
});

it("tells of no missing record for fuel, which counts also when it was aboard before", () => {
  const { stowage } = server.app.tacsim.trade;
  const need = (commoditySlug: string) => ({ questTitle: "", checkpointTitle: "", commoditySlug, targetQuantity: 1, wantsBuy: true, wantsSell: false });
  const hold = { ...stowage, propellantKg: 9_000, cargoLines: [{ good: "metals", label: "metals", qty: 1, unit: "t", massKg: 1_000 }] };
  expect(purchaseUnrecorded([need("propellant")], hold)).toBeNull();
  expect(purchaseUnrecorded([need("propellant"), need("metals")], hold)).toBe(NOT_RECORDED);
});

it("shows a step as done only when the server has recorded it", async () => {
  holdOnly(76);
  renderTracker();
  await pass(2);
  const steps = () => [...document.querySelectorAll(".obj-list li")].map((li) => [li.querySelector(".icon")!.textContent, li.classList.contains("ready")]);
  expect(text()).toContain("[STOWED]");
  expect(steps()).toEqual([["○", false], ["○", false]]);
  // Nor does the line about the hold look like a step that is done, wherever it stands.
  const hold = (label: string) => {
    const line = screen.getByLabelText(label);
    expect(line.textContent!.replace(/\s+/g, " ").trim()).toBe("[HOLD READY] METALS: 76/60 u");
    expect(line.querySelector(".ready, .ok")).toBeNull();
    expect(line.classList.contains("ready")).toBe(false);
  };
  hold("Tracked quest hold readiness");
  server.app.quests.trackerCollapsed = true;
  await tick();
  hold("Tracked quest hold readiness");
  const props = { app: server.app, onCmd: () => {} };
  server.app.quests.openQuestDialog(server.app.quests.active[0]!.key);
  const dialog = render(QuestDialogModal, { props });
  hold("quest hold progress");
  dialog.unmount();
  server.app.quests.openLog("active");
  render(QuestDialogModal, { props });
  hold("quest hold progress");
  // The strip in the window of the person who takes the quest.
  server.app.quests.active[0]!.turnInName = "Jonas";
  server.app.tacsim.focusedNpc = { id: "#31", name: "Jonas", bio: "", isNpc: true };
  server.app.tacsim.openModal("npc");
  render(TacsimPortModals, { props });
  await tick();
  const strip = screen.getByLabelText("npc quest status");
  expect(strip.textContent).toContain("[HOLD READY]");
  expect(strip.classList.contains("ready")).toBe(false);
});

const asksCharter = () =>
  server.asked.some(({ feed, params }) => feed === "port.finance" && (params["sections"] as string[] | undefined)?.includes("coop"));

it("takes the Co-op's share by the pilot's own papers, and asks for them only where a chartered hold sells", async () => {
  const finance = server.frames["port.finance"]!;
  finance["coop"] = { ...(finance["coop"] as Json), share_permille: 300 };
  // Twenty tonnes that paid 520 cr each go for 600. The program's house asks 520, and the catalog that is on the lot says 400.
  const [metals] = stowage()["items"] as Json[];
  const gate = { listing: 18, qty: 40, unit_price_minor: 60_000, net_unit_minor: 60_000, price_text: "600.00cr" };
  stowage()["items"] = [
    {
      ...metals, good: "industrial_parts", label: "yard fittings, crated", qty: 20, movable_qty: 20, reference_minor: 40_000,
      avg_cost_minor: 52_000, avg_cost_text: "520.00cr", total_cost_minor: 1_040_000, cost_source: "purchased", bid_here: gate,
    },
  ];
  stowage()["charter_locked"] = true;
  await open("trade", null);
  expect(asksCharter()).toBe(true);
  // The row of the hold and the strip over the board say the same.
  expect(text()).toContain("Local sell: Est. +1,120.00 Cr profit");
  expect(text()).toContain("Est. Net +1120cr");
});

it("asks for no papers where the hold is the player's own", async () => {
  stowage()["charter_locked"] = false;
  await open("trade", null);
  expect(asksCharter()).toBe(false);
});
