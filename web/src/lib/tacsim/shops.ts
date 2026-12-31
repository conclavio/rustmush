// The shops of a port (plan PT12): each deals in some of the goods, and the trade window shows the rows of one of them,
// or of the whole port. The board itself stays whole, for the quests, Top Up All and the fuel of a voyage read it.

import { matchesQuestTradeRow, normalizeGoodSlug, type QuestTradeNeed } from "../stores/quests.svelte";
import { shortName } from "./fullHold";
import { sellsElsewhere } from "./questPurchase";
import { portRef, PORTS } from "./reference";
import { boughtElsewhere, type ShipPlace } from "./runPurchase";
import { type AtlasRoomDef, classifyStationDesk, SHOP_DESK, type StationDeskSpec } from "./spatial";
import type { PortListingRow, PortShop, PortTradeSnapshot } from "./trade";

type Board = Pick<PortTradeSnapshot, "asks" | "bids" | "shops"> & ShipPlace;

/** `ARMS AND PARTS (INES ZABALA-QUINN)`. */
export const shopTitle = (shop: PortShop): string =>
  (shop.keeperName ? `${shop.name} (${shop.keeperName})` : shop.name).toUpperCase();

/** `Ice and fuel, Exchange Hall`: the first room is the keeper's. */
export const shopPlace = (shop: PortShop): string => [shop.name, shop.rooms[0]?.roomName].filter(Boolean).join(", ");

/** Whether the whole port shows this row only as one of a number: a bid of a list apart, for a good that is not aboard. */
export const isFolded = (row: PortListingRow, shops: readonly PortShop[], aboard: ReadonlySet<string>): boolean =>
  row.side === "bid" && !aboard.has(normalizeGoodSlug(row.goodId)) && shops.some((shop) => shop.ownList && shop.id === row.shop);

/** `Minerals and finds: 22 bids at the Registry & Co-op Desk`, or `20 more bids` with some of them shown. */
export function foldLine(shop: PortShop, count: number, isMore: boolean, unread: boolean): string {
  const room = shop.rooms[0]?.roomName;
  const bids = `${count}${unread ? "+" : ""}${isMore ? " more" : ""} ${count === 1 && !unread ? "bid" : "bids"}`;
  return `${shop.name}: ${bids}${room ? ` at the ${room}` : ""}`;
}

/** The shop that deals in what the tracked quest trades at this port, and the name of the good. */
export function questShop(
  need: QuestTradeNeed | null | undefined,
  board: Board,
  port: string | null | undefined,
): { shop: PortShop; good: string } | null {
  if (!need) return null;
  const rows = [
    ...(boughtElsewhere(need, board) === null ? board.asks.filter((row) => matchesQuestTradeRow(need, row, false)) : []),
    ...(sellsElsewhere(need, port) ? [] : board.bids.filter((row) => matchesQuestTradeRow(need, row, true))),
  ];
  for (const row of rows) {
    const shop = board.shops?.find(({ id }) => id === row.shop);
    if (shop) return { shop, good: shortName(row.itemName) };
  }
  return null;
}

/** The one shop whose own room this is, or null where there are more. */
export function shopOfRoom(shops: readonly PortShop[], roomEntry: string | null | undefined): PortShop | null {
  const own = shops.filter((shop) => shop.rooms[0]?.roomEntry === roomEntry);
  return own.length === 1 ? own[0]! : null;
}

/** The shops of a person, first the one with the quest's good. */
export const shopsKeptBy = (shops: readonly PortShop[] | undefined, npcId: string, quests?: PortShop): PortShop[] =>
  (shops ?? []).filter((shop) => shop.keeperId === npcId).sort((a, b) => Number(b.id === quests?.id) - Number(a.id === quests?.id));

/** What the talk window offers of these shops when no quest names a good: a supply of a voyage, or what the shop has first. */
export function stapleAsk(asks: readonly PortListingRow[], shops: readonly PortShop[], venue: string): string {
  const goods = (portRef(venue)?.shops ?? []).filter(({ id }) => shops.some((shop) => shop.id === id)).flatMap((shop) => shop.goods);
  const isSold = (good: string): boolean => asks.some((ask) => ask.goodId === good && ask.quantity > 0);
  return ["provisions", "propellant"].find((good) => goods.includes(good) && isSold(good)) ?? goods.find(isSold) ?? "";
}

/**
 * The desks of a station room, side by side: that of its service, and one for each shop with a counter there. The keeper
 * is not named, for this world may not have that person yet.
 */
export function roomDesks(packId: string, room: Pick<AtlasRoomDef, "entryId" | "name">): StationDeskSpec[] {
  const service = classifyStationDesk(packId, room);
  const shops = Object.values(PORTS)
    .flatMap((port) => port.shops)
    .filter(({ rooms }) => rooms.includes(room.entryId))
    .map(({ id, name }) => ({ deskKey: SHOP_DESK + id, title: name, subtitle: "Live asks, standing bids & 1-click trade" }));
  // The shops are the exchange of the room.
  return service && (shops.length === 0 || service.deskKey !== "ui:open_trade") ? [service, ...shops] : shops;
}
