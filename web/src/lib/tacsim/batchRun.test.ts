// Several acts, sent one by one (doc 53 unit CL.41). The recorded server says nothing in words here: a run goes by what
// the section of each act shows.
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LATENCY_MS, RecordedServer } from "../fixtures/recordedServer";
import { GATHER_MS } from "../stores/portFeeds.svelte";
import { ACT_MS } from "./batchRun.svelte";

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
