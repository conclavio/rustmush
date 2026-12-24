// The exchange and the history tab read the server's own sample of `port.finance` (doc 53 unit CL.31).

import { describe, expect, it } from "vitest";

import { historyOf, list, ownDebt, ownListing, ownOrder } from "../fixtures/heldFeeds";
import { sample } from "../fixtures/recordedServer";
import {
  buildSparkline,
  bulletinBook,
  creditLine,
  debtCards,
  depthBook,
  isEveryDebt,
  listingPlaces,
  myListings,
  myOrders,
  nextCharge,
  nextExpiry,
  priceHistory,
  simHistory,
} from "./tradeFeeds";

type Row = Record<string, unknown>;
const finance = sample("port_finance.json");
const rows = (section: string): Row[] => (finance[section] as { rows: Row[] }).rows;

describe("past prices", () => {
  it("reads the server's own series, by its weeks and by what a house posts now", () => {
    const row = rows("market_history")[0]!;
    const history = priceHistory(finance["market_history"], finance, String(row["good"]))!;
    expect(history).toMatchObject({ goodId: row["good"], goodLabel: row["good_label"], venueId: finance["venue"] });
    expect(history.rowsNewestFirst).toEqual([
      { when: "this IC week", askText: "12.00 Cr", bidText: "none", askMajor: 12, bidMajor: null },
    ]);
    expect([history.latestAsk, history.latestBid]).toEqual(["12.00 Cr", "none"]);
    expect(priceHistory(finance["market_history"], finance, "no_such_good")).toBeNull();
  });

  it("tells the trend of a side from today's price, and none when nobody posts it (B-500)", () => {
    const four = historyOf("volatiles", [[120, 100], [110, 92], [100, 84], [95, null]]);
    expect(four).toMatchObject({
      askRange: "95.00 – 120.00", bidRange: "84.00 – 100.00", askSparkline: "█▅▂▁".split("").reverse().join(""),
      signalKind: "sell",
    });
    expect(four.rowsNewestFirst.map((week) => week.when)).toEqual(["this IC week", "last IC week", "2 IC weeks ago", "3 IC weeks ago"]);
    expect(four.bidSparkline).toContain("·");
    const stopped = historyOf("volatiles", [[120, 100], [110, 92]], { latest_bid_minor: null });
    expect(stopped).toMatchObject({ latestBid: "none", latestBidMinor: null, bidVsAvgPct: null });
    // A field that the server left out is unknown, and no price of nothing.
    const unsaid = historyOf("volatiles", [[120, 100]], { latest_ask_minor: undefined });
    expect(unsaid).toMatchObject({ latestAsk: "unknown", askVsAvgPct: null, signalLabel: null });
    expect(buildSparkline([])).toBe("—");
  });
});

describe("the order book", () => {
  it("reads the server's own board of a good, and the window of its record", () => {
    const row = rows("order_depth")[0]!;
    const book = depthBook(finance["order_depth"], finance, String(row["good"]))!;
    expect(book).toMatchObject({
      venue: finance["venue"], windowDays: "7", lastTradeText: "—", volumeText: "0.00 Cr", bandLoText: "12.00 Cr",
      totalDepthQty: 4_800, weightedAvgMinor: 1_200, cut: "",
    });
    expect(book.levels).toEqual([{ priceText: "12.00cr", priceMinor: 1_200, quantity: 4_800, cumulativeQty: 4_800, sharePct: 100 }]);
  });

  it("takes a good without a row for one that nobody offers, and a lost list for unknown", () => {
    expect(depthBook(finance["order_depth"], finance, "no_such_good")).toMatchObject({ levels: [], volumeText: "0.00 Cr" });
    expect(depthBook(undefined, finance, "metals")).toBeNull();
    expect(depthBook(list({ good: "metals" }), finance, "metals")).toBeNull();
    const cut = { rows: [{ unit_price_minor: 100, price_text: "1.00cr", qty: 1, cumulative_qty: 1 }], total: 20, truncated: true };
    expect(depthBook(list({ good: "metals", asks: cut, whole_lots: list() }), {}, "metals")).toMatchObject({
      cut: "19 more not shown.", lastTradeText: "unknown", windowDays: "unknown", venue: "unknown",
    });
  });

  it("knows nothing of a good that a cut list leaves out", () => {
    const cut = { ...(finance["order_depth"] as Row), truncated: true };
    expect(depthBook(cut, finance, "no_such_good")).toBeNull();
    expect(depthBook(cut, finance, String(rows("order_depth")[0]!["good"]))).not.toBeNull();
  });

  it("calls a quantity that was not sent unknown, and draws a bar of nothing", () => {
    const { good, asks } = rows("order_depth")[0]! as { good: string; asks: { rows: Row[] } };
    const read = (over: Row) => depthBook(list({ good, asks: list({ ...asks.rows[0]!, ...over }), whole_lots: list() }), finance, good)!;
    expect(read({ qty: undefined })).toMatchObject({ totalDepthQty: 0, weightedAvgMinor: 0, levels: [{ quantity: null, sharePct: 8 }] });
    expect(read({ qty: 0 }).levels[0]).toMatchObject({ quantity: 0, sharePct: 8 });
  });

  it("has only the bulletin's best ask of another port", () => {
    const quote = { portId: "luna", portName: "Aitken Highport", bestBidMinor: null, bestBidText: null, bidQty: 0, isCurrentPort: false };
    const bulletins = {
      publishedIcDay: 1, publishedIcSecs: 1, ageIcHours: 1, cadence: "daily",
      byGood: { metals: [{ ...quote, venue: "luna", bestAskMinor: 9_000, bestAskText: "90.00cr", askQty: 3 }] },
    };
    expect(bulletinBook(bulletins, "metals", "luna")).toMatchObject({ fromBulletin: true, totalDepthQty: 3 });
    expect(bulletinBook(bulletins, "metals", "titan")!.levels).toEqual([]);
    expect(bulletinBook(null, "metals", "luna")).toBeNull();
  });
});

