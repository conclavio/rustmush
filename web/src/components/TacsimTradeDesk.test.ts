// @vitest-environment jsdom
// The exchange, the history tab and the credit line of the trade window (doc 53 unit CL.31), against
// the recorded server: what they show comes from its frames, a hint renews it, and no command reads it.

import { render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { list, ownDebt, ownListing, ownOrder } from "$lib/fixtures/heldFeeds";
import { ANSWER_MS, GATHER_MS } from "$lib/stores/portFeeds.svelte";
import { SECOND_PRESS_MS } from "$lib/tacsim/secondPress.svelte";
import SceneScreen from "./SceneScreen.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";

type Json = Record<string, unknown>;

let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => vi.useRealTimers());

const pass = async (ms = GATHER_MS + LATENCY_MS) => {
  await tick();
  vi.advanceTimersByTime(ms);
  await tick();
};
const button = (name: string | RegExp) => screen.getByRole<HTMLButtonElement>("button", { name });
const press = async (name: string | RegExp) => {
  button(name).click();
  await tick();
};
const trade = () => server.frames["port.trade"]!;
const finance = () => server.frames["port.finance"]!;
const text = () => document.body.textContent!;

async function open(kind: "trade" | "coop", tab?: string) {
  server.app.tacsim.openModal(kind);
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  if (tab) await press(tab);
  await pass();
  server.asked.length = 0;
}

const gauge = (name: string) =>
  [...document.querySelectorAll(".gauge")].find((node) => node.textContent!.includes(name))!.textContent!;

it("shows a gauge and the balance as unknown until they are read, and an unread board as no empty one", async () => {
  server.silent = true;
  await open("trade");
  expect(gauge("Hold Mass")).toContain("unknown");
  expect(text()).toContain("Liquid Balance: unknown");
  expect(text()).not.toContain("No active vendor asks");
  await pass(2 * ANSWER_MS);
  expect(screen.getAllByRole("alert").map((node) => node.textContent).join()).toContain("No answer from the game.");
  // Neither are listings that nobody read none.
  expect(screen.getByLabelText("my listings and open quotes").textContent).toContain("No answer from the game.");
  expect(text()).not.toContain("You have nothing listed.");

  server.silent = false;
  screen.getAllByRole("button", { name: "Ask again" })[0]!.click();
  await pass();
  expect(gauge("Hold Mass")).toContain("0.0 / 100 t");
  expect(text()).toContain("Liquid Balance: 25000.00cr");
  // Somebody without a ship has no hold, and that is not an empty one.
  trade()["ship"] = null;
  server.change("port.trade/ship");
  await pass();
  expect(gauge("Hold Mass")).toContain("no ship");
});

it("fills the gauge when a purchase lands in a later tick, with no press, and asks for nothing else", async () => {
  await open("trade");
  expect(gauge("Reaction Tank")).toContain("0.0 / 80 t");
  // A line of the game changes nothing on the desk.
  server.deliver("narrative", { kind: "emit", text: [{ text: "Somebody walks by." }] });
  server.deliver("sys", [{ text: "Agreed. Contract #7." }]);
  await pass(1_000);
  expect(server.asked).toEqual([]);

  const ship = trade()["ship"] as { stowage: Json };
  ship.stowage["tank_kg"] = 40_000;
  trade()["balance_minor"] = 100;
  trade()["balance_text"] = "1.00cr";
  server.change("port.trade/ship", "port.trade/balance");
  await pass();
  expect(server.asked).toEqual([{ feed: "port.trade", params: { sections: ["ship"] } }]);
  expect(gauge("Reaction Tank")).toContain("40.0 / 80 t");
  expect(text()).toContain("Liquid Balance: 1.00cr");
  // The rest of the snapshot stands.
  expect(server.app.tacsim.trade.asks.length).toBeGreaterThan(0);
});

it("asks for the header alone when only the balance has changed", async () => {
  await open("coop");
  server.asked.length = 0;
  server.change("port.trade/balance", "port.finance/credit");
  await pass();
  expect(server.asked).toEqual([
    { feed: "port.trade", params: { sections: [] } },
    { feed: "port.finance", params: { sections: ["credit"] } },
  ]);
  expect(server.commands).toEqual([]);
  const credit = finance()["credit"] as Json;
  expect(text()).toContain(`${credit["available_text"]} available`);
  // No account is not an account with nothing in it.
  finance()["credit"] = null;
  server.change("port.finance/credit");
  await pass();
  expect(text()).toContain("No credit account open yet");
});

