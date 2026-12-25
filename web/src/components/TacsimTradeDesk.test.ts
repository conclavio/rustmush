// @vitest-environment jsdom
// The exchange, the history tab and the credit line of the trade window (doc 53 unit CL.31), against
// the recorded server: what they show comes from its frames, a hint renews it, and no command reads it.

import { cleanup, fireEvent, render, screen, within } from "@testing-library/svelte";
import { readFileSync } from "node:fs";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { list, ownDebt, ownListing, ownOrder } from "$lib/fixtures/heldFeeds";
import { ANSWER_MS, GATHER_MS } from "$lib/stores/portFeeds.svelte";
import { SECOND_PRESS_MS } from "$lib/tacsim/secondPress.svelte";
import ChartScreen from "./ChartScreen.svelte";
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

async function open(kind: "trade" | "coop" | "inventory", tab?: string) {
  server.app.tacsim.openModal(kind);
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  if (tab) await press(tab);
  // The second time for the passage, which waits for the ports that she can clear for.
  await pass();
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
  // What a passage takes goes by her tank and by the money, so it is read again too.
  expect(server.asked).toEqual([
    { feed: "port.trade", params: { sections: ["ship"] } },
    { feed: "port.passage", params: {} },
    { feed: "port.passage", params: { to: "ceres" } },
  ]);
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

it("asks again for the goods of a sale on the second press, and only while the server says so", async () => {
  await open("trade");
  expect(text()).toContain("#7: 1 × metal concentrate for 280.00cr at Stickney Yards");
  const words = "Ask again for the hand-over of sale #7. It pays nothing";
  await press("Ask Again");
  expect(server.commands).toEqual([]);
  await press(`Confirm: ${words}`);
  expect(server.commands).toEqual(["+market/accept 7"]);
  const sale = (finance()["my_sales"] as { rows: Json[] }).rows[0]!;
  Object.assign(sale, { can_ask_again: false, ask_again_blocked_text: "Those goods are already in." });
  server.change("port.finance/my_sales");
  await pass();
  expect(text()).toContain("Those goods are already in.");
  expect(button("Ask Again").disabled).toBe(true);
  // A sale that is settled is off the list, and nothing stands in its place.
  finance()["my_sales"] = list();
  server.change("port.finance/my_sales");
  await pass();
  expect(text()).toContain("No sale of yours waits for its goods.");
});

it("opens the desk, the locker and the debts from the buttons of the exchange, and sends no command", async () => {
  finance()["my_listings"] = { ...list(), open_listing_count: 0, max_listings: 32 };
  finance()["my_orders"] = list();
  finance()["my_sales"] = list();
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

const locker = () => trade()["locker"] as Json;
const sectionsAsked = (feed: string) =>
  server.asked.filter((ask) => ask.feed === feed).flatMap(({ params }) => params["sections"] as string[]);

it("shows a locker as open after it was opened, though no hint tells of it", async () => {
  finance()["my_listings"] = { ...list(ownListing({ id: 5 })), open_listing_count: 1, max_listings: 32 };
  await open("trade");
  Object.assign(locker(), { open: true, vault_id: 77 });
  await press("Open Locker");
  await pass();
  expect(server.commands).toEqual(["+locker/open"]);
  expect(server.app.tacsim.trade.locker?.open).toBe(true);
  await press("Check Locker");
  expect(screen.queryByRole("button", { name: "Open Port Locker" })).toBeNull();
  expect(text()).toContain("Rent 0.00cr/day");
});

it("reads the board again with the listings after a withdrawal", async () => {
  finance()["my_listings"] = { ...list(ownListing({ id: 5 })), open_listing_count: 1, max_listings: 32 };
  await open("trade");
  await press("Withdraw");
  await press("Confirm Withdraw");
  expect(server.commands).toEqual(["+market/withdraw 5"]);
  await pass();
  expect(sectionsAsked("port.trade")).toContain("listings");
  expect(sectionsAsked("port.finance")).toContain("my_listings");
});

it("sends nothing of the market while a run of commands goes out, and lets go when it is over", async () => {
  finance()["my_listings"] = { ...list(ownListing({ id: 5 })), open_listing_count: 1, max_listings: 32 };
  finance()["my_orders"] = list(ownOrder({ id: 88, total_minor: 100 }), ownOrder({ id: 89, total_minor: 100 }));
  await open("trade");
  await press(/^Accept All Open/);
  await press(/^Confirm Accept All/);
  expect(server.commands).toEqual(["+market/accept #88"]);
  const held = () => [button("Withdraw"), button(/^Accept All Open/), ...screen.getAllByRole<HTMLButtonElement>("button", { name: "Accept Quote" })];
  expect(held().map(({ disabled }) => disabled)).toEqual([true, true, true, true]);
  // A sale that is pressed elsewhere waits too.
  const [ask] = server.app.tacsim.trade.asks;
  server.app.tacsim.sellListing(ask!, 1);
  expect(server.commands).toHaveLength(1);

  finance()["my_orders"] = list(ownOrder({ id: 88, total_minor: 100, state: "settled" }), ownOrder({ id: 89, total_minor: 100 }));
  await pass();
  expect(server.commands).toEqual(["+market/accept #88", "+market/accept #89"]);
  server.app.tacsim.batch.stop(null);
  await tick();
  expect([button("Withdraw"), ...screen.getAllByRole<HTMLButtonElement>("button", { name: "Accept Quote" })].map(({ disabled }) => disabled)).toEqual([false, false]);
  server.app.tacsim.sellListing(ask!, 1);
  expect(server.commands).toHaveLength(3);
});

it.each([true, false])("the advisor sells and loads nothing while a run goes out (a player's own bid: %s)", async (personal) => {
  finance()["my_listings"] = { ...list(ownListing({ id: 5 }), ownListing({ id: 6 })), open_listing_count: 2, max_listings: 32 };
  const stowage = (trade()["ship"] as Json)["stowage"] as Json;
  const [metals] = stowage["items"] as Json[];
  stowage["charter_locked"] = false;
  Object.assign(locker(), { open: true, vault_id: 77, items: [{ ...metals, qty: 9, movable_qty: 9 }] });
  const bid = (trade()["listings"] as Json[]).find((row) => row["side"] === "bid")!;
  Object.assign(bid, { good: "metals", good_label: "metal concentrate", available_qty: 40, wanted_qty: 40, is_personal: personal });
  const prices = (finance()["market_history"] as { rows: Json[] }).rows[0]!;
  const [week] = prices["periods"] as Json[];
  Object.assign(prices, { good: "metals", good_label: "metal concentrate", venue: "ceres", periods: [week, week] });
  await open("trade", "24-Week History");
  await press("Refined Metals");
  await press("Works & Yard");
  await press("Smelt & Route Advisor");
  await pass();

  // The card of the cargo, and the card of the past prices.
  const cards = [screen.getByLabelText("cargo portfolio liquidation advisor"), button("Refresh History").parentElement!];
  const buttons = () => cards.flatMap((card) => within(card).getAllByRole<HTMLButtonElement>("button", { name: /Sell/ }));
  const second = personal ? "Sell Locker" : "Load to Sell";
  expect(buttons().map((node) => node.textContent!.trim().replace(/ [x×]\d+/, ""))).toEqual(["Sell Local", second, "Sell Peak", second]);
  server.commands.length = 0;
  const run = server.app.tacsim.batch;
  run.start(["+market/withdraw 5", "+market/withdraw 6"], (cmd) => server.app.submit(cmd), () => {});
  // Pressed before the window is drawn again, twice for those that ask first.
  for (const node of [...buttons(), ...buttons()]) node.click();
  await tick();
  expect(buttons().map(({ disabled }) => disabled)).toEqual([true, true, true, true]);
  expect(server.commands).toEqual(["+market/withdraw 5"]);

  run.stop(null);
  await tick();
  expect(buttons().map(({ disabled }) => disabled)).toEqual([false, false, false, false]);
  buttons()[1]!.click();
  await tick();
  if (personal) buttons()[1]!.click();
  expect(server.commands).toHaveLength(2);
  expect(server.commands[1]).toMatch(personal ? /^\+market\/sell / : /^@inv\/move 77\/metals:/);
});

const type = async (label: string, value: string) => {
  await fireEvent.input(screen.getByLabelText(label), { target: { value } });
};

const choose = async (label: string, value: string) => {
  await fireEvent.change(screen.getByLabelText(label), { target: { value } });
};

it("posts an ask once, on the second press that names its listing fee, and waits for the listings", async () => {
  finance()["my_listings"] = { ...list(), open_listing_count: 0, max_listings: 32 };
  await open("trade");
  await press("Post Listing");
  // The list of lots has a button of that name too.
  const post = () => within(screen.getByLabelText("post personal market listing")).getByRole<HTMLButtonElement>("button", { name: "Post Ask" });
  const ask = async () => {
    post().click();
    await tick();
  };
  const lots = finance()["lots"] as { rows: Json[] };
  const lot = lots.rows.find((row) => row["is_listed"] === false)!;
  const ship = (finance()["assets"] as { rows: Json[] }).rows[0]!;
  // The feed did not say how large the lot is, so the fee is not known.
  lot["quantity"] = null;
  ship["kind"] = "ship";
  server.change("port.finance/lots", "port.finance/assets");
  await pass();
  await choose("what to list", lot["lot"] as string);
  await ask();
  const asks = (label: string, fee: string) => `Press again to send: sells ${label}, and pays a listing fee of ${fee}`;
  const lotLabel = (quantity: string) => `${quantity} × ${lot["good_label"]}, grade ${lot["grade"]}, in ${lot["vault_name"]}`;
  expect(text()).toContain(asks(lotLabel(""), "1%, at least 10.00 Cr"));
  // A hull is one piece.
  await choose("what to list", ship["object_id"] as string);
  await type("listing unit price credits", "4000.5");
  await ask();
  expect(text()).toContain(asks(`${ship["object_name"]} (${ship["object_id"]})`, "40.00 Cr"));
  lot["quantity"] = 10;
  server.change("port.finance/lots");
  await pass();
  await choose("what to list", lot["lot"] as string);
  await ask();
  expect(text()).toContain(asks(lotLabel("10"), "400.05 Cr"));
  // Another price is another ask, and it asks again.
  await type("listing unit price credits", "250");
  await ask();
  expect(text()).toContain(asks(lotLabel("10"), "25.00 Cr"));
  expect(server.commands).toEqual([]);
  await press("Confirm Ask");
  await press("Sent — waiting for the game");
  expect(button("Sent — waiting for the game").disabled).toBe(true);
  expect(server.commands).toEqual([`+market/post ${lot["lot"]} price=25000 days=7`]);
  await pass();
  expect(sectionsAsked("port.trade")).toContain("listings");
  expect(sectionsAsked("port.finance")).toContain("my_listings");
  expect(post().disabled).toBe(false);
});

it("posts a buy bid once, on the second press that names its total, and waits for the listings", async () => {
  finance()["my_listings"] = { ...list(), open_listing_count: 0, max_listings: 32 };
  Object.assign(locker(), { open: true, vault_id: 77 });
  await open("trade");
  await press("Post Bid");
  await type("buy bid quantity", "10");
  await type("buy bid unit price credits", "240.6");
  await press("Post Buy Bid");
  expect(server.commands).toEqual([]);
  expect(text()).toContain("Press again to send: holds 2,406.00 Cr for the bid, and pays a listing fee of 24.06 Cr");
  // Another price is another bid, and it asks again.
  await type("buy bid unit price credits", "80");
  await press("Post Buy Bid");
  expect(server.commands).toEqual([]);
  await press("Confirm Buy Bid (800.00 Cr)");
  await press("Sent — waiting for the game");
  expect(button("Sent — waiting for the game").disabled).toBe(true);
  expect(server.commands).toHaveLength(1);
  expect(server.commands[0]).toMatch(/^\+market\/bid tacsim:\w+ qty=10 price=8000 into=77\b/);
  await pass();
  expect(sectionsAsked("port.finance")).toContain("my_listings");
  expect(button("Post Buy Bid").disabled).toBe(false);
});

it("counts the listing fee with the escrow when it says whether a bid can be paid", async () => {
  Object.assign(locker(), { open: true, vault_id: 77 });
  trade()["balance_minor"] = 80_999;
  await open("trade");
  await press("Post Bid");
  await type("buy bid quantity", "10");
  await type("buy bid unit price credits", "80");
  // 800.00 for the bid and 10.00 to list it.
  expect(text()).toContain("Listing Fee: 10.00 Cr");
  expect(button("Insufficient Credits").disabled).toBe(true);
  await type("buy bid unit price credits", "79.99");
  expect(button("Post Buy Bid").disabled).toBe(false);
});

it("buys fuel and stores in the hold's window on the second press, and once, however long the run takes", async () => {
  await open("inventory");
  const bar = () => within(screen.getByLabelText("docked turnaround bar"));
  const pressIn = async (name: RegExp) => {
    bar().getByRole<HTMLButtonElement>("button", { name }).click();
    await tick();
  };
  const buttons = () => bar().getAllByRole<HTMLButtonElement>("button").filter((node) => node.classList.contains("turn-btn"));
  await pressIn(/^Top Up Fuel/);
  expect(server.commands).toEqual([]);
  expect(text()).toContain("Press again to send: pays ");
  await pressIn(/^Turnaround All/);
  expect(server.commands).toEqual([]);
  await pressIn(/^Confirm Turnaround All/);
  await pass();
  expect(server.commands).toHaveLength(1);
  // The second line has not gone out yet, and the board may be read again meanwhile.
  await pass(2_000);
  expect(buttons().map((node) => node.disabled)).toEqual([true, true, true]);
  expect(buttons()[2]!.textContent!.trim()).toBe("Sent — waiting for the game");
  finance()["my_orders"] = list(ownOrder({ id: 91, state: "paid" }));
  server.change("port.finance/my_orders");
  await pass();
  expect(server.commands).toHaveLength(2);
  expect(buttons()[0]!.disabled).toBe(true);
  finance()["my_orders"] = list(ownOrder({ id: 91, state: "paid" }), ownOrder({ id: 92, state: "paid" }));
  server.change("port.finance/my_orders");
  await pass();
  // The run is over, and what is on the screen is still from before it.
  expect(buttons()[2]!.disabled).toBe(true);
  await pass();
  expect(buttons().map((node) => node.disabled)).toEqual([false, false, false]);
  expect(server.commands).toHaveLength(2);
});

it("gives the buttons back when the run of a purchase stops", async () => {
  await open("inventory");
  await press(/^Turnaround All/);
  await press(/^Confirm Turnaround All/);
  await pass();
  // Nothing shows that the first purchase is done within its time, and that ends the run.
  await pass(8_000);
  await pass();
  expect(button(/^Turnaround All/).disabled).toBe(false);
  expect(server.commands).toHaveLength(1);
});

it("does not show a hold that was not read as an empty one", async () => {
  server.silent = true;
  await open("inventory");
  const crates = () => screen.getByLabelText("visual hold bay crates").textContent!;
  const turnaround = () => screen.getByLabelText("docked turnaround bar").textContent!;
  expect(crates()).toContain("unknown");
  expect(crates()).not.toMatch(/0\.0|Empty hold bay/);
  expect(turnaround()).toContain("Docked Turnaround: unknown");
  expect(turnaround()).not.toContain("Open Exchange");
  expect(text()).not.toContain("No stowed items in this category.");
  await pass(2 * ANSWER_MS);
  expect(screen.getAllByRole("alert").map((node) => node.textContent).join()).toContain("No answer from the game.");
  server.silent = false;
  await press("Ask again");
  await pass();
  expect(crates()).toContain("0.0 / 100 t");
  expect(turnaround()).toContain("Top Up Fuel");
});

it("asks for the debts again a minute after a charge fell due, and once", async () => {
  const charge = ownDebt({ id: 51, repeats: true, in_debts: false, due: { clock: "ic", at: Number(finance()["now_ic"]) + 2_400 } });
  finance()["obligations"] = list(charge, ownDebt({ id: 14 }));
  await open("trade", "24-Week History");
  await pass(150_000);
  expect(server.asked).toEqual([]);
  finance()["now_ic"] = Number(finance()["now_ic"]) + 160 * 24;
  finance()["obligations"] = list({ ...charge, due: null }, ownDebt({ id: 14, amount_text: "400.00cr" }));
  await pass(11_000);
  await pass();
  expect(server.asked).toEqual([{ feed: "port.finance", params: { sections: ["obligations"] } }]);
  expect(button("Pay Now (400.00cr)")).toBeTruthy();
  await pass(600_000);
  expect(server.asked).toHaveLength(1);
});

it.each(["my_orders", "obligations"])("asks nothing more by itself when the read at a time of %s is refused", async (section) => {
  const now = Number(finance()["now_utc"]);
  finance()["my_orders"] = list(ownOrder({ id: 88, expires_utc: now + 60 }));
  finance()["obligations"] = list(ownDebt({ id: 51, due: { clock: "utc", at: now + 60 } }));
  await open("trade", section === "obligations" ? "24-Week History" : undefined);
  server.refusal = "Not now.";
  for (let i = 0; i < 4; i += 1) await pass(130_000);
  expect(server.asked.filter(({ params }) => (params["sections"] as string[]).includes(section))).toHaveLength(1);
});

it("takes the fuel off the sky chart when the money for it is gone", async () => {
  server.app.chart.applyKeyframe(sample("../chart/sky_chart.json"));
  server.app.tacsim.selectedDestination = "stickney";
  const held = server.frames["port.passage"]!;
  server.frames["port.passage"] = { ...held, passage: { ...(held["passage"] as Json), tank_needed_t: 59, tank_short_t: 17, can_depart: false } };
  render(ChartScreen, { props: { app: server.app } });
  // The second time for the passage, which waits for the ship.
  await pass();
  await pass();
  expect(button(/^Top Up Fuel/).disabled).toBe(false);
  trade()["balance_minor"] = 0;
  server.asked.length = 0;
  server.change("port.trade/balance");
  await pass();
  // The passage goes by the money too.
  expect(server.asked).toEqual([
    { feed: "port.trade", params: { sections: [] } },
    { feed: "port.passage", params: { to: "stickney" } },
  ]);
  expect(screen.queryByRole("button", { name: /^Top Up Fuel/ })).toBeNull();
});

it("reads the board of the port for the sky chart, and keeps none of another port", async () => {
  await open("trade");
  expect(server.app.tacsim.trade.asks.length).toBeGreaterThan(0);
  await press("Load More Listings");
  await pass();
  expect(server.app.tacsim.tradePage).not.toBeNull();
  Object.assign(trade(), { venue: "stickney", port_name: "Stickney Yards", listings: [] });
  server.change("port.trade/ship");
  await pass();
  expect(server.app.tacsim.trade).toMatchObject({ venueId: "stickney", asks: [], bids: [] });
  expect(server.app.tacsim.tradePage).toBeNull();

  cleanup();
  server.asked.length = 0;
  server.app.chart.applyKeyframe(JSON.parse(readFileSync("src/lib/fixtures/chart/sky_chart.json", "utf8")));
  render(ChartScreen, { props: { app: server.app } });
  await pass();
  expect(server.asked).toEqual([
    { feed: "port.trade", params: { sections: ["listings", "market_bulletins", "ship"] } },
    // The license stands beside the belts.
    { feed: "port.operations", params: { sections: ["license"] } },
    { feed: "port.passage", params: { to: "stickney" } },
  ]);
});

it("buys from the sky chart on the second press and once, until the board was read again", async () => {
  server.app.chart.applyKeyframe(JSON.parse(readFileSync("src/lib/fixtures/chart/sky_chart.json", "utf8")));
  server.app.tacsim.selectedDestination = "stickney";
  const passage = server.frames["port.passage"]!["passage"] as Json;
  Object.assign(passage, { tank_needed_t: 50, tank_t: 20, tank_short_t: 30, stores_needed_crew_days: 10, stores_crew_days: 2, stores_short_crew_days: 8 });
  render(ChartScreen, { props: { app: server.app } });
  await pass();
  await pass();
  const buttons = () => within(screen.getByLabelText("inline route turnaround")).getAllByRole<HTMLButtonElement>("button");
  const names = () => buttons().map((node) => node.textContent!.trim());
  const [fuel, stores] = names();
  expect(fuel).toMatch(/^Top Up Fuel \(\+\d+t · \d+\.\d\dcr\)$/);
  expect(stores).toMatch(/^Top Up Stores/);
  await press(fuel!);
  expect(server.commands).toEqual([]);
  await press(`Confirm ${fuel}`);
  expect(server.commands).toHaveLength(1);
  expect(names()[0]).toBe("Sent — waiting for the game");
  expect(buttons().map((node) => node.disabled)).toEqual([true, true]);
  // The board is on its way, and the one on the screen is from before the purchase.
  await pass(GATHER_MS);
  expect(buttons().map((node) => node.disabled)).toEqual([true, true]);
  await pass(LATENCY_MS);
  expect(names()).toEqual([fuel, stores]);
  expect(buttons().map((node) => node.disabled)).toEqual([false, false]);
  expect(server.commands).toHaveLength(1);
});