describe("the player's own listings and orders", () => {
  it("reads the server's own listing and orders", () => {
    const [listing] = myListings(finance["my_listings"], finance)!;
    const { id, port_name } = rows("my_listings")[0]!;
    expect(listing).toMatchObject({
      listingId: String(id), side: "ask", portName: port_name, quantity: 20, unitPriceText: "300.00cr", privateTo: "", orgLabel: "",
      standing: expect.stringMatching(/^open for \d+d$/), withdraw: { offered: true, disabled: false }, withdrawCommand: `+market/withdraw ${id}`,
    });
    expect(listingPlaces(finance["my_listings"])).toBe("1/32 listings");
    expect(listingPlaces({})).toBe("unknown/unknown listings");
    const orders = myOrders(finance["my_orders"], finance)!;
    expect(orders.map((order) => [order.isOpen, order.isSettled])).toEqual([[true, false], [false, true]]);
    expect(orders[0]!.summary).toBe("1 × 450.00cr = 450.00cr · structural alloy stock @ Stickney Yards");
  });

  it("says whose a listing is, whom it is for, and what it does not know", () => {
    const read = (over: Row) => myListings(list(ownListing(over)), finance)![0]!;
    expect(read({ is_personal: false, organization_name: "House Kestrel", private_to: { kind: "object", id: "#9", name: "Mara" } })).toMatchObject({
      orgLabel: "House Kestrel", privateTo: "Mara",
    });
    expect(read({ object_id: "#6", object_name: "Slack Water" })).toMatchObject({ goodId: null, itemName: "Slack Water" });
    expect(read({ is_open: undefined, is_personal: undefined, quantity: undefined })).toMatchObject({
      standing: "unknown", orgLabel: "unknown", quantity: null,
    });
    expect(myListings(undefined, finance)).toBeNull();
    expect(myOrders({ total: null }, finance)).toBeNull();
  });

  it("has no button for a listing, an order or a debt without its number", () => {
    const unsaid = { disabled: true, reason: "The server did not say whether you can." };
    expect(myListings(list(ownListing({ id: undefined })), finance)![0]!.withdraw).toMatchObject(unsaid);
    expect(myOrders(list(ownOrder({ id: undefined })), finance)![0]!.isOpen).toBe(false);
    expect(debtCards(list(ownDebt({ id: undefined })))![0]!.pay).toMatchObject(unsaid);
  });

  it("knows when the next offer runs out, and that a paid order never does", () => {
    const now = Number(finance["now_utc"]);
    const rows = myOrders(list(ownOrder({ expires_utc: now + 90 }), ownOrder({ expires_utc: now + 40 }), ownOrder({ state: "paid" })), finance)!;
    expect(nextExpiry(rows, finance)).toBe(40);
    expect(nextExpiry(rows.slice(2), finance)).toBeNull();
    expect(nextExpiry(rows, {})).toBeNull();
  });
});