it("shows none for a good whose bids stopped, and not last week's price (B-500)", async () => {
  const row = (finance()["market_history"] as { rows: Json[] }).rows[0]!;
  const week = (row["periods"] as Json[])[0]!;
  Object.assign(row, {
    good: "volatiles", good_label: "water ice", latest_ask_minor: 10_000, latest_bid_minor: null,
    periods: [{ ...week, ask_minor: 9_000, bid_minor: 7_500 }, { ...week, ask_minor: 11_000, bid_minor: 8_000 }],
  });
  await open("trade", "24-Week History");
  const legend = document.querySelector(".chart-legend")!.textContent!;
  expect(legend).toContain("Ask (100.00 Cr)");
  expect(legend).toContain("Bid (none)");
  expect(text()).toContain("Latest: none");
  expect(screen.queryByLabelText("24-week market price signal")?.textContent ?? "").not.toContain("Sell");
  // The next good is one question more, and still no command.
  await press("Refined Metals");
  await pass();
  expect(server.asked).toEqual([{ feed: "port.finance", params: { sections: ["market_history"], good: "metals" } }]);
  expect(server.commands).toEqual([]);
});

it("shows the listings of every port, and draws each withdrawal from its gate", async () => {
  finance()["my_listings"] = {
    ...list(
      ownListing({ id: 5, venue: "stickney", port_name: "Stickney Yards" }),
      ownListing({ id: 6, is_open: false, can_withdraw: false, withdraw_blocked_text: "Its goods are on their way to a buyer." }),
      ownListing({ id: 7, can_withdraw: undefined, unit_price_minor: undefined, price_text: undefined, quantity: undefined }),
    ),
    open_listing_count: 2,
    max_listings: 32,
  };
  await open("trade");
  const cards = [...screen.getByLabelText("my listings").querySelectorAll<HTMLElement>(".action-card")];
  const withdraw = (card: HTMLElement) => within(card).getByRole<HTMLButtonElement>("button", { name: "Withdraw" }).disabled;
  expect(cards.map(withdraw)).toEqual([false, true, true]);
  expect(cards[0]!.textContent).toContain("[Stickney Yards]");
  expect(cards[1]!.textContent).toContain("Its goods are on their way to a buyer.");
  expect(cards[2]!.textContent).toContain("unknown × unknown");
  expect(cards[2]!.textContent).toContain("The server did not say whether you can.");
  expect(text()).toContain("(2/32 listings)");
});

it("keeps a paid order on the desk until its goods land, and asks again when a price has run out", async () => {
  const now = Number(finance()["now_utc"]);
  finance()["my_orders"] = list(ownOrder({ id: 88, expires_utc: now + 60 }));
  await open("trade");
  const orders = () => screen.getByLabelText("my orders").textContent!;
  expect(orders()).toContain("open for 1m");
  await press("Accept Quote");
  expect(server.commands).toEqual([]);
  expect(text()).toContain("Press again to send: pays 1,000.00 Cr");
  await press("Confirm Accept (1,000.00 Cr)");
  // It is on its way: the button says so, and a third press sends nothing.
  await press("Sent — waiting for the game");
  expect(button("Sent — waiting for the game").disabled).toBe(true);
  expect(server.commands).toEqual(["+market/accept #88"]);
  finance()["my_orders"] = list(ownOrder({ id: 88, state: "paid", contract_id: 7, expires_utc: null }));
  await pass();
  expect(orders()).toContain("paid — contract #7");
  finance()["my_orders"] = list(ownOrder({ id: 88, state: "settled" }), ownOrder({ id: 89, expires_utc: now + 60 }));
  server.change("port.finance/my_orders");
  await pass();
  expect(orders()).toContain("settled");

  server.asked.length = 0;
  await pass(61_000);
  await pass();
  await pass(200_000);
  expect(server.asked.filter(({ params }) => (params["sections"] as string[]).includes("my_orders"))).toHaveLength(2);
});

