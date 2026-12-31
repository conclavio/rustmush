// What a quest still has the player buy, set against the board, the hold and the money (plan PT7).

import {
  evaluateQuestStowageReadiness,
  inferStationPortFromRoomEntry,
  matchesQuestTradeRow,
  type QuestTradeNeed,
  stillToBuy,
} from "../stores/quests.svelte";
import { BOUGHT_BEFORE, NOT_RECORDED, type Purchase } from "./fullHold";
import { type HoldWants, isKeptForQuest } from "./holdStays";
import { boughtElsewhere } from "./runPurchase";
import type { CargoLine, StowageSnapshot } from "./spatial";
import {
  computeRemainingFitUnits,
  getBulletinQuotesForGood,
  type GoodItemDef,
  type PortTradeSnapshot,
  resolveCanonicalVenuePortId,
  shipDockedHere,
} from "./trade";

/** The port where the quest sells: that of the step's room. */
const salePort = (need: QuestTradeNeed): string | null => (need.wantsSell ? inferStationPortFromRoomEntry(need.roomEntry) : null);

/** Whether the player buys at `port` what the quest asks for: a quest that trades sells at the port of its room. */
export function buysAt(need: QuestTradeNeed | null | undefined, port: string | null | undefined): boolean {
  return Boolean(need?.wantsBuy && salePort(need) !== resolveCanonicalVenuePortId(port));
}

/** Whether the quest sells at another port than `port`. */
export function sellsElsewhere(need: QuestTradeNeed, port: string | null | undefined): boolean {
  const at = salePort(need);
  return at !== null && at !== resolveCanonicalVenuePortId(port);
}

/**
 * What the player still has to buy here of what a quest asks for, and what there is for it (plan PT7): the free room, the
 * cheapest offer at this port and the money. Null when nothing is left to buy, where the quest only sells, and where the
 * purchase would not count. Purchases add up, and the server says how much it counts. Without its figure, what lies in the hold
 * was bought already.
 */
export function questPurchase(
  need: QuestTradeNeed | null | undefined,
  stowage: StowageSnapshot | null | undefined,
  trade: PortTradeSnapshot,
  goodsById: ReadonlyMap<string, GoodItemDef>,
  port: string | null | undefined,
): Purchase | null {
  if (!need || !buysAt(need, port) || boughtElsewhere(need, trade) !== null) return null;
  const here = resolveCanonicalVenuePortId(port);
  const has = evaluateQuestStowageReadiness(need, stowage);
  const qty = has ? stillToBuy(need, has) : 0;
  if (qty <= 0) return null;
  const onBoard = here !== "" && resolveCanonicalVenuePortId(trade.venueId) === here;
  const offers = trade.asks.filter((ask) => onBoard && ask.quantity > 0 && matchesQuestTradeRow(need, ask, false));
  // The bulletin of the day has the price of an offer on a page that nobody has read.
  const quotes = onBoard && trade.hasMore ? getBulletinQuotesForGood(trade, need.commoditySlug) : [];
  const prices = [
    ...offers.map((ask) => ask.unitPriceMinor),
    ...quotes.filter((quote) => resolveCanonicalVenuePortId(quote.venue) === here).map((quote) => quote.bestAskMinor ?? 0),
  ].filter((minor) => minor > 0);
  return {
    qty,
    unit: goodsById.get(need.commoditySlug)?.ledgerUnit ?? "t",
    room: computeRemainingFitUnits({ goodId: need.commoditySlug }, goodsById, stowage!),
    priceMinor: prices.length > 0 ? Math.min(...prices) : null,
    creditsMinor: trade.hasCreditBalance === false ? null : trade.creditsMinor,
  };
}

/**
 * What to say while goods that a quest has the player buy are aboard and the server has not said that it recorded the
 * purchase, or null. It counts only what was bought after the quest was accepted, but fuel and stores also when they
 * were aboard before. Of a run that it counts it says itself why something does not count, in the words of the step.
 */
export function purchaseUnrecorded(needs: readonly QuestTradeNeed[], stowage: StowageSnapshot | null): string | null {
  const unsaid = needs.find((need) => {
    const has = need.wantsBuy && (!need.wantsSell || need.buyStepMissing) ? evaluateQuestStowageReadiness(need, stowage) : null;
    return has?.gaugeKind === "cargo" && has.ready;
  });
  return unsaid ? (unsaid.wantsSell ? BOUGHT_BEFORE : NOT_RECORDED) : null;
}

/** The rows of the hold that a sale at this port can take, for {@link inTheWay}: never what the quest has the player buy, nor what any quest keeps aboard. */
export function holdSoldHere(need: QuestTradeNeed | null, trade: PortTradeSnapshot, port: string | null | undefined, wants: HoldWants): CargoLine[] {
  const here = resolveCanonicalVenuePortId(port);
  const isHere = shipDockedHere(trade) && resolveCanonicalVenuePortId(trade.venueId) === here;
  const isWanted = ({ good, label }: CargoLine): boolean => matchesQuestTradeRow(need, { goodId: good, itemName: label }, false);
  return isHere ? trade.stowage.cargoLines.filter((line) => line.bidHere && !isWanted(line) && !isKeptForQuest(line.good, line.bidHere, wants)) : [];
}

/** The most that the quest's button can set: no more than fits, than the money pays, and than the quest still needs. */
export function questBuyQuantity(buy: Purchase): number {
  const paid = buy.priceMinor === null || buy.creditsMinor === null ? buy.qty : Math.floor(Math.max(0, buy.creditsMinor) / buy.priceMinor);
  return Math.max(0, Math.min(buy.qty, buy.room ?? buy.qty, paid));
}
