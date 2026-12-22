// The quick trade leg of the corridor studio: one good, asked at one port and bid for at another.
//
// The studio does not judge the voyage (53a, B-188). The `Trade Arbitrage` table above the builder
// has the route's days and the margin; the server's own forecast needs a real hull and a live lane.
import type { JsonValue } from "../proto";

type JsonObject = { [key: string]: JsonValue };

function asObj(v: JsonValue | undefined): JsonObject | null {
  return v && typeof v === "object" && !Array.isArray(v) ? (v as JsonObject) : null;
}

function asRows(v: JsonValue | undefined): JsonObject[] {
  return Array.isArray(v) ? (v as JsonObject[]) : [];
}

/** The grade and the issue of a new stock row: what every shipped row has. The server needs both. */
export const NEW_STOCK_GRADE = 50;
export const NEW_STOCK_ISSUE = 1;

export interface UpsertTradeLegParams {
  buyPortId: string;
  sellPortId: string;
  goodId: string;
  askCr: number;
  bidCr: number;
  /** The `org` of the vendor that asks. Left out: the port's first vendor. */
  buyVendorOrg?: string;
  /** The `org` of the vendor that bids. Left out: the port's first vendor. */
  sellVendorOrg?: string;
  /** For a stock row that is not there yet. A row that is there keeps its quantity. */
  stockQty?: number;
  /** For a bid that is not there yet. A bid that is there keeps its intake. */
  bidIntake?: number;
}

export interface TradeLegPort {
  id: string;
  venue: string;
  vendorOrgs: string[];
}

/** The ports of a lane that have a vendor, with the vendors to choose from. */
export function listTradeLegPorts(corridorDoc: JsonValue | null): TradeLegPort[] {
  const entries = asObj(asObj(corridorDoc ?? undefined)?.entries) ?? {};
  return Object.entries(entries)
    .flatMap(([id, entry]) => {
      const port = asObj(entry);
      const def = asObj(port?.def);
      const vendors = asRows(def?.vendors);
      if (port?.kind !== "port" || vendors.length === 0) return [];
      return [{ id, venue: String(def?.venue ?? id), vendorOrgs: vendors.map((v) => String(v.org ?? "")) }];
    })
    .sort((a, b) => (a.id < b.id ? -1 : a.id > b.id ? 1 : 0));
}

/**
 * Put one good on sale at one port and on the Wanted board of another: an ask with stock behind it,
 * and a bid. Prices are whole credits. A vendor cannot both ask and bid one good, so a vendor that
 * already trades it the other way, or that makes its port's emergency bids for it, is refused.
 */
export function upsertCorridorTradeLeg(
  corridorDoc: JsonValue,
  params: UpsertTradeLegParams,
): { doc: JsonValue; applied: boolean; reason?: string } {
  const refuse = (reason: string) => ({ doc: corridorDoc, applied: false, reason });
  const buyPortId = params.buyPortId.trim();
  const sellPortId = params.sellPortId.trim();
  const good = params.goodId.trim();
  if (!buyPortId || !sellPortId || !good) {
    return refuse("Buy port, sell port, and commodity are required.");
  }
  if (buyPortId === sellPortId) return refuse("Buy and sell ports must differ.");
  const ask = Math.round(params.askCr);
  const bid = Math.round(params.bidCr);
  if (!(ask >= 1) || !(bid >= 1)) return refuse("Ask and bid prices are at least 1 credit.");

  const doc = JSON.parse(JSON.stringify(corridorDoc)) as JsonObject;
  const portOf = (portId: string): JsonObject | null => {
    const entry = asObj(asObj(doc.entries)?.[portId]);
    return entry?.kind === "port" ? asObj(entry.def) : null;
  };
  const vendorsOf = (portId: string): JsonObject[] => asRows(portOf(portId)?.vendors);
  const pick = (vendors: JsonObject[], org: string | undefined): JsonObject | undefined =>
    org ? vendors.find((v) => v.org === org) : vendors[0];
  const seller = pick(vendorsOf(buyPortId), params.buyVendorOrg);
  const buyer = pick(vendorsOf(sellPortId), params.sellVendorOrg);
  if (!seller || !buyer) return refuse("Both ports need the vendor that is to trade the good.");
  const trades = (rows: JsonValue | undefined): boolean => asRows(rows).some((r) => r.good === good);
  if (trades(seller.bids)) {
    return refuse(`${String(seller.org ?? "The vendor")} bids for ${good} already. Choose another vendor to sell it.`);
  }
  for (const [portId, vendor] of [[buyPortId, seller], [sellPortId, buyer]] as const) {
    const emergency = asObj(portOf(portId)?.emergency);
    if (emergency && emergency.org === vendor.org && Array.isArray(emergency.goods) && emergency.goods.includes(good)) {
      return refuse(`${String(vendor.org)} makes the emergency bids for ${good} at ${portId}. Choose another vendor.`);
    }
  }
  if (trades(buyer.asks)) {
    return refuse(`${String(buyer.org ?? "The vendor")} sells ${good} already. Choose another vendor to buy it.`);
  }

  const upsert = (vendor: JsonObject, field: string, always: JsonObject, whenNew: JsonObject): void => {
    const rows = asRows(vendor[field]);
    const row = rows.find((r) => r.good === good);
    if (row) Object.assign(row, always);
    else rows.push({ good, ...always, ...whenNew });
    vendor[field] = rows;
  };
  upsert(seller, "asks", { price_major: ask }, {});
  upsert(seller, "stock", {}, {
    qty: Math.max(1, Math.round(params.stockQty ?? 100)),
    grade: NEW_STOCK_GRADE,
    issue: NEW_STOCK_ISSUE,
  });
  upsert(buyer, "bids", { price_major: bid }, {
    intake: Math.max(1, Math.round(params.bidIntake ?? 80)),
  });
  return { doc, applied: true };
}
