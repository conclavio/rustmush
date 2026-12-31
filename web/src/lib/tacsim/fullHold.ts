// The words for a hold that is full (plan PT7): what sells here, why a purchase cannot work, and what stands in the way
// of the purchase that a quest asks for. The terminal's twin is `tui/full_hold.rs`, and
// `fixtures/full_hold_words.json` holds both to the same words.

import { goodRef } from "./reference";

/** What the clients say while the goods of a quest are aboard and the server has not recorded their purchase. */
export const NOT_RECORDED = "The purchase is not recorded yet. Goods that you bought before you accepted the quest do not count.";

/** The same for a quest that has no step for the purchase: the server counts it, and does not say so. */
export const BOUGHT_BEFORE = "Goods that you bought before you accepted the quest do not count.";

/** Who posted a row of the board: a vendor of the port, an organization or a person. */
export type TradeParty = "house" | "organization" | "person";

/** The `party` of a row, for its parser. Nothing from an older server. */
export const partyIn = (raw: unknown): { party?: TradeParty } =>
  raw === "house" || raw === "organization" || raw === "person" ? { party: raw } : {};

/** Whether a trade on this row counts for a quest. The server counts those with an organization only, and a house is one. */
export const isForQuest = (row: { party?: TradeParty }): boolean => row.party !== "person";

/** The best bid of this port that the player may sell a good of the hold into (`bid_here`). */
export interface BidHere {
  listingId: number;
  unitPriceMinor: number;
  priceText: string;
  /** What the bid still takes. */
  qty: number;
  netUnitMinor?: number;
  party?: TradeParty;
}

const PLURAL: Readonly<Record<string, string>> = { "crew-day": "crew-days", box: "boxes", case: "cases", canister: "canisters", round: "rounds" };

/** The name of a unit, for one of it: `crew-day`. */
export const unitName = (unit: string): string => unit.replaceAll("_", "-");

/** `51 t` or `117 crew-days`; a good that is counted by itself is `3`. */
export function amount(qty: number, unit: string): string {
  if (unit === "each") return String(qty);
  const name = unitName(unit);
  return `${qty} ${(qty !== 1 && PLURAL[name]) || name}`;
}

/** `30t`, or `108 cases` of a good that is not counted by the tonne. */
export function goodAmount(good: string, qty: number): string {
  const unit = goodRef(good)?.unit ?? "t";
  return unit === "t" ? `${qty}t` : amount(qty, unit);
}

/** A good without the note behind its name: `metal ore` of `metal ore, run-of-mine`. */
export const shortName = (label: string): string => label.split(",")[0]!.trim();

const shortBy = (minor: number): string =>
  `Short ${(minor / 100).toLocaleString("en-US", { minimumFractionDigits: minor % 100 === 0 ? 0 : 2, maximumFractionDigits: 2 })} cr`;

/** `70.00cr/t` or `300.00cr each`. */
const rate = (priceText: string, unit: string): string => (unit === "each" ? `${priceText} each` : `${priceText}/${unitName(unit)}`);

export const sellsHere = (priceText: string, unit: string): string => `Sells here: ${rate(priceText, unit)}`;

/** What a purchase takes, and what there is for it. Null is what nobody has said, and that holds up nothing. */
export interface Purchase {
  qty: number;
  unit: string;
  /** How many units still fit. */
  room: number | null;
  priceMinor: number | null;
  creditsMinor: number | null;
}

const shortfall = ({ qty, priceMinor, creditsMinor }: Purchase): number =>
  priceMinor === null || creditsMinor === null ? 0 : Math.max(0, qty * priceMinor - creditsMinor);

/** Why a purchase cannot work, or null. */
export function buyBlock(buy: Purchase): string | null {
  if (buy.room !== null && buy.qty > buy.room) return `Room for ${amount(buy.room, buy.unit)}`;
  const short = shortfall(buy);
  return short > 0 ? shortBy(short) : null;
}

/** A row of the hold, as far as these words go. */
export interface HeldRow {
  label: string;
  unit: string;
  qty: number;
  massKg: number;
  bidHere?: Pick<BidHere, "qty" | "priceText"> | null;
}

/** What stands in the way of `buy.qty` more of what a quest asks for, or null. */
export function inTheWay(buy: Purchase, hold: readonly HeldRow[]): string | null {
  if (buy.qty <= 0) return null;
  const said: string[] = [];
  if (buy.room !== null && buy.qty > buy.room) {
    said.push(`No room: ${amount(buy.qty, buy.unit)} more to buy, ${amount(buy.room, buy.unit)} free.`);
  }
  const short = shortfall(buy);
  if (short > 0) said.push(`${shortBy(short)}.`);
  if (said.length === 0) return null;
  const [first] = hold.filter((row) => row.bidHere).sort((a, b) => b.massKg - a.massKg);
  if (first?.bidHere) {
    const { qty, priceText } = first.bidHere;
    said.push(`Sell ${amount(Math.min(first.qty, qty), first.unit)} of ${shortName(first.label)} here first (${rate(priceText, first.unit)}).`);
  }
  return said.join(" ");
}
