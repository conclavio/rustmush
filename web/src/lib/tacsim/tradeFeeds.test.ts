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
    expect(nextCharge(finance["obligations"], finance)).toBe((378_803 - 292_589) / 24 + 60);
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
