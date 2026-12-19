// Pure DOM-free Station Storefront Economics, Bid/Ask Spread Exploit Guard,
// Capital Coverage, and Ore Mill Daily Throughput & Profit Analyzer (PR 33).
import type { GoodCatalogEntry } from "./store";

export interface StorefrontMillMetrics {
  kind: string;
  ore: string;
  into: string;
  withGood: string;
  withPerRatio: number;
  ratioOre: number;
  ratioProduct: number;
  yieldPct: number;
  batchT: number;
  perIcDayT: number;
  floorT: number;
  dailyOutputT: number;
  oreUnitCostCr: number;
  withUnitCostCr: number;
  productUnitPriceCr: number;
  marginPerOutputCr: number;
  dailyProfitCr: number;
  profitable: boolean;
}

export interface StorefrontSpreadLine {
  good: string;
  referenceCr: number | null;
  askCr: number | null;
  bidCr: number | null;
  stockQty: number;
  intakeQty: number;
  spreadPct: number | null;
  inverted: boolean;
  askWithoutStock: boolean;
  unpricedQuote: boolean;
}

export interface VendorEconomicsSummary {
  vendorIndex: number;
  org: string;
  storefront: string;
  signatory: string;
  orgCapitalCr: number;
  stockValuationCr: number;
  bidLiabilityCr: number;
  capitalCoveragePct: number;
  dailyMillProfitCr: number;
  spreads: StorefrontSpreadLine[];
  mills: StorefrontMillMetrics[];
  invertedSpreadCount: number;
  unstockedAskCount: number;
  unpricedQuoteCount: number;
  warnings: string[];
}

export interface PortStorefrontEconomicsReport {
  venue: string;
  vendors: VendorEconomicsSummary[];
  totalStockValuationCr: number;
  totalBidLiabilityCr: number;
  totalDailyMillProfitCr: number;
  samePortArbitrageGoods: string[];
  totalUnstockedAsks: number;
  totalUnpricedQuotes: number;
  totalWarnings: number;
}

export interface StorefrontRepairResult {
  nextDef: Record<string, unknown>;
  fixedSpreads: number;
  seededStock: number;
  repairedPrices: number;
  totalFixed: number;
}

function asObj(v: unknown): Record<string, unknown> | null {
  return v && typeof v === "object" && !Array.isArray(v)
    ? (v as Record<string, unknown>)
    : null;
}

function asArr(v: unknown): unknown[] {
  return Array.isArray(v) ? v : [];
}

function asStr(v: unknown, fallback = ""): string {
  return typeof v === "string" ? v : fallback;
}

function asNum(v: unknown, fallback = 0): number {
  return typeof v === "number" && Number.isFinite(v) ? v : fallback;
}

