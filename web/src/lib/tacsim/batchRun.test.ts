// Several acts, sent one by one (doc 53 unit CL.41). The recorded server says nothing in words here: a run goes by what
// the section of each act shows.
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LATENCY_MS, RecordedServer } from "../fixtures/recordedServer";
import { GATHER_MS } from "../stores/portFeeds.svelte";
import { ACT_MS, ASK_EVERY_MS, HAND_OVER_MS, ROOM_MS } from "./batchRun.svelte";
import { isPartGood } from "./trade";

type Row = Record<string, unknown>;
const ANSWERED_MS = GATHER_MS + LATENCY_MS;
let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => vi.useRealTimers());

const pass = (ms = ANSWERED_MS) => vi.advanceTimersByTime(ms);
const said = () => server.app.scrollback.entries.map((entry) => JSON.stringify(entry)).join("\n");
const end = vi.fn();
/** Starts a run and waits until its first act is out. */
function start(...commands: string[]): void {
  end.mockClear();
  server.app.tacsim.startBatch(commands, (cmd) => server.app.submit(cmd), end);
  pass();
}
const list = (feed: string, section: string) => server.frames[feed]![section] as { rows: Row[] };
const listings = (...ids: number[]) => {
  const section = list("port.finance", "my_listings");
  const row = { ...section.rows[0], can_withdraw: true };
  server.frames["port.finance"]!["my_listings"] = { ...section, rows: ids.map((id) => ({ ...row, id })) };
};

it("sends the next act when the section shows that the last one is done", () => {
  listings(1, 2);
  start("+market/withdraw 1", "+market/withdraw 2");
  expect(server.commands).toEqual(["+market/withdraw 1"]);
  // The answer that follows the act does not show it yet, whatever the game says in words.
  for (const text of ["Queued.", "Done.", "Refused: no such listing."]) server.deliver("sys", [{ text }]);
  pass();
  expect(server.commands).toHaveLength(1);
  // It ends in a later tick, and the hint of the section says so.
  listings(2);
  server.change("port.finance/my_listings");
  pass();
  expect(server.commands).toEqual(["+market/withdraw 1", "+market/withdraw 2"]);
  listings();
  pass();
  expect(end).toHaveBeenCalledOnce();
  expect(server.app.tacsim.batch.out).toBe(false);
  expect(said()).not.toContain("went out");
});

it("stops at an act that its section does not show, and says what was not sent", () => {
  listings(1, 2, 3);
  start("+market/withdraw 1", "+market/withdraw 2", "+market/withdraw 3");
  listings(2, 3);
  pass();
  expect(server.commands).toHaveLength(2);
  pass(ACT_MS);
  expect(said()).toContain(
    "The game does not show that the last one was done. 2 of 3 went out. Not sent: +market/withdraw 3.",
  );
  expect(end).toHaveBeenCalledOnce();
  // Nothing of it goes out later.
  listings();
  server.change("port.finance/my_listings");
  pass(ACT_MS);
  expect(server.commands).toHaveLength(2);
});

it("does not send an act whose gate has closed, and gives the server's reason", () => {
  listings(1, 2, 3);
  start("+market/withdraw 1", "+market/withdraw 2", "+market/withdraw 3");
  listings(2, 3);
  Object.assign(list("port.finance", "my_listings").rows[0]!, { can_withdraw: false, withdraw_blocked_text: "It is held." });
  pass();
  expect(server.commands).toEqual(["+market/withdraw 1"]);
  expect(said()).toContain("It is held. 1 of 3 went out. Not sent: +market/withdraw 2, +market/withdraw 3.");
});

it("waits for the answer when its section has changed, and does not go by the old one", () => {
  listings(1, 2);
  server.app.portFeeds.show("port.finance", ["my_listings"]);
  pass();
  listings();
  server.change("port.finance/my_listings");
  server.app.tacsim.startBatch(["+market/withdraw 1", "+market/withdraw 2"], (cmd) => server.app.submit(cmd));
  expect(server.commands).toEqual([]);
  pass();
  expect(server.commands).toEqual([]);
  expect(said()).toContain("It is no longer on the list. 0 of 2 went out.");
});

