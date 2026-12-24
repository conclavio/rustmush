// A request layer for tests of a window that draw it from a made-up app (doc 53 unit CL.31). It holds
// what the test puts in, by feed and section, and counts everything as answered at once.

import { vi } from "vitest";

import type { PortFeedStore, SectionView } from "../stores/portFeeds.svelte";
import { type DebtCard, debtCards, type MyListing, myListings, type PriceHistory, priceHistory } from "../tacsim/tradeFeeds";

type Frame = Record<string, unknown>;

/** The clocks of every frame, and the port, unless the test gives others. */
const HEADER: Frame = { now_utc: 1_000_000, now_ic: 6_048_000, history_period_ic_secs: 604_800, venue: "ceres" };

export function heldFeeds(held: Frame = {}, header: Frame = {}) {
  const view = (feed: string, section: string): SectionView => {
    const key = `${feed}/${section}`;
    if (!(key in held) && feed !== "port.trade") return { state: "loading" };
    if (held[key] === null) return { state: "not_here" };
    return { state: "data", data: held[key] ?? {}, frame: { ...HEADER, ...header }, old: false, trouble: null };
  };
  return {
    held,
    view,
    show: vi.fn(() => () => {}),
    showAll: vi.fn(() => () => {}),
    refresh: vi.fn(),
    refreshAll: vi.fn(),
  } as unknown as PortFeedStore;
}

/** Puts sections into the layer of a made-up app, by feed and section. */
export function hold(app: { portFeeds: PortFeedStore }, sections: Frame): void {
  Object.assign((app.portFeeds as unknown as { held: Frame }).held, sections);
}

/** A list as the server cuts it. */
export const list = (...rows: Frame[]): Frame => ({ rows, total: rows.length, truncated: false });

/** `market_history` with one good: the weeks in whole credits, the newest first, and what a house posts now. */
export function series(good: string, weeks: readonly (readonly [ask: number | null, bid: number | null])[], over: Frame = {}): Frame {
  const minor = (credits: number | null | undefined): number | null => (credits == null ? null : Math.round(credits * 100));
  const periods = weeks.map(([ask, bid], ago) => ({
    start_ic: Number(HEADER["now_ic"]) - ago * 604_800,
    ask_minor: minor(ask),
    bid_minor: minor(bid),
  }));
  return list({
    good,
    good_label: good.replaceAll("_", " "),
    venue: "ceres",
    periods: periods.reverse(),
    latest_ask_minor: minor(weeks[0]?.[0]),
    latest_bid_minor: minor(weeks[0]?.[1]),
    ...over,
  });
}

/** The same as the history tab reads it. */
export const historyOf = (...of: Parameters<typeof series>): PriceHistory => priceHistory(series(...of), HEADER, of[0])!;

/** A listing of the player's own, as `my_listings` has it. */
export const ownListing = (over: Frame): Frame => ({
  id: 5, side: "ask", good: "metals", good_label: "metal concentrate", object_id: null, object_name: null, quantity: 20,
  unit_price_minor: 18_000, price_text: "180.00cr", private_to: null, is_open: true, expires_utc: 1_086_400,
  can_withdraw: true, withdraw_blocked_text: null, is_personal: true, organization_id: null, organization_name: null,
  port: "ceres_port", venue: "ceres", port_name: "Ceres Freeport", ...over,
});

/** An order that the player can still take up, as `my_orders` has it. */
export const ownOrder = (over: Frame): Frame => ({
  id: 701, listing_id: 41, state: "open", contract_id: null, good: "metals", good_label: "metal concentrate", quantity: 10,
  unit_price_minor: 10_000, price_text: "100.00cr", total_minor: 100_000, total_text: "1000.00cr", expires_utc: 1_000_900,
  settled_utc: null, port: "ceres_port", venue: "ceres", port_name: "Ceres Freeport", ...over,
});

/** A debt that the player pays by hand, as `obligations` has it. */
export const ownDebt = (over: Frame): Frame => ({
  id: 14, role: "debtor", status: "active", cause: "locker", in_debts: true, is_personal: true, repeats: false,
  counterparty: { kind: "organization", id: 9, name: "Ceres Port Watch" }, amount_minor: 35_000, amount_text: "350.00cr",
  can_pay: true, pay_blocked_text: null, ...over,
});

/** What a window makes of those. */
export const listingsOf = (...rows: Frame[]): MyListing[] => myListings(list(...rows.map(ownListing)), HEADER)!;
export const debtsOf = (...rows: Frame[]): DebtCard[] => debtCards(list(...rows.map(ownDebt)))!;