describe("debts and the credit line", () => {
  it("lists what the player pays by hand, and nothing that is taken by itself", () => {
    // The sample holds a berth charge that repeats.
    expect(rows("obligations")).toHaveLength(1);
    expect(debtCards(finance["obligations"])).toEqual([]);
    expect(debtCards(list(ownDebt({ role: "creditor" })))).toEqual([]);
    expect(debtCards(list(ownDebt({ status: "grace" })))).toMatchObject([
      { id: "14", state: "due", amountText: "350.00cr", creditor: "Ceres Port Watch", payCommand: "+debts/pay 14" },
    ]);
  });

  it("pays nothing that it does not know the amount of, and calls no lost list empty", () => {
    const [debt] = debtCards(list(ownDebt({ amount_text: undefined, status: undefined, counterparty: null })))!;
    expect(debt).toMatchObject({ amountText: "unknown", state: "unknown", creditor: "not named", pay: { disabled: true } });
    expect(debtCards(undefined)).toBeNull();
    expect(isEveryDebt(undefined)).toBe(false);
    expect(isEveryDebt(finance["obligations"])).toBe(true);
  });

  it("waits for a minute after the next charge falls due, by the clock that it is on", () => {
    const due = (clock: string, at: number) => ownDebt({ due: { clock, at } });
    const frame = { now_ic: 1_000, now_utc: 9_000 };
    // The sample was read at the same second by both clocks.
    const { at } = rows("obligations")[0]!["due"] as { at: number };
    expect(nextCharge(finance["obligations"], finance)).toBe((at - Number(finance["now_ic"])) / 24 + 60);
    expect(nextCharge(list(due("ic", 3_400), due("utc", 9_030)), frame)).toBe(90);
    // It was due half a minute ago, so the server may not have taken it yet.
    expect(nextCharge(list(due("utc", 8_970)), frame)).toBe(30);
    expect(nextCharge(list(due("utc", 8_000), due("manual", 9_030), ownDebt({ due: null })), frame)).toBeNull();
    expect(nextCharge(undefined, frame)).toBeNull();
  });

  it("prints the account in the server's words", () => {
    const credit = finance["credit"] as Row;
    expect(creditLine(credit)).toEqual({ available: credit["available_text"], posted: credit["posted_text"], held: credit["held_text"] });
    expect(creditLine({})).toEqual({ available: "unknown", posted: "unknown", held: "unknown" });
  });
});

describe("the simulator's last matches", () => {
  const matches = sample("port_trade_matches.json")["simulator_history"];
  const runs = sample("port_trade_ship_runs.json")["simulator_history"];
  const off = (reason: string) => ({ offered: true, disabled: true, reason });
  // The three clients have this test, with the same words.
  it("reads the server's own rows, and offers a replay by its gate alone", () => {
    const last = simHistory(matches);
    expect(last.title).toBe("Last matches");
    expect(last.rows!.map((row) => row.line)).toEqual([
      "#41 · aborted (the server restarted) · 0 s · 0 v 0 · 1970-01-01 00:00 UTC",
      "#31 · aborted · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
      "#21 · blue won (blue held the key spot) [hold] · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
      "#11 · aborted · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
      "#1 · aborted · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
    ]);
    const on = { offered: true, disabled: false, reason: null };
    expect(last.rows!.map((row) => row.replay)).toEqual([
      off("The server restarted during match 41; there is no replay of it."),
      off("The ground of match 31 is not the ground loaded on this server."),
      on,
      off("Match 11 was recorded before replays existed; there is nothing to watch of it."),
      on,
    ]);
    expect(last.rows![2]!.replayCommand).toBe("sim replay 21");
  });

  it("reads the runs of a ship's own simulator, which have a score and no replay", () => {
    const last = simHistory(runs);
    expect(last.title).toBe("Last runs");
    expect(last.rows!.map((row) => [row.line, row.replay])).toEqual([
      ["Custom Skirmish — aborted · 12 s · not scored", null],
      ["Drill: Belt Gunnery Qualification — win · 1 m 35 s · 6416 pts", null],
    ]);
  });

  it("calls what the server left out unknown, and no lost list empty", () => {
    const unknown = "The server did not say whether you can.";
    expect(simHistory({ matches: [{}, { match_id: 7, arena_ms: 3_723_000 }, { can_replay: true }], runs: null }).rows).toMatchObject([
      { line: "#unknown · unknown [mode unknown] · unknown · unknown v unknown · unknown · you flew: unknown", replay: off(unknown) },
      { line: "#7 · unknown [mode unknown] · 1 h 2 m 3 s · unknown v unknown · unknown · you flew: unknown", replay: off(unknown) },
      { replay: off(unknown) },
    ]);
    expect(simHistory({ matches: null, runs: [{}] }).rows).toMatchObject([{ line: "unknown — unknown · unknown · unknown pts", replay: null }]);
    expect(simHistory({ matches: [], runs: null })).toMatchObject({ rows: [], none: "The center has no finished match on record." });
    expect(simHistory({ matches: null, runs: [] })).toMatchObject({ rows: [], none: "No completed runs logged yet." });
    expect(simHistory({})).toMatchObject({ rows: null, none: "What is in this list is unknown." });
  });
});