it("waits for an order whose goods are on their way", () => {
  const [row] = list("port.industry", "orders").rows;
  const orders = (...rows: Row[]) => (list("port.industry", "orders").rows = rows.map((over) => ({ ...row, ...over })));
  orders({ id: 5, can_collect: true }, { id: 6, can_collect: true });
  start("+works/collect 5", "+yard/collect 6");
  orders({ id: 5, can_collect: false, settling: true }, { id: 6, can_collect: true });
  pass();
  expect(server.commands).toHaveLength(1);
  orders({ id: 5, can_collect: false, settling: false }, { id: 6, can_collect: true });
  server.change("port.industry/orders");
  pass();
  expect(server.commands).toHaveLength(2);
});

it("takes a purchase as done when its order is paid, and not when the price has moved", () => {
  const orders = (...rows: Row[]) => (list("port.finance", "my_orders").rows = rows);
  orders();
  start("+market/buy #7=1 go max=5", "+market/buy #8=1 go max=5");
  orders({ id: 21, state: "open" });
  server.change("port.finance/my_orders");
  pass();
  expect(server.commands).toHaveLength(1);
  orders({ id: 21, state: "paid" });
  server.change("port.finance/my_orders");
  pass();
  expect(server.commands).toHaveLength(2);
});

it("does not take a purchase as done when an old order leaves the list", () => {
  const settled = Array.from({ length: 48 }, (_, n) => ({ id: 60 - n, state: "settled" }));
  const orders = (rows: Row[]) => {
    list("port.finance", "my_orders").rows = rows;
    server.change("port.finance/my_orders");
    pass();
  };
  orders(settled);
  start("+market/buy #7=1 go max=5", "+market/buy #8=1 go max=5");
  // The refused one leaves an open order, which pushes the oldest off the end of the list.
  orders([{ id: 61, state: "open" }, ...settled.slice(0, 47)]);
  expect(server.commands).toHaveLength(1);
  // The trades of others push out one more, and then the newest.
  orders([{ id: 61, state: "open" }, ...settled.slice(0, 46)]);
  orders([{ id: 61, state: "open" }, ...settled.slice(1, 46)]);
  expect(server.commands).toHaveLength(1);
  orders([{ id: 62, state: "paid" }, { id: 61, state: "open" }, ...settled.slice(1, 46)]);
  expect(server.commands).toHaveLength(2);
});

it("goes by the hold for a sale and for a move", () => {
  const hold = ((server.frames["port.trade"]!["ship"] as Row)["stowage"] as Row)["items"] as Row[];
  start("+market/sell 801=all", "@inv/move 167/metals:1=77");
  hold[0]!["qty"] = 2;
  pass();
  expect(server.commands).toHaveLength(2);
  hold[0]!["qty"] = 1;
  pass();
  expect(end).toHaveBeenCalledOnce();
});

/** The hold by good, amount and the bid that takes it. `more` is put on the bid, and `sold` has not left yet. */
type Lot = readonly [good: string, qty: number, listing: number, more?: Row, sold?: number];
function holds(...lots: Lot[]): void {
  const stowage = (server.frames["port.trade"]!["ship"] as Row)["stowage"] as Row;
  const [sample] = stowage["items"] as Row[];
  stowage["items"] = lots.map(([good, qty, listing, more, sold = 0]) => ({
    ...sample, good, label: good, qty, handing_over_qty: sold,
    bid_here: listing === 0 ? null : { listing, qty: 90, can_sell: true, sell_blocked_text: null, sell_waits: false, ...more },
  }));
}
function changes(...lots: Lot[]): void {
  holds(...lots);
  server.change("port.trade/ship");
  pass();
}
/** The sale of all that the hold has bids for, and of one part, as the window sends it. */
function sellsAll(...lots: Lot[]): void {
  holds(...lots);
  const sales = lots.map(([good, , listing]) => [`+market/sell ${listing}=${isPartGood(good) ? 1 : "all"}`, { good, label: good }] as const);
  end.mockClear();
  server.app.tacsim.startBatch(sales.map(([cmd]) => cmd), (cmd) => server.app.submit(cmd), end, new Map(sales));
  pass();
}
const sent = () => server.commands.splice(0);
const ORE = ["metal_ore", 40, 5] as const;
const ICE = ["ice_ore", 10, 7] as const;
const SOON = { can_sell: false, sell_blocked_text: "Too many sales, so nothing was sold.", sell_waits: true };
const WAITS = "The buyers are still settling the last sales, and the rest goes out by itself in a minute or two.";
/** What the server says that the sales out of the hold bring. */
const brings = (...sales: [id: number, net: number][]) => {
  ((server.frames["port.trade"]!["ship"] as Row)["stowage"] as Row)["sales"] = sales.map(([id, net_minor]) => ({ id, net_minor }));
};

