import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { listTradeLegPorts, upsertCorridorTradeLeg } from "./corridor-voyage-sim";

type Row = Record<string, unknown>;

/** Ceres sells metals and bids for alloys at its exchange; Stickney's first vendor sells alloys. */
function lane(): JsonValue {
  const port = (venue: string, vendors: Row[]) => ({ kind: "port", def: { venue, vendors } });
  return {
    entries: {
      ceres_port: port("Ceres", [
        {
          org: "exchange",
          stock: [{ good: "metals", qty: 40, grade: 70, issue: 3 }],
          asks: [{ good: "metals", price_major: 200, boards: ["hall"] }],
          bids: [{ good: "structural_alloys", price_major: 520, intake: 30 }],
        },
        { org: "coop", stock: [], asks: [], bids: [] },
      ]),
      stickney_port: port("Stickney", [
        { org: "kasei", asks: [{ good: "structural_alloys", price_major: 450 }], bids: [{ good: "metals", price_major: 280, intake: 12 }] },
        { org: "yards" },
      ]),
      rock: { kind: "port", def: { venue: "Rock", vendors: [] } },
      route: { kind: "route", def: {} },
    },
  } as unknown as JsonValue;
}

const LEG = { buyPortId: "ceres_port", sellPortId: "stickney_port", askCr: 180.55, bidCr: 243.4 };

function vendor(doc: JsonValue, port: string, i: number): Record<string, Row[]> {
  const entries = (doc as { entries: Record<string, { def: { vendors: unknown[] } }> }).entries;
  return entries[port]!.def.vendors[i] as Record<string, Row[]>;
}

describe("the quick trade leg", () => {
  it("lists the ports that have a vendor, with their vendors", () => {
    expect(listTradeLegPorts(lane())).toEqual([
      { id: "ceres_port", venue: "Ceres", vendorOrgs: ["exchange", "coop"] },
      { id: "stickney_port", venue: "Stickney", vendorOrgs: ["kasei", "yards"] },
    ]);
    expect(listTradeLegPorts(null)).toEqual([]);
  });

  it("writes whole credits and a stock row with a grade and an issue (53a, B-187)", () => {
    const { doc, applied } = upsertCorridorTradeLeg(lane(), { ...LEG, goodId: "provisions" });
    expect(applied).toBe(true);
    const seller = vendor(doc, "ceres_port", 0);
    expect(seller.asks!.at(-1)).toEqual({ good: "provisions", price_major: 181 });
    expect(seller.stock!.at(-1)).toEqual({ good: "provisions", qty: 100, grade: 50, issue: 1 });
    expect(vendor(doc, "stickney_port", 0).bids!.at(-1)).toEqual({ good: "provisions", price_major: 243, intake: 80 });
  });

  it("changes only the prices of lines that are there", () => {
    const { doc } = upsertCorridorTradeLeg(lane(), { ...LEG, goodId: "metals" });
    const seller = vendor(doc, "ceres_port", 0);
    expect(seller.asks).toEqual([{ good: "metals", price_major: 181, boards: ["hall"] }]);
    expect(seller.stock).toEqual([{ good: "metals", qty: 40, grade: 70, issue: 3 }]);
    expect(vendor(doc, "stickney_port", 0).bids).toEqual([{ good: "metals", price_major: 243, intake: 12 }]);
  });

  it("refuses a vendor that trades the good the other way, and takes the one that the author names", () => {
    const sells = upsertCorridorTradeLeg(lane(), { ...LEG, goodId: "structural_alloys" });
    expect(sells.applied).toBe(false);
    expect(sells.reason).toContain("exchange bids for structural_alloys already");
    const buys = upsertCorridorTradeLeg(lane(), { ...LEG, goodId: "structural_alloys", buyVendorOrg: "coop" });
    expect(buys.applied).toBe(false);
    expect(buys.reason).toContain("kasei sells structural_alloys already");
    const both = upsertCorridorTradeLeg(lane(), {
      ...LEG,
      goodId: "structural_alloys",
      buyVendorOrg: "coop",
      sellVendorOrg: "yards",
    });
    expect(both.applied).toBe(true);
    expect(vendor(both.doc, "ceres_port", 1).asks).toHaveLength(1);
    expect(vendor(both.doc, "stickney_port", 1).bids).toHaveLength(1);
    expect(vendor(both.doc, "ceres_port", 0)).toEqual(vendor(lane(), "ceres_port", 0));
  });

  it("refuses the vendor that makes the port's emergency bids for the good", () => {
    const doc = lane() as unknown as { entries: { ceres_port: { def: Row }; stickney_port: { def: Row } } };
    doc.entries.ceres_port.def.emergency = { org: "exchange", goods: ["provisions"], ratio_permille: 1500, intake: 100 };
    doc.entries.stickney_port.def.emergency = { org: "yards", goods: ["provisions"], ratio_permille: 1500, intake: 100 };
    const leg = (goodId: string, buyVendorOrg: string, sellVendorOrg?: string) =>
      upsertCorridorTradeLeg(doc as unknown as JsonValue, { ...LEG, goodId, buyVendorOrg, sellVendorOrg });
    expect(leg("provisions", "coop", "yards").reason).toContain("yards makes the emergency bids");
    expect(leg("provisions", "exchange").reason).toContain("emergency bids for provisions");
    expect(leg("provisions", "coop").applied).toBe(true);
    expect(leg("metals", "exchange").applied).toBe(true);
  });

  it("refuses a price under one credit, one port twice and a vendor that is not there", () => {
    const refused = (extra: Partial<Parameters<typeof upsertCorridorTradeLeg>[1]>) =>
      upsertCorridorTradeLeg(lane(), { ...LEG, goodId: "provisions", ...extra }).applied;
    expect(refused({ askCr: 0.4 })).toBe(false);
    expect(refused({ bidCr: Number.NaN })).toBe(false);
    expect(refused({ sellPortId: "ceres_port" })).toBe(false);
    expect(refused({ sellPortId: "rock" })).toBe(false);
    expect(refused({ buyVendorOrg: "nobody" })).toBe(false);
  });
});
