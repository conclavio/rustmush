import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { GoodCatalogEntry } from "./store";
import {
  analyzePortStorefrontEconomics,
  analyzePortStorefrontReadiness,
  healPortStorefrontFull,
  repairPortInvertedSpreads,
  repairPortStorefrontIssues,
  simulatePortSolvencyStress,
  stabilizePortSolvency,
  stampStorefrontVendorPreset,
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

  it("accounts for shipped process-mill co-inputs, guards unpriced quotes, and heals all storefront issues in one click", () => {
    const portDef: Record<string, unknown> = {
      venue: "stickney",
      orgs: [{ id: "stickney_yards", capital_major: 50000 }],
      vendors: [
        {
          org: "stickney_yards",
          stock: [{ good: "ammo_ap_30", qty: 4800 }],
          asks: [
            { good: "ammo_ap_30", price_major: 12 },
            { good: "volatiles", price_major: 0 },
          ],
          bids: [
            { good: "structural_alloys", price_major: 460, intake: 10 },
            { good: "carbon_ore", price_major: 60, intake: 20 },
            { good: "ammo_ap_30", price_major: 15, intake: 100 },
          ],
          mill: [
            {
              kind: "process",
              ore: "structural_alloys",
              into: "ammo_ap_30",
              ratio: { ore: 1, product: 500 },
              with: { good: "carbon_ore", per_ratio: 1 },
              batch_t: 1,
              per_ic_day_t: 1,
              floor_t: 4800,
            },
          ],
        },
      ],
    };

    const rep = analyzePortStorefrontEconomics(portDef, [
      { id: "volatiles", reference_major: 100 },
    ]);
    // Unpriced ask (price_major: 0) must NOT create a bogus same-port loop on volatiles
    expect(rep.samePortArbitrageGoods).toEqual(["ammo_ap_30"]);
    expect(rep.totalUnpricedQuotes).toBe(1);
    expect(rep.totalUnstockedAsks).toBe(1);

    // Process mill: (460 + 60) / 500 = 1.04 cr cost vs 12 cr ask => margin 11.0 cr/unit * 500 = 5500 cr/day
    const mill = rep.vendors[0]?.mills[0];
    expect(mill?.kind).toBe("process");
    expect(mill?.withGood).toBe("carbon_ore");
    expect(mill?.withUnitCostCr).toBe(60);
    expect(mill?.marginPerOutputCr).toBe(11);
    expect(mill?.dailyProfitCr).toBe(5500);

    const healed = repairPortStorefrontIssues(portDef, [
      { id: "volatiles", reference_major: 100 },
    ]);
    expect(healed.repairedPrices).toBe(1);
    expect(healed.seededStock).toBe(1);
    expect(healed.fixedSpreads).toBe(1);
    expect(healed.totalFixed).toBe(3);

    const after = analyzePortStorefrontEconomics(healed.nextDef, [
      { id: "volatiles", reference_major: 100 },
    ]);
    expect(after.samePortArbitrageGoods).toEqual([]);
    expect(after.totalUnpricedQuotes).toBe(0);
    expect(after.totalUnstockedAsks).toBe(0);
  });

  it("breaks 1-credit ask/bid inverted spread loops by lifting ask floor to 2 and flags invalid mill configs", () => {
    const edgePort: Record<string, unknown> = {
      venue: "Edge Depot",
      orgs: [{ id: "o", capital_major: 100000 }],
      vendors: [
        {
          org: "o",
          stock: [{ good: "cheap_scrap", qty: 500 }],
          asks: [{ good: "cheap_scrap", price_major: 1 }],
          bids: [{ good: "cheap_scrap", price_major: 1, intake: 100 }],
          mill: [
            { kind: "smelt", ore: "metals", into: "metals", ratio: { ore: 0, product: 1 }, per_ic_day_t: 0 },
          ],
        },
      ],
    };
    const rep = analyzePortStorefrontEconomics(edgePort);
    expect(rep.samePortArbitrageGoods).toEqual(["cheap_scrap"]);
    expect(rep.vendors[0]?.warnings.some((w) => w.includes("identical input and output"))).toBe(true);
    expect(rep.vendors[0]?.warnings.some((w) => w.includes("positive ratio"))).toBe(true);

    const fixed = repairPortInvertedSpreads(edgePort, 10);
    expect(fixed.fixedCount).toBeGreaterThanOrEqual(1);
    const after = analyzePortStorefrontEconomics(fixed.nextDef);
    expect(after.samePortArbitrageGoods).toEqual([]);
    expect(after.vendors[0]?.invertedSpreadCount).toBe(0);

    // Duplicate asks/bids on one vendor keep min positive ask and max positive bid (matching Pass 1)
    const dupQuotesPort: Record<string, unknown> = {
      venue: "Dup Quotes",
      orgs: [{ id: "o", capital_major: 100000 }],
      vendors: [
        {
          org: "o",
          stock: [{ good: "water", qty: 200 }],
          asks: [
            { good: "water", price_major: 40 },
            { good: "water", price_major: 80 },
          ],
          bids: [
            { good: "water", price_major: 50, intake: 20 },
            { good: "water", price_major: 50, intake: 30 },
            { good: "water", price_major: 30, intake: 10 },
          ],
        },
      ],
    };
    const dupRep = analyzePortStorefrontEconomics(dupQuotesPort);
    expect(dupRep.samePortArbitrageGoods).toEqual(["water"]);
    expect(dupRep.vendors[0]?.invertedSpreadCount).toBe(1);
    expect(dupRep.vendors[0]?.spreads[0]?.askCr).toBe(40);
    expect(dupRep.vendors[0]?.spreads[0]?.bidCr).toBe(50);
    expect(dupRep.vendors[0]?.spreads[0]?.intakeQty).toBe(50);
  });

  it("stabilizes insolvent and stockout port storefronts to 100% 30-day solvency with zero spread exploits", () => {
    let port: Record<string, unknown> = {
      venue: "Thin Hub",
      area: "neighborhood.thin_hub",
      orgs: [{ id: "thin_buyer", name: "Thin Buyer", capital_major: 10000, faction: "freeport" }],
      vendors: [
        {
          org: "thin_buyer",
          storefront: "neighborhood.thin_hub.item.thin",
          stock: [],
          asks: [],
          bids: [
            {
              good: "structural_alloys",
              price_major: 500,
              intake: 60,
              boards: ["exchange"],
              refresh: { per_ic_day: 10, cap: 60 },
            },
          ],
        },
      ],
    };
    port = stampStorefrontVendorPreset(port, "water_chandlery", "thin_hub").nextDef;
    const before = simulatePortSolvencyStress(port, [], 30, 100);
    const res = stabilizePortSolvency(port, [], 30, 100, 20);
    const after = simulatePortSolvencyStress(res.nextDef, [], 30, 100);
    const afterEcon = analyzePortStorefrontEconomics(res.nextDef, []);
    const second = stabilizePortSolvency(res.nextDef, [], 30, 100, 20);

    expect(res.beforeScore).toBe(50);
    expect(res.afterScore).toBe(100);
    expect(after.insolventVendorCount).toBe(0);
    expect(after.stockoutVendorCount).toBe(0);
    expect(afterEcon.samePortArbitrageGoods).toHaveLength(0);
    expect(second.vendorsStabilized).toBe(0);
    expect(before.vendors[0]?.minCashCr).toBe(-140000);
    expect(res.totalCapitalInjectedCr).toBe(168000);
    expect(res.restockBidsAdded).toBe(2);
    expect(after.vendors[0]?.projectedEndingCapitalCr).toBe(28000);
  });

  it("scores broken & empty ports and runs 5-stage full port economy healer idempotently", () => {
    const goods: Array<Pick<GoodCatalogEntry, "id" | "reference_major">> = [
      { id: "metal_ore", reference_major: 70 },
      { id: "metals", reference_major: 200 },
      { id: "volatiles", reference_major: 100 },
    ];
    const brokenPort: Record<string, unknown> = {
      venue: "Broken Freeport",
      area: "neighborhood.broken",
      orgs: [{ id: "thin_smelter", name: "Thin Smelter", capital_major: 5000, faction: "freeport" }],
      vendors: [
        {
          org: "thin_smelter",
          stock: [{ good: "metals", qty: 200 }],
          asks: [
            { good: "metals", price_major: 100 },
            { good: "volatiles", price_major: 0 },
          ],
          bids: [
            { good: "metal_ore", price_major: 70, intake: 1000, refresh: { per_ic_day: 40, cap: 1000 } },
            { good: "metals", price_major: 220, intake: 50 },
          ],
          mill: [
            { kind: "smelt", ore: "metal_ore", into: "metals", ratio: { ore: 5, product: 2 }, per_ic_day_t: 40 },
            { kind: "smelt", ore: "metals", into: "metals", ratio: { ore: 0, product: 1 }, per_ic_day_t: 0 },
          ],
        },
        {
          org: "orphan_chandler",
          stock: [{ good: "volatiles", qty: 500 }],
          asks: [{ good: "volatiles", price_major: 100 }],
          bids: [],
        },
      ],
    };

    const before = analyzePortStorefrontReadiness(brokenPort, goods, 30, 100);
    expect(before.totalErrors).toBe(6);
    expect(before.totalWarnings).toBe(4);
    expect(before.autoFixableCount).toBe(10);
    expect(before.readinessScore).toBe(0);
    expect(before.grade).toBe("F");

    const healed = healPortStorefrontFull(brokenPort, goods, "broken_port", 30, 100);
    expect(healed.changed).toBe(true);
    expect(healed.synthesizedOrgsCount).toBe(1);
    expect(healed.repairedMillsCount).toBe(4);
    expect(healed.repairedQuotesAndStockCount).toBe(2);
    expect(healed.afterScore).toBe(100);
    expect(healed.afterGrade).toBe("A");
    expect(healed.afterReadiness.readyForRelease).toBe(true);
    expect(healed.afterReadiness.autoFixableCount).toBe(0);
    expect(healPortStorefrontFull(healed.nextDef, goods, "broken_port", 30, 100).changed).toBe(false);

    // Empty port bootstrap
    const emptyPort: Record<string, unknown> = {
      venue: "New Outpost",
      area: "neighborhood.outpost",
      orgs: [],
      vendors: [],
    };
    const emptyBefore = analyzePortStorefrontReadiness(emptyPort, goods, 30, 50);
    expect(emptyBefore.totalErrors).toBe(1);
    expect(emptyBefore.grade).toBe("B");
    expect(emptyBefore.readyForRelease).toBe(false);
    const emptyHeal = healPortStorefrontFull(emptyPort, goods, "new_outpost", 30, 50);
    expect(emptyHeal.changed).toBe(true);
    expect(emptyHeal.bootstrappedVendor).toBe(true);
    expect(emptyHeal.afterScore).toBe(100);
    expect(emptyHeal.afterGrade).toBe("A");
    expect(healPortStorefrontFull(emptyHeal.nextDef, goods, "new_outpost", 30, 50).changed).toBe(false);
  });

  it("heals all major trade ports in shipped lane/ceres_phobos.json to Grade A idempotently", () => {
    const repoRoot = path.resolve(__dirname, "../../../..");
    const goodsRaw = JSON.parse(
      fs.readFileSync(path.join(repoRoot, "crates/tacsim/content/market/goods.json"), "utf8"),
    ) as { goods: GoodCatalogEntry[] };
    const laneRaw = JSON.parse(
      fs.readFileSync(path.join(repoRoot, "crates/tacsim/content/lane/ceres_phobos.json"), "utf8"),
    ) as { entries: Record<string, { kind: string; def: Record<string, unknown> }> };

    for (const portId of ["ceres_port", "stickney_port", "luna_port", "deimos_port", "isidis_port", "titan_port"]) {
      const def = laneRaw.entries[portId]?.def;
      expect(def).toBeDefined();
      const healed = healPortStorefrontFull(def!, goodsRaw.goods, portId, 30, 50);
      expect(healed.afterScore).toBe(100);
      expect(healed.afterGrade).toBe("A");
      expect(healed.afterReadiness.readyForRelease).toBe(true);
      expect(healPortStorefrontFull(healed.nextDef, goodsRaw.goods, portId, 30, 50).changed).toBe(false);
    }
  });
});
