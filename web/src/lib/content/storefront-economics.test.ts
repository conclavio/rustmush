import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { GoodCatalogEntry } from "./store";
import {
  STOREFRONT_VENDOR_PRESETS,
  analyzePortStorefrontEconomics,
  analyzePortStorefrontReadiness,
  stampStorefrontVendorPreset,
  storefrontPresetBlocker,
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
  });

  it("accounts for shipped process-mill co-inputs, and guards unpriced quotes", () => {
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
  });

  it("flags 1-credit ask and bid loops, invalid mills, and duplicate quotes", () => {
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

  it("reads broken and empty ports, and says nothing about a mining site (B-186)", () => {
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
    expect(before.readinessScore).toBe(0);

    const empty = analyzePortStorefrontReadiness({ venue: "New Outpost", orgs: [], vendors: [] }, goods, 30, 50);
    expect(empty.findings.map((f) => f.code)).toEqual(["EMPTY_STOREFRONT_PORT"]);

    const lane = JSON.parse(
      fs.readFileSync(path.resolve(__dirname, "../../../../crates/tacsim/content/lane/ceres_phobos.json"), "utf8"),
    ) as { entries: Record<string, { kind: string; def: Record<string, unknown> }> };
    const sites = Object.values(lane.entries).filter((e) => e.kind === "port" && e.def.site);
    expect(sites.length).toBeGreaterThanOrEqual(7);
    for (const site of sites) {
      expect(analyzePortStorefrontReadiness(site.def, goods).findings).toEqual([]);
      expect(stampStorefrontVendorPreset(site.def, "water_chandlery").nextDef).toBe(site.def);
    }
  });

  it("stamps presets the loader takes: a known mill kind, one clerk, and picked objects (B-185)", () => {
    const port: Record<string, unknown> = {
      venue: "ceres",
      rooms: { exchange: "neighborhood.ceres_freeport.room.c07_exchange" },
      orgs: [{ id: "occator", name: "Occator", capital_major: 1000 }],
      vendors: [],
      refinery: { operator: "occator" },
    };
    const picked = {
      storefront: "neighborhood.ceres_freeport.item.exchange_manifold",
      signatory: "neighborhood.ceres_freeport.npc.sondergaard",
    };
    for (const preset of STOREFRONT_VENDOR_PRESETS) {
      const res = stampStorefrontVendorPreset(port, preset.id, "ceres_port", picked);
      expect(res.blocked, preset.id).toBeNull();
      const vendor = (res.nextDef.vendors as Array<Record<string, unknown>>)[0]!;
      expect(vendor.storefront).toBe(picked.storefront);
      expect(vendor.signatory).toBe(picked.signatory);
      const asks = (vendor.asks as Array<{ good: string; boards: string[] }>).map((a) => a.good);
      const bids = (vendor.bids as Array<{ good: string }>).map((b) => b.good);
      const boards = [...(vendor.asks as Array<{ boards: string[] }>), ...(vendor.bids as Array<{ boards: string[] }>)];
      expect(boards.every((line) => line.boards.every((b) => b === "exchange"))).toBe(true);
      for (const mill of (vendor.mill ?? []) as Array<Record<string, unknown>>) {
        // The server's kinds are mill, refine and process; a row with no kind is a mill.
        expect(["mill", "refine", "process"]).toContain(mill.kind ?? "mill");
        expect(bids).toContain(mill.ore);
        expect(asks).toContain(mill.into);
        const ratio = mill.ratio as { ore: number; product: number };
        expect(ratio.product).toBeLessThanOrEqual(ratio.ore);
        expect((mill.batch_t as number) % ratio.ore).toBe(0);
        if (mill.kind === "refine") expect(vendor.org).toBe("occator");
      }
      const orgIds = (res.nextDef.orgs as Array<{ id: string }>).map((o) => o.id);
      expect(new Set(orgIds).size).toBe(orgIds.length);
      expect(orgIds).toContain(vendor.org);
    }

    const withClerk = { ...port, vendors: [{ org: "occator", agent: "ceres_port.clerk" }] };
    const second = stampStorefrontVendorPreset(withClerk, "ore_smelter", "other", picked);
    expect((second.nextDef.vendors as Array<{ agent: string }>)[1]!.agent).toBe("ceres_port.clerk");
    expect(storefrontPresetBlocker(withClerk, "alloy_foundry")).toContain("already keep a storefront");
    expect(storefrontPresetBlocker({ ...port, refinery: undefined }, "alloy_foundry")).toContain("has none");
  });
});

describe("storefront capital raises and mill inputs (B-398)", () => {
  const load = (rel: string) =>
    JSON.parse(fs.readFileSync(path.resolve(__dirname, "../../../../crates/tacsim/content", rel), "utf8")) as {
      entries: Record<string, { def: Record<string, unknown> }>;
    };

  it("counts every raise in an organization's capital", () => {
    const lane = load("lane/ceres_phobos.json");
    const port = Object.values(lane.entries).find((e) => (e.def.vendors as Array<{ org: string }> | undefined)?.some((v) => v.org === "occator"))!;
    const vendor = analyzePortStorefrontEconomics(port.def, []).vendors.find((v) => v.org === "occator")!;
    expect(vendor.orgCapitalCr).toBe(300000);
  });

  it("charges every input of a mill that names a list of further goods", () => {
    const def = makePortDef() as { vendors: Array<{ mill: Array<Record<string, unknown>> }> };
    def.vendors[0]!.mill[0]!.with = [
      { good: "carbon_ore", per_ratio: 1 },
      { good: "volatiles", per_ratio: 2 },
    ];
    const mill = analyzePortStorefrontEconomics(def, [
      { id: "metals", reference_major: 200 },
      { id: "metal_ore", reference_major: 70 },
      { id: "carbon_ore", reference_major: 10 },
      { id: "volatiles", reference_major: 20 },
    ]).vendors[0]!.mills[0]!;
    // 2.5 ore at 70, half a carbon ore at 10 and one volatile at 20 for each metal, against 200.
    expect(mill.marginPerOutputCr).toBe(0);
    expect(mill.withGood).toBe("carbon_ore + volatiles");
  });
});