it("pays a debt once, on the second press that names its amount, and gives the button back when it is refused", async () => {
  finance()["obligations"] = list(ownDebt({ id: 14 }));
  await open("trade", "24-Week History");
  await press("Pay Now (350.00cr)");
  expect(text()).toContain("Press again to send: pays 350.00cr");
  await press("Confirm Pay (350.00cr)");
  expect(button("Sent — waiting for the game").disabled).toBe(true);
  expect(server.commands).toEqual(["+debts/pay 14"]);
  await pass();
  expect(button("Pay Now (350.00cr)").disabled).toBe(false);

  finance()["obligations"] = { ...list(), truncated: true };
  server.change("port.finance/obligations");
  await pass();
  expect(text()).toContain("The game did not send every debt");
  expect(text()).not.toContain("All Clear");
  finance()["obligations"] = list();
  server.change("port.finance/obligations");
  await pass();
  expect(text()).toContain("All Clear — No Open Debts");
});

it("sends a purchase once, and waits for the board", async () => {
  await open("trade");
  const buy = () => [...document.querySelectorAll<HTMLButtonElement>("section.tcol .buybtn")][0]!;
  buy().click();
  await tick();
  expect(server.commands).toEqual([]);
  buy().click();
  await tick();
  expect(server.commands).toHaveLength(1);
  expect(server.commands[0]).toMatch(/^\+market\/buy #\d+=1 go max=\d+$/);
  expect(buy().disabled).toBe(true);
  await pass();
  expect(buy().disabled).toBe(false);
  await pass(SECOND_PRESS_MS);
});

it("opens the desk, the locker and the debts from the buttons of the exchange, and sends no command", async () => {
  finance()["my_listings"] = { ...list(), open_listing_count: 0, max_listings: 32 };
  finance()["my_orders"] = list();
  await open("trade");
  expect(screen.queryByLabelText("my listings")).toBeNull();
  await press("My Listings");
  expect(text()).toContain("You have nothing listed.");
  expect(text()).toContain("You have no orders.");
  await press("Check Locker");
  await pass();
  expect(text()).toContain("Port Storage Locker — Ceres Freeport");
  await press("Commodity Exchange");
  await press("Arrears & Debts");
  await pass();
  expect(screen.getByLabelText("open debts cards")).toBeTruthy();
  expect(server.commands).toEqual([]);
});

it("puts the next page under the first when it is asked for", async () => {
  await open("trade");
  const [listings, next] = [trade()["listings"] as Json[], trade()["next_after"]];
  const count = listings.length;
  const last = { ...listings[0]!, id: 3, vendor_name: "The last page" };
  Object.assign(trade(), { listings: [last], next_after: null });
  await press("Load More Listings");
  await pass();
  expect(server.asked).toEqual([{ feed: "port.trade", params: { after: next, sections: ["listings"] } }]);
  const { asks, bids } = server.app.tacsim.trade;
  expect(asks.length + bids.length).toBe(count + 1);
  expect(text()).toContain("The last page");
  expect(screen.queryByRole("button", { name: "Load More Listings" })).toBeNull();
});

it("asks for the berths while the player stands in the gallery, and for them again when a ship comes", async () => {
  server.deliver("hello", { proto: 1, server: "test", features: [], panels: ["port.trade"] });
  const atlas = { pack: "neighborhood.ceres_freeport", entry: "room.c05_berth_gallery", surface: "station" };
  server.deliver("room", { id: "#105", name: "Berth Gallery", desc: [], contents: [], exits: [], ambient: { atlas } });
  render(SceneScreen, { props: { app: server.app, onCmd: () => {} } });
  await pass();
  const trades = () => server.asked.filter(({ feed }) => feed === "port.trade").map(({ params }) => params);
  expect(trades()).toEqual([{ sections: ["berth", "ship", "market_bulletins"] }]);
  const { docked_hulls } = trade()["berth"] as { docked_hulls: Json[] };
  expect(server.app.tacsim.berthDockedHulls.map((hull) => hull.name)).toEqual(docked_hulls.map((hull) => hull["name"]));
  docked_hulls.push({ id: "#999", name: "Late Arrival", mark: "FPC-D-0999", unit: "tacsim.unit.dray" });
  server.change("port.trade/berth");
  await pass();
  expect(trades().at(-1)).toEqual({ sections: ["berth"] });
  expect(server.app.tacsim.berthDockedHulls.at(-1)!.name).toBe("Late Arrival");
});