it("sells the whole hold, and goes on without a sale that does not show or that no bid takes", () => {
  sellsAll(["carbon_ore", 5, 8], ORE, ICE);
  expect(sent()).toEqual(["+market/sell 8=all"]);
  // The server may have been busy, so it goes out once more.
  pass(ACT_MS);
  expect(sent()).toEqual(["+market/sell 8=all"]);
  // Another bid than the one that the player agreed to gets nothing.
  holds(["carbon_ore", 5, 8], ["metal_ore", 40, 6], ICE);
  pass(ACT_MS);
  expect(sent()).toEqual(["+market/sell 7=all"]);
  expect(end).not.toHaveBeenCalled();
  changes(["carbon_ore", 5, 8], ["metal_ore", 40, 6]);
  expect(end).toHaveBeenCalledOnce();
  expect(sent()).toEqual([]);
  expect(said()).toContain(
    "The sale of the hold is over. 2 of 3 went out. Not sold: carbon_ore. The game does not show that it was sold. " +
      "Not sold: metal_ore. Its bid takes no more of it.",
  );
});

it("takes goods as sold that have not left yet, and says at the end that they are still there", () => {
  sellsAll(ORE, ICE);
  expect(sent()).toEqual(["+market/sell 5=all"]);
  changes(["metal_ore", 40, 0, undefined, 40], ICE);
  expect(sent()).toEqual([]);
  pass(HAND_OVER_MS);
  expect(sent()).toEqual(["+market/sell 7=all"]);
  changes(["metal_ore", 40, 0, undefined, 40]);
  expect(end).toHaveBeenCalledOnce();
  expect(said()).toContain("All 2 lots are sold. Sold, but still in the hold: metal_ore.");
});

it("sells to the others first where a sale has to wait, and then waits for it", () => {
  sellsAll(["carbon_ore", 5, 8], ORE, ICE);
  sent();
  changes([...ORE, SOON], ICE);
  expect(sent()).toEqual(["+market/sell 7=all"]);
  changes([...ORE, SOON]);
  pass(ASK_EVERY_MS * 4);
  expect(sent()).toEqual([]);
  expect(said()).toContain(`2 of 3 lots are sold so far. ${WAITS}`);
  expect(said()).not.toContain("nothing was sold");
  // Nothing tells that it takes more again, so the run asks.
  holds(ORE);
  pass(ASK_EVERY_MS + ANSWERED_MS);
  expect(sent()).toEqual(["+market/sell 5=all"]);
  changes();
  expect(end).toHaveBeenCalledOnce();
  expect(said()).not.toContain("Not sold");

  sellsAll(["carbon_ore", 5, 8], ORE, ICE);
  sent();
  changes([...ORE, SOON], [...ICE, { can_sell: false, sell_blocked_text: "That house has no money." }]);
  pass(ROOM_MS + ASK_EVERY_MS);
  expect(sent()).toEqual([]);
  expect(said()).toContain(
    "The buyers did not settle the last sales in time. 1 of 3 went out. Not sold: ice_ore. That house has no money. " +
      "Not sold: metal_ore. It did not go out.",
  );
});

it("says at the end how many lots are sold, what they bring by the server, and that a find stays", () => {
  const FIND = ["flight_recorder", 1, 13] as const;
  end.mockClear();
  brings([40, 900]);
  holds(ORE, ICE, FIND);
  const sales = new Map([["+market/sell 5=all", { good: "metal_ore", label: "x" }], ["+market/sell 7=all", { good: "ice_ore", label: "y" }]]);
  server.app.tacsim.startBatch([...sales.keys()], (cmd) => server.app.submit(cmd), end, sales);
  pass();
  brings([40, 900], [41, 280000]);
  changes(ICE, FIND);
  // The rest of a lot is no lot more.
  brings([40, 900], [41, 280000], [42, 50000]);
  changes(["ice_ore", 4, 7, SOON], FIND);
  expect(said()).toContain(`1 of 2 lots are sold so far. ${WAITS}`);
  holds(["ice_ore", 4, 7], FIND);
  pass(ASK_EVERY_MS + ANSWERED_MS);
  brings([40, 900], [41, 280000], [42, 50000], [43, 39]);
  changes(FIND);
  expect(end).toHaveBeenCalledOnce();
  expect(said()).toContain("All 2 lots are sold. They bring you 3,300.39 Cr. Still aboard, for a find is sold by itself: flight_recorder.");
});