export function analyzePortStorefrontEconomics(
  portDef: Record<string, unknown>,
  goods: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "reference_major">> = [],
): PortStorefrontEconomicsReport {
  const refByGood = new Map<string, number>();
  for (const g of goods) {
    if (g.reference_major > 0) refByGood.set(g.id, g.reference_major);
  }

  const orgCapById = new Map<string, number>();
  for (const rawOrg of asArr(portDef.orgs)) {
    const o = asObj(rawOrg);
    if (!o) continue;
    const id = asStr(o.id);
    if (id) orgCapById.set(id, Math.max(0, asNum(o.capital_major, 0)));
  }

  // Pass 1: collect port-wide positive asks/bids so cross-vendor loops & mill inputs resolve cleanly
  const portMinAsk = new Map<string, number>();
  const portMaxBid = new Map<string, number>();
  const rawVendors = asArr(portDef.vendors);
  for (let vIdx = 0; vIdx < rawVendors.length; vIdx++) {
    const v = asObj(rawVendors[vIdx]);
    if (!v) continue;
    for (const rawAsk of asArr(v.asks)) {
      const a = asObj(rawAsk);
      if (!a) continue;
      const g = asStr(a.good);
      const p = asNum(a.price_major, 0);
      if (g && p > 0) {
        const prev = portMinAsk.get(g);
        if (prev === undefined || p < prev) portMinAsk.set(g, p);
      }
    }
    for (const rawBid of asArr(v.bids)) {
      const b = asObj(rawBid);
      if (!b) continue;
      const g = asStr(b.good);
      const p = asNum(b.price_major, 0);
      if (g && p > 0) {
        const prev = portMaxBid.get(g);
        if (prev === undefined || p > prev) portMaxBid.set(g, p);
      }
    }
  }

  const vendors: VendorEconomicsSummary[] = [];

  for (let vIdx = 0; vIdx < rawVendors.length; vIdx++) {
    const v = asObj(rawVendors[vIdx]);
    if (!v) continue;

    const org = asStr(v.org, `vendor_${vIdx + 1}`);
    const storefront = asStr(v.storefront);
    const signatory = asStr(v.signatory);
    const orgCapitalCr = orgCapById.get(org) ?? 0;

    const stockQtyByGood = new Map<string, number>();
    for (const rawSt of asArr(v.stock)) {
      const st = asObj(rawSt);
      if (!st) continue;
      const g = asStr(st.good);
      if (!g) continue;
      stockQtyByGood.set(g, (stockQtyByGood.get(g) ?? 0) + Math.max(0, asNum(st.qty, 0)));
    }

    const askByGood = new Map<string, number>();
    const unpricedGoods = new Set<string>();
    for (const rawAsk of asArr(v.asks)) {
      const a = asObj(rawAsk);
      if (!a) continue;
      const g = asStr(a.good);
      const p = asNum(a.price_major, 0);
      if (!g) continue;
      if (p > 0) {
        const prev = askByGood.get(g);
        if (prev === undefined || prev <= 0 || p < prev) {
          askByGood.set(g, p);
        }
      } else {
        if (!askByGood.has(g)) askByGood.set(g, 0);
        unpricedGoods.add(g);
      }
    }

    const bidByGood = new Map<string, { price: number; intake: number }>();
    for (const rawBid of asArr(v.bids)) {
      const b = asObj(rawBid);
      if (!b) continue;
      const g = asStr(b.good);
      const p = asNum(b.price_major, 0);
      const intake = Math.max(0, asNum(b.intake, 0));
      if (!g) continue;
      if (p > 0) {
        const prev = bidByGood.get(g);
        if (prev === undefined || p > prev.price) {
          bidByGood.set(g, { price: p, intake });
        } else if (p === prev.price) {
          bidByGood.set(g, { price: p, intake: prev.intake + intake });
        }
      } else {
        if (!bidByGood.has(g)) bidByGood.set(g, { price: 0, intake });
        unpricedGoods.add(g);
      }
    }

    const goodIds = new Set<string>([
      ...stockQtyByGood.keys(),
      ...askByGood.keys(),
      ...bidByGood.keys(),
    ]);

    const warnings: string[] = [];
    const spreads: StorefrontSpreadLine[] = [];
    let stockValuationCr = 0;
    let bidLiabilityCr = 0;
    let invertedSpreadCount = 0;
    let unstockedAskCount = 0;
    let unpricedQuoteCount = 0;

    for (const g of [...goodIds].sort()) {
      const ref = refByGood.get(g) ?? null;
      const hasAsk = askByGood.has(g);
      const askCr = hasAsk ? (askByGood.get(g) ?? 0) : null;
      const bidInfo = bidByGood.get(g) ?? null;
      const bidCr = bidInfo ? bidInfo.price : null;
      const intakeQty = bidInfo ? bidInfo.intake : 0;
      const stockQty = stockQtyByGood.get(g) ?? 0;

      const unitVal =
        (askCr !== null && askCr > 0 ? askCr : null) ??
        ref ??
        (bidCr !== null && bidCr > 0 ? bidCr : null) ??
        0;
      stockValuationCr += stockQty * unitVal;
      if (bidCr !== null && bidCr > 0) bidLiabilityCr += bidCr * intakeQty;

      const unpricedQuote = unpricedGoods.has(g);
      const inverted =
        askCr !== null &&
        askCr > 0 &&
        bidCr !== null &&
        bidCr > 0 &&
        bidCr >= askCr;
      const askWithoutStock = askCr !== null && stockQty <= 0;
      const spreadPct =
        askCr !== null && bidCr !== null && askCr > 0 && bidCr > 0
          ? Number((((askCr - bidCr) / askCr) * 100).toFixed(1))
          : null;

      if (unpricedQuote) {
        unpricedQuoteCount += 1;
        warnings.push(
          `Unpriced quote for '${g}' (price_major <= 0) will not trade until priced.`,
        );
      }
      if (inverted) {
        invertedSpreadCount += 1;
        warnings.push(
          `Inverted spread on '${g}' (bid ${bidCr} >= ask ${askCr} cr) creates an infinite-credit loop.`,
        );
      }
      if (askWithoutStock) {
        unstockedAskCount += 1;
        warnings.push(`Ask listed for '${g}' with 0 stock on hand.`);
      }

      spreads.push({
        good: g,
        referenceCr: ref,
        askCr,
        bidCr,
        stockQty,
        intakeQty,
        spreadPct,
        inverted,
        askWithoutStock,
        unpricedQuote,
      });
    }

    const resolveInputCost = (goodId: string): number => {
      if (!goodId) return 0;
      const vb = bidByGood.get(goodId)?.price ?? 0;
      if (vb > 0) return vb;
      const rf = refByGood.get(goodId) ?? 0;
      if (rf > 0) return rf;
      const va = askByGood.get(goodId) ?? 0;
      if (va > 0) return va;
      return portMaxBid.get(goodId) ?? portMinAsk.get(goodId) ?? 0;
    };

    const resolveOutputPrice = (goodId: string): number => {
      if (!goodId) return 0;
      const va = askByGood.get(goodId) ?? 0;
      if (va > 0) return va;
      const rf = refByGood.get(goodId) ?? 0;
      if (rf > 0) return rf;
      const vb = bidByGood.get(goodId)?.price ?? 0;
      if (vb > 0) return vb;
      return portMinAsk.get(goodId) ?? portMaxBid.get(goodId) ?? 0;
    };

    const mills: StorefrontMillMetrics[] = [];
    let dailyMillProfitCr = 0;
    for (const rawMill of asArr(v.mill)) {
      const m = asObj(rawMill);
      if (!m) continue;
      const kind = asStr(m.kind, "smelt");
      const ore = asStr(m.ore);
      const into = asStr(m.into);
      const ratio = asObj(m.ratio);
      const rawRatioOre = asNum(ratio?.ore ?? m.ratio_ore, 1);
      const rawRatioProduct = asNum(ratio?.product ?? m.ratio_product, 1);
      const ratioOre = Math.max(1, rawRatioOre);
      const ratioProduct = Math.max(1, rawRatioProduct);
      const withObj = asObj(m.with);
      const withGood = asStr(withObj?.good);
      const withPerRatio = withGood ? Math.max(0, asNum(withObj?.per_ratio, 1)) : 0;
      const batchT = Math.max(0, asNum(m.batch_t, 0));
      const rawPerIcDayT = asNum(m.per_ic_day_t, 0);
      const perIcDayT = Math.max(0, rawPerIcDayT);
      const floorT = Math.max(0, asNum(m.floor_t, 0));

      if (!ore.trim() || !into.trim()) {
        warnings.push(`Mill (${kind}) is missing input ore or output product good id.`);
      } else if (ore.trim() === into.trim()) {
        warnings.push(`Mill '${ore} -> ${into}' has identical input and output good.`);
      }
      if (rawRatioOre <= 0 || rawRatioProduct <= 0 || rawPerIcDayT <= 0) {
        warnings.push(
          `Mill '${ore || "?"} -> ${into || "?"}' requires positive ratio (${rawRatioOre}:${rawRatioProduct}) and per_ic_day_t (${rawPerIcDayT}).`,
        );
      }
      const yieldPct = Number(((ratioProduct / ratioOre) * 100).toFixed(1));
      const dailyOutputT = Number(((perIcDayT * ratioProduct) / ratioOre).toFixed(2));

      const oreUnitCostCr = resolveInputCost(ore);
      const withUnitCostCr = withGood ? resolveInputCost(withGood) : 0;
      const productUnitPriceCr = resolveOutputPrice(into);
      const inputCostPerOutput =
        (ratioOre / ratioProduct) * oreUnitCostCr +
        (withGood && withPerRatio > 0
          ? (withPerRatio / ratioProduct) * withUnitCostCr
          : 0);
      const marginPerOutputCr = Number((productUnitPriceCr - inputCostPerOutput).toFixed(1));
      const dailyProfitCr = Math.round(dailyOutputT * marginPerOutputCr);
      dailyMillProfitCr += dailyProfitCr;

      if (marginPerOutputCr < 0) {
        const inputLabel = withGood ? `${ore} + ${withGood}` : ore;
        warnings.push(
          `Mill ${inputLabel} -> ${into} loses ${Math.abs(marginPerOutputCr)} cr per refined unit.`,
        );
      }

      mills.push({
        kind,
        ore,
        into,
        withGood,
        withPerRatio,
        ratioOre,
        ratioProduct,
        yieldPct,
        batchT,
        perIcDayT,
        floorT,
        dailyOutputT,
        oreUnitCostCr,
        withUnitCostCr,
        productUnitPriceCr,
        marginPerOutputCr,
        dailyProfitCr,
        profitable: marginPerOutputCr >= 0,
      });
    }

    if (orgCapitalCr > 0 && bidLiabilityCr > orgCapitalCr * 5) {
      warnings.push(
        `Bid intake liability (${Math.round(bidLiabilityCr).toLocaleString()} cr) exceeds 5x org capital (${orgCapitalCr.toLocaleString()} cr).`,
      );
    }

    const capitalCoveragePct =
      bidLiabilityCr > 0
        ? Math.min(999, Math.round((orgCapitalCr / bidLiabilityCr) * 100))
        : 100;

    vendors.push({
      vendorIndex: vIdx,
      org,
      storefront,
      signatory,
      orgCapitalCr,
      stockValuationCr: Math.round(stockValuationCr),
      bidLiabilityCr: Math.round(bidLiabilityCr),
      capitalCoveragePct,
      dailyMillProfitCr,
      spreads,
      mills,
      invertedSpreadCount,
      unstockedAskCount,
      unpricedQuoteCount,
      warnings,
    });
  }

  const samePortArbitrageGoods: string[] = [];
  for (const [g, minAsk] of portMinAsk.entries()) {
    const maxBid = portMaxBid.get(g);
    if (maxBid !== undefined && maxBid >= minAsk) {
      samePortArbitrageGoods.push(g);
    }
  }
  samePortArbitrageGoods.sort();

  const totalUnstockedAsks = vendors.reduce((a, v) => a + v.unstockedAskCount, 0);
  const totalUnpricedQuotes = vendors.reduce((a, v) => a + v.unpricedQuoteCount, 0);
  const totalWarnings =
    vendors.reduce((acc, v) => acc + v.warnings.length, 0) +
    samePortArbitrageGoods.length;

  return {
    venue: asStr(portDef.venue, "Port"),
    vendors,
    totalStockValuationCr: vendors.reduce((a, v) => a + v.stockValuationCr, 0),
    totalBidLiabilityCr: vendors.reduce((a, v) => a + v.bidLiabilityCr, 0),
    totalDailyMillProfitCr: vendors.reduce((a, v) => a + v.dailyMillProfitCr, 0),
    samePortArbitrageGoods,
    totalUnstockedAsks,
    totalUnpricedQuotes,
    totalWarnings,
  };
}

