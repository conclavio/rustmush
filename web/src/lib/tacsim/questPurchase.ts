// What a quest still has the player buy, set against the board, the hold and the money (plan PT7).

import {
  evaluateQuestStowageReadiness,
  inferStationPortFromRoomEntry,
  matchesQuestTradeRow,
  type QuestTradeNeed,
} from "../stores/quests.svelte";
import { shipDockedHere } from "./economy";
import type { Purchase } from "./fullHold";
import type { CargoLine, StowageSnapshot } from "./spatial";
import { computeRemainingFitUnits, type GoodItemDef, type PortTradeSnapshot, resolveCanonicalVenuePortId } from "./trade";

/** Whether the player buys at `port` what the quest asks for: a quest that trades sells at the port of its room. */
export function buysAt(need: QuestTradeNeed | null | undefined, port: string | null | undefined): boolean {
  const isSale = need?.wantsSell && inferStationPortFromRoomEntry(need.roomEntry) === resolveCanonicalVenuePortId(port);
  return Boolean(need?.wantsBuy && !isSale);
}

/**
 * What the player still has to buy here of what a quest asks for, and what there is for it (plan PT7): the free room, the
 * cheapest offer on this board and the money. Null when nothing is left to buy, or where the quest only sells. What lies
 * in the hold was bought already, for purchases add up.
 */
export function questPurchase(
  need: QuestTradeNeed | null | undefined,
  stowage: StowageSnapshot | null | undefined,
  trade: PortTradeSnapshot,
  goodsById: ReadonlyMap<string, GoodItemDef>,
  port: string | null | undefined,
): Purchase | null {
  if (!need || !buysAt(need, port)) return null;
  const here = resolveCanonicalVenuePortId(port);
  const has = evaluateQuestStowageReadiness(need, stowage);
  if (!has || has.ready) return null;
  const onBoard = here !== "" && resolveCanonicalVenuePortId(trade.venueId) === here;
  const offers = trade.asks.filter((ask) => onBoard && ask.quantity > 0 && ask.unitPriceMinor > 0 && matchesQuestTradeRow(need, ask, false));
  return {
    qty: has.targetQty - has.currentQty,
    unit: goodsById.get(need.commoditySlug)?.ledgerUnit ?? "t",
    room: computeRemainingFitUnits({ goodId: need.commoditySlug }, goodsById, stowage!),
    priceMinor: offers.length > 0 ? Math.min(...offers.map((ask) => ask.unitPriceMinor)) : null,
    creditsMinor: trade.hasCreditBalance === false ? null : trade.creditsMinor,
  };
}

/** The rows of the hold that a sale at this port can take, for {@link inTheWay}. */
export function holdSoldHere(trade: PortTradeSnapshot, port: string | null | undefined): CargoLine[] {
  const here = resolveCanonicalVenuePortId(port);
  const isHere = shipDockedHere(trade) && resolveCanonicalVenuePortId(trade.venueId) === here;
  return isHere ? trade.stowage.cargoLines.filter((line) => line.bidHere) : [];
}

/** The most that the quest's button can set: no more than fits, than the money pays, and than the quest still needs. */
export function questBuyQuantity(buy: Purchase): number {
  const paid = buy.priceMinor === null || buy.creditsMinor === null ? buy.qty : Math.floor(Math.max(0, buy.creditsMinor) / buy.priceMinor);
  return Math.max(0, Math.min(buy.qty, buy.room ?? buy.qty, paid));
}
