// `party` of a row of the board and of the best bid for a lot: who posted it.
import { expect, it } from "vitest";

import { cargoOfTheQuests } from "./holdStays";
import { parseStowageItem } from "./spatial";
import { decodePortTradeFeed, emptyPortTradeSnapshot, pickBestFundedVendorBid } from "./tradePlans";

const row = (id: number, party?: string, price = 100) => ({
  id, side: "bid", good: "metals", available_qty: 9, funded: true, unit_price_minor: price, price_text: "1.00cr", ...(party ? { party } : {}),
});
const lot = (bid_here: unknown) => ({ good: "metals", label: "metal concentrate", qty: 5, movable_qty: 5, unit: "t", bid_here });
const board = (listings: unknown[], items: unknown[] = []) =>
  decodePortTradeFeed({ venue: "ceres", port_name: "Ceres Freeport", listings, ship: { docked: true, port: "ceres_port", stowage: { items } } }, new Map(), emptyPortTradeSnapshot());

it("is read of both, and never shown as the name of the seller", () => {
  const { bids } = board([row(1, "person"), row(2, "house"), row(3), row(4, "of_a_later_build")]);
  expect(bids.map(({ party }) => party)).toEqual(["person", "house", undefined, undefined]);
  expect(bids[0]!.vendorName).not.toBe("person");
  const bid = { listing: 3, qty: 4, unit_price_minor: 100, price_text: "1.00cr" };
  const party = (word?: string) => parseStowageItem(lot({ ...bid, ...(word ? { party: word } : {}) }), undefined, false)?.bidHere?.party;
  expect([party("person"), party("organization"), party()]).toEqual(["person", "organization", undefined]);
});

it("keeps the quick sale of a counter away from a person when it is for a quest, and from goods for another port", () => {
  const best = { listing: 1, qty: 9, unit_price_minor: 200, price_text: "2.00cr", party: "person" };
  const { bids, stowage } = board([row(1, "person", 200), row(2, "house")], [lot(best)]);
  expect(pickBestFundedVendorBid(bids, stowage, "metals")).toMatchObject({ bid: { listingId: 2 }, isQuest: true });
  expect(pickBestFundedVendorBid(bids, stowage)).toMatchObject({ bid: { listingId: 1 }, isQuest: false });
  const wants = new Map([["metals", { note: "sell_there", port: "stickney" }]]) as ReturnType<typeof cargoOfTheQuests>;
  expect(pickBestFundedVendorBid(bids, stowage, null, wants)).toBeNull();
});