/**
 * Clamp any bid price on this port that equals or exceeds the lowest port ask
 * for the same good, eliminating same-port infinite credit exploits immutably.
 */
export function repairPortInvertedSpreads(
  portDef: Record<string, unknown>,
  targetSpreadPct = 10,
): { nextDef: Record<string, unknown>; fixedCount: number } {
  const nextDef = JSON.parse(JSON.stringify(portDef)) as Record<string, unknown>;
  const rawVendors = asArr(nextDef.vendors);
  const minAskByGood = new Map<string, number>();

  for (const rawV of rawVendors) {
    const v = asObj(rawV);
    if (!v) continue;
    for (const rawAsk of asArr(v.asks)) {
      const a = asObj(rawAsk);
      if (!a) continue;
      const g = asStr(a.good);
      const p = asNum(a.price_major, 0);
      if (!g || p <= 0) continue;
      const prev = minAskByGood.get(g);
      if (prev === undefined || p < prev) minAskByGood.set(g, p);
    }
  }

  const factor = Math.max(0.5, Math.min(0.98, 1 - targetSpreadPct / 100));
  let fixedCount = 0;
  const raiseAskFloorGoods = new Set<string>();
  for (const rawV of rawVendors) {
    const v = asObj(rawV);
    if (!v) continue;
    for (const rawBid of asArr(v.bids)) {
      const b = asObj(rawBid);
      if (!b) continue;
      const g = asStr(b.good);
      const ask = minAskByGood.get(g);
      const curBid = asNum(b.price_major, 0);
      if (ask !== undefined && curBid >= ask) {
        if (ask <= 1) {
          // Cannot bid strictly below a 1-credit ask without going to 0: raise ask floor to 2 and set bid to 1
          raiseAskFloorGoods.add(g);
          if (curBid !== 1) {
            b.price_major = 1;
            fixedCount += 1;
          }
        } else {
          const nextBid = Math.max(1, Math.min(ask - 1, Math.floor(ask * factor)));
          b.price_major = nextBid;
          fixedCount += 1;
        }
      }
    }
  }
  if (raiseAskFloorGoods.size > 0) {
    for (const rawV of rawVendors) {
      const v = asObj(rawV);
      if (!v) continue;
      for (const rawAsk of asArr(v.asks)) {
        const a = asObj(rawAsk);
        if (!a) continue;
        const g = asStr(a.good);
        if (raiseAskFloorGoods.has(g) && asNum(a.price_major, 0) > 0 && asNum(a.price_major, 0) <= 1) {
          a.price_major = 2;
          fixedCount += 1;
        }
      }
    }
  }
  return { nextDef, fixedCount };
}