it("sells the rest to a buyer that took only a part, and says what stays when it takes no more", () => {
  sellsAll(ORE, ICE);
  expect(sent()).toEqual(["+market/sell 5=all"]);
  changes(["metal_ore", 25, 5], ICE);
  expect(sent()).toEqual(["+market/sell 5=all"]);
  changes(["metal_ore", 15, 0], ICE);
  expect(sent()).toEqual(["+market/sell 7=all"]);
  changes(["metal_ore", 15, 0]);
  expect(end).toHaveBeenCalledOnce();
  expect(said()).toContain(
    "The sale of the hold is over. 3 of 4 went out. Not sold: the rest of metal_ore. Its bid takes no more of it.",
  );
});

it("sells one part of several, for the player agreed to one", () => {
  const plant = "tacsim.part.plant.light_mk1";
  sellsAll([plant, 4, 14], ICE);
  expect(sent()).toEqual(["+market/sell 14=1"]);
  changes([plant, 3, 14], ICE);
  expect(sent()).toEqual(["+market/sell 7=all"]);
  changes([plant, 3, 14]);
  expect(sent()).toEqual([]);
  expect(end).toHaveBeenCalledOnce();
  expect(said()).not.toContain("Not sold");
  expect(said()).toContain(`1 of 2 lots are sold whole. Still aboard, for a part is sold by itself: 3 × ${plant}.`);

  // The parts that stay are not counted as sold while the run waits either.
  sellsAll([plant, 4, 14], ICE);
  changes([plant, 3, 14], [...ICE, SOON]);
  expect(said()).toContain(`0 of 2 lots are sold so far. ${WAITS}`);
  server.app.tacsim.batch.stop(null);

  sellsAll([plant, 2, 14]);
  changes([plant, 1, 14]);
  expect(said()).toContain(`Only some of the lot is sold. Still aboard, for a part is sold by itself: 1 × ${plant}.`);
});

it("says what was left out when the window closes while the last sale is out", () => {
  sellsAll(["carbon_ore", 5, 8], ORE, ICE);
  changes(["metal_ore", 40, 0], ICE);
  expect(sent()).toEqual(["+market/sell 8=all", "+market/sell 7=all"]);
  server.app.tacsim.batch.stop("The window closed.");
  expect(said()).toContain("The window closed. 2 of 3 went out. Not sold: metal_ore. Its bid takes no more of it.");
});

it("stops waiting for the server to take more when the server does not answer", () => {
  sellsAll(["carbon_ore", 5, 8], ORE);
  changes([...ORE, SOON]);
  const view = vi.spyOn(server.app.portFeeds, "view").mockReturnValue({ state: "loading" });
  pass(ROOM_MS + ASK_EVERY_MS);
  view.mockRestore();
  expect(end).toHaveBeenCalledOnce();
  expect(said()).toContain("The game did not answer. 1 of 2 went out. Not sold: metal_ore. It did not go out.");
});

it("ends with the connection, and without a word with the character", () => {
  listings(1, 2);
  start("+market/withdraw 1", "+market/withdraw 2");
  server.onclose?.({ code: 1006, wasClean: false });
  expect(said()).toContain("The connection was lost. 1 of 2 went out. Not sent: +market/withdraw 2.");
  listings(2);
  pass(ACT_MS);
  expect(server.commands).toHaveLength(1);

  server = new RecordedServer();
  listings(1, 2);
  start("+market/withdraw 1", "+market/withdraw 2");
  server.app.tacsim.clear();
  expect(server.app.tacsim.batch.out).toBe(false);
  expect(said()).not.toContain("went out");
});
