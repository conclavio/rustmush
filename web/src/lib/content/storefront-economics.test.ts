import { describe, expect, it } from "vitest";
import {
  analyzePortStorefrontEconomics,
  repairPortInvertedSpreads,
} from "./storefront-economics";

function makePortDef(): Record<string, unknown> {
  return {
    venue: "Ceres Freeport",
    orgs: [{ id: "freeport_exchange", name: "Freeport Exchange", capital_major: 250000 }],
    vendors: [
      {
        org: "freeport_exchange",
        storefront: "neighborhood.ceres_freeport.item.exchange_manifold",
        signatory: "neighborhood.ceres_freeport.npc.sondergaard",
        stock: [{ good: "metals", qty: 4000, grade: 50, issue: 1 }],
        asks: [{ good: "metals", price_major: 200, boards: ["exchange"] }],
        bids: [
          { good: "metal_ore", price_major: 70, intake: 240, boards: ["exchange"] },
          { good: "metals", price_major: 220, intake: 50, boards: ["exchange"] },
        ],
        mill: [
          {
            ore: "metal_ore",
            into: "metals",
            ratio: { ore: 5, product: 2 },
            batch_t: 20,
            per_ic_day_t: 40,
          },
        ],
      },
    ],
  };
}

describe("storefront-economics", () => {
  it("computes stock valuation, mill daily profit, and flags inverted same-port spreads", () => {
    const report = analyzePortStorefrontEconomics(makePortDef(), [
      { id: "metals", reference_major: 200 },
      { id: "metal_ore", reference_major: 70 },
    ]);

    expect(report.vendors).toHaveLength(1);
    const v = report.vendors[0]!;
    expect(v.stockValuationCr).toBe(800000);
    expect(v.invertedSpreadCount).toBe(1);
    expect(report.samePortArbitrageGoods).toEqual(["metals"]);

    // 40t/day ore * (2/5) = 16t metals/day; cost 2.5*70=175 vs ask 200 => +25/t => +400 cr/day
    expect(v.mills).toHaveLength(1);
    expect(v.mills[0]?.yieldPct).toBe(40);
    expect(v.mills[0]?.dailyOutputT).toBe(16);
    expect(v.mills[0]?.marginPerOutputCr).toBe(25);
    expect(v.mills[0]?.dailyProfitCr).toBe(400);

    const { nextDef, fixedCount } = repairPortInvertedSpreads(makePortDef(), 10);
    expect(fixedCount).toBe(1);
    const clean = analyzePortStorefrontEconomics(nextDef);
    expect(clean.samePortArbitrageGoods).toEqual([]);
    expect(clean.vendors[0]?.invertedSpreadCount).toBe(0);
  });
});