/**
 * One-click port storefront healer: repairs unpriced (<= 0) quotes from catalog
 * references, clamps inverted same-port spreads, and seeds starter stock for
 * asks with 0 inventory on hand.
 */
export function repairPortStorefrontIssues(
  portDef: Record<string, unknown>,
  goods: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "reference_major">> = [],
  targetSpreadPct = 10,
  starterStockQty = 100,
): StorefrontRepairResult {
  const refByGood = new Map<string, number>();
  for (const g of goods) {
    if (g.reference_major > 0) refByGood.set(g.id, g.reference_major);
  }

  const nextDef = JSON.parse(JSON.stringify(portDef)) as Record<string, unknown>;
  const rawVendors = asArr(nextDef.vendors);
  let repairedPrices = 0;
  let seededStock = 0;

  // 1. Repair <= 0 prices and seed missing stock for active asks
  for (const rawV of rawVendors) {
    const v = asObj(rawV);
    if (!v) continue;

    const stockArr = Array.isArray(v.stock) ? (v.stock as unknown[]) : [];
    const stockTotals = new Map<string, number>();
    for (const rawSt of stockArr) {
      const st = asObj(rawSt);
      if (!st) continue;
      const g = asStr(st.good);
      if (!g) continue;
      stockTotals.set(g, (stockTotals.get(g) ?? 0) + Math.max(0, asNum(st.qty, 0)));
    }

    let vendorSeeded = false;
    for (const rawAsk of asArr(v.asks)) {
      const a = asObj(rawAsk);
      if (!a) continue;
      const g = asStr(a.good);
      if (!g) continue;
      if (asNum(a.price_major, 0) <= 0) {
        a.price_major = Math.max(1, Math.round(refByGood.get(g) ?? 100));
        repairedPrices += 1;
      }
      if ((stockTotals.get(g) ?? 0) <= 0) {
        const qty = Math.max(1, Math.round(starterStockQty));
        stockArr.push({ good: g, qty, grade: 50, issue: 1 });
        stockTotals.set(g, qty);
        seededStock += 1;
        vendorSeeded = true;
      }
    }
    if (vendorSeeded && !Array.isArray(v.stock)) {
      v.stock = stockArr;
    }

    for (const rawBid of asArr(v.bids)) {
      const b = asObj(rawBid);
      if (!b) continue;
      const g = asStr(b.good);
      if (!g) continue;
      if (asNum(b.price_major, 0) <= 0) {
        const ref = refByGood.get(g) ?? 100;
        b.price_major = Math.max(1, Math.floor(ref * 0.9));
        repairedPrices += 1;
      }
    }
  }

  // 2. Clamp any inverted same-port spreads
  const spreadRes = repairPortInvertedSpreads(nextDef, targetSpreadPct);
  const fixedSpreads = spreadRes.fixedCount;
  const totalFixed = fixedSpreads + seededStock + repairedPrices;
  return {
    nextDef: spreadRes.nextDef,
    fixedSpreads,
    seededStock,
    repairedPrices,
    totalFixed,
  };
}
