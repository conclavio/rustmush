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

// =========================================================================
// Storefront Vendor Archetype Presets & 30-Day Solvency Stress-Test (PR 149)
// =========================================================================

export type StorefrontVendorPresetId =
  | "water_chandlery"
  | "ore_smelter"
  | "alloy_foundry"
  | "munitions_commissary";

export interface StorefrontVendorPresetMeta {
  id: StorefrontVendorPresetId;
  label: string;
  orgName: string;
  faction: string;
  capitalMajor: number;
  summary: string;
}

export const STOREFRONT_VENDOR_PRESETS: ReadonlyArray<StorefrontVendorPresetMeta> = [
  {
    id: "water_chandlery",
    label: "Water Chandlery",
    orgName: "Water & Propellant Chandlery",
    faction: "freeport",
    capitalMajor: 250000,
    summary: "Volatiles & propellant asks, ice ore intake, 5:2 ice smelter (+200 cr/day).",
  },
  {
    id: "ore_smelter",
    label: "Ore Smelter",
    orgName: "Ore Smelter & Exchange",
    faction: "freeport",
    capitalMajor: 400000,
    summary: "Metals concentrate asks, metal ore intake, 5:2 ore smelter (+400 cr/day).",
  },
  {
    id: "alloy_foundry",
    label: "Alloy Foundry",
    orgName: "Structural Alloy Foundry",
    faction: "freeport",
    capitalMajor: 600000,
    summary: "Structural alloys & industrial parts asks, metals intake, 2:1 alloy refinery (+600 cr/day).",
  },
  {
    id: "munitions_commissary",
    label: "Commissary",
    orgName: "Provisions & Munitions Commissary",
    faction: "freeport",
    capitalMajor: 300000,
    summary: "Crew provisions & 30mm/105mm ammo asks, industrial parts chandlery intake.",
  },
];

export interface StorefrontPresetStampResult {
  nextDef: Record<string, unknown>;
  createdOrgId: string;
  presetId: StorefrontVendorPresetId;
}

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function slugifyPort(raw: string): string {
  const cleaned = raw
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9_]+/g, "_")
    .replace(/^_+|_+$/g, "");
  return cleaned || "port";
}

function allocateUniqueOrgId(
  portDef: Record<string, unknown>,
  baseId: string,
): string {
  const used = new Set<string>();
  for (const rawOrg of asArr(portDef.orgs)) {
    const o = asObj(rawOrg);
    const id = o ? asStr(o.id) : "";
    if (id) used.add(id);
  }
  for (const rawV of asArr(portDef.vendors)) {
    const v = asObj(rawV);
    const id = v ? asStr(v.org) : "";
    if (id) used.add(id);
  }
  if (!used.has(baseId)) return baseId;
  let suffix = 2;
  while (used.has(`${baseId}_${suffix}`)) suffix += 1;
  return `${baseId}_${suffix}`;
}

/**
 * Immutably stamps a canonical zero-warning, non-inverted storefront vendor
 * archetype (and its collision-free backing org) onto a port definition.
 */
export function stampStorefrontVendorPreset(
  portDef: Record<string, unknown>,
  presetId: StorefrontVendorPresetId,
  portId = "",
): StorefrontPresetStampResult {
  const meta =
    STOREFRONT_VENDOR_PRESETS.find((p) => p.id === presetId) ??
    STOREFRONT_VENDOR_PRESETS[0]!;
  const nextDef = JSON.parse(JSON.stringify(portDef)) as Record<string, unknown>;
  const orgId = allocateUniqueOrgId(nextDef, meta.id);
  const area = asStr(nextDef.area).trim() || "neighborhood.station";
  const portSlug = slugifyPort(portId || asStr(nextDef.venue, "port"));

  const orgs = Array.isArray(nextDef.orgs) ? (nextDef.orgs as unknown[]) : [];
  orgs.push({
    id: orgId,
    name: meta.orgName,
    capital_major: meta.capitalMajor,
    faction: meta.faction,
    roles: ["acceptor"],
  });
  nextDef.orgs = orgs;

  const vendor: Record<string, unknown> = {
    org: orgId,
    storefront: `${area}.item.${orgId}_counter`,
    agent: `${portSlug}.clerk`,
    signatory: `${area}.npc.${orgId}_factor`,
    stock: [],
    asks: [],
    bids: [],
  };

  if (meta.id === "water_chandlery") {
    vendor.stock = [
      { good: "volatiles", qty: 2400, grade: 50, issue: 1 },
      { good: "propellant", qty: 3000, grade: 50, issue: 1 },
    ];
    vendor.asks = [
      { good: "volatiles", price_major: 100, boards: ["exchange"] },
      { good: "propellant", price_major: 40, boards: ["exchange"] },
    ];
    vendor.bids = [
      {
        good: "ice_ore",
        price_major: 35,
        intake: 240,
        boards: ["exchange"],
        refresh: { per_ic_day: 40, cap: 240 },
      },
    ];
    vendor.mill = [
      {
        kind: "smelt",
        ore: "ice_ore",
        into: "volatiles",
        ratio: { ore: 5, product: 2 },
        batch_t: 20,
        per_ic_day_t: 40,
      },
    ];
  } else if (meta.id === "ore_smelter") {
    vendor.stock = [{ good: "metals", qty: 2000, grade: 50, issue: 1 }];
    vendor.asks = [{ good: "metals", price_major: 200, boards: ["exchange"] }];
    vendor.bids = [
      {
        good: "metal_ore",
        price_major: 70,
        intake: 240,
        boards: ["exchange"],
        refresh: { per_ic_day: 40, cap: 240 },
      },
    ];
    vendor.mill = [
      {
        kind: "smelt",
        ore: "metal_ore",
        into: "metals",
        ratio: { ore: 5, product: 2 },
        batch_t: 20,
        per_ic_day_t: 40,
      },
    ];
  } else if (meta.id === "alloy_foundry") {
    vendor.stock = [
      { good: "structural_alloys", qty: 1200, grade: 50, issue: 1 },
      { good: "industrial_parts", qty: 600, grade: 50, issue: 1 },
    ];
    vendor.asks = [
      { good: "structural_alloys", price_major: 400, boards: ["exchange"] },
      { good: "industrial_parts", price_major: 420, boards: ["exchange"] },
    ];
    vendor.bids = [
      {
        good: "metals",
        price_major: 180,
        intake: 200,
        boards: ["exchange"],
        refresh: { per_ic_day: 30, cap: 200 },
      },
    ];
    vendor.mill = [
      {
        kind: "refine",
        ore: "metals",
        into: "structural_alloys",
        ratio: { ore: 2, product: 1 },
        batch_t: 10,
        per_ic_day_t: 30,
      },
    ];
  } else {
    vendor.stock = [
      { good: "provisions", qty: 2600, grade: 50, issue: 1 },
      { good: "ammo_ap_30", qty: 4800, grade: 50, issue: 1 },
      { good: "ammo_he_105", qty: 600, grade: 50, issue: 1 },
    ];
    vendor.asks = [
      { good: "provisions", price_major: 10, boards: ["chandlery"] },
      { good: "ammo_ap_30", price_major: 12, boards: ["chandlery"] },
      { good: "ammo_he_105", price_major: 150, boards: ["chandlery"] },
    ];
    vendor.bids = [
      {
        good: "industrial_parts",
        price_major: 360,
        intake: 120,
        boards: ["chandlery"],
        refresh: { per_ic_day: 20, cap: 120 },
      },
    ];
  }

  const vendors = Array.isArray(nextDef.vendors)
    ? (nextDef.vendors as unknown[])
    : [];
  vendors.push(vendor);
  nextDef.vendors = vendors;

  return {
    nextDef,
    createdOrgId: orgId,
    presetId: meta.id,
  };
}

export interface VendorStockoutEntry {
  good: string;
  stockoutDay: number;
}

export type VendorSolvencyStatus = "healthy" | "stockout" | "insolvent";

export interface VendorSolvencySummary {
  vendorIndex: number;
  org: string;
  startingCapitalCr: number;
  projectedEndingCapitalCr: number;
  minCashCr: number;
  netDailyCashflowCr: number;
  daysToInsolvency: number | null;
  stockoutGoods: VendorStockoutEntry[];
  status: VendorSolvencyStatus;
}

export interface PortSolvencyStressReport {
  venue: string;
  horizonDays: number;
  demandFillPct: number;
  vendors: VendorSolvencySummary[];
  healthyVendorCount: number;
  stockoutVendorCount: number;
  insolventVendorCount: number;
  totalNetDailyCashflowCr: number;
  totalProjectedEndingCapitalCr: number;
  solvencyHealthScore: number;
}

/**
 * Deterministic multi-day port storefront solvency & stockout stress simulator.
 * Models sustained player/hauler trade traffic (demandFillPct 10..100%) across
 * horizonDays (1..365), factoring in bid refresh caps, daily mill ore-to-product
 * replenishment, and ask drawdowns.
 */
export function simulatePortSolvencyStress(
  portDef: Record<string, unknown>,
  goods: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "reference_major">> = [],
  horizonDays = 30,
  demandFillPct = 50,
): PortSolvencyStressReport {
  const horizon = Math.max(1, Math.min(365, roundAwayFromZero(horizonDays)));
  const fillPct = Math.max(10, Math.min(100, roundAwayFromZero(demandFillPct)));
  const econ = analyzePortStorefrontEconomics(portDef, goods);
  const rawVendors = asArr(portDef.vendors);

  const vendors: VendorSolvencySummary[] = [];
  let healthyVendorCount = 0;
  let stockoutVendorCount = 0;
  let insolventVendorCount = 0;
  let totalNetDailyCashflowCr = 0;
  let totalProjectedEndingCapitalCr = 0;

  for (const v of econ.vendors) {
    const rawV = asObj(rawVendors[v.vendorIndex]);
    const refreshByGood = new Map<string, number>();
    if (rawV) {
      for (const rawBid of asArr(rawV.bids)) {
        const b = asObj(rawBid);
        if (!b) continue;
        const g = asStr(b.good);
        if (!g) continue;
        const refObj = asObj(b.refresh);
        const perDay = refObj ? Math.max(0, asNum(refObj.per_ic_day, 0)) : 0;
        if (perDay > 0) {
          refreshByGood.set(g, (refreshByGood.get(g) ?? 0) + perDay);
        }
      }
    }

    const startingCapitalCr = roundAwayFromZero(v.orgCapitalCr);
    let cash = startingCapitalCr;
    const stock = new Map<string, number>();
    const askPriceByGood = new Map<string, number>();
    const dailyAskQty = new Map<string, number>();
    const bidPriceByGood = new Map<string, number>();
    const dailyBidQty = new Map<string, number>();
    const bidHasRefresh = new Map<string, boolean>();
    const remainingBidIntake = new Map<string, number>();

    for (const s of v.spreads) {
      stock.set(s.good, Math.max(0, Math.floor(s.stockQty)));
      if (s.askCr !== null && s.askCr > 0) {
        askPriceByGood.set(s.good, s.askCr);
        const baseAsk = Math.max(1, Math.floor(s.stockQty * 0.05));
        dailyAskQty.set(
          s.good,
          Math.max(1, Math.floor((baseAsk * fillPct + 50) / 100)),
        );
      }
      if (s.bidCr !== null && s.bidCr > 0 && s.intakeQty > 0) {
        bidPriceByGood.set(s.good, s.bidCr);
        const explicitRefresh = refreshByGood.get(s.good) ?? 0;
        const hasRef = explicitRefresh > 0;
        bidHasRefresh.set(s.good, hasRef);
        const baseBid = hasRef
          ? Math.floor(explicitRefresh)
          : Math.max(1, Math.floor(s.intakeQty / 6));
        dailyBidQty.set(
          s.good,
          Math.max(1, Math.floor((baseBid * fillPct + 50) / 100)),
        );
        remainingBidIntake.set(s.good, Math.floor(s.intakeQty));
      }
    }

    const bidGoods = [...bidPriceByGood.keys()].sort();
    const askGoods = [...askPriceByGood.keys()].sort();
    const stockoutDayByGood = new Map<string, number>();
    let daysToInsolvency: number | null = null;
    let minCashCr = cash;

    for (let day = 1; day <= horizon; day++) {
      // 1. Bid deliveries arrive
      for (const g of bidGoods) {
        const target = dailyBidQty.get(g) ?? 0;
        const hasRef = bidHasRefresh.get(g) ?? false;
        const rem = remainingBidIntake.get(g) ?? 0;
        const buyQty = hasRef ? target : Math.min(target, rem);
        if (buyQty > 0) {
          cash -= roundAwayFromZero(buyQty * (bidPriceByGood.get(g) ?? 0));
          stock.set(g, (stock.get(g) ?? 0) + buyQty);
          if (!hasRef) remainingBidIntake.set(g, rem - buyQty);
        }
      }

      // 2. Mills refine available ore stock into finished goods
      for (const m of v.mills) {
        if (!m.ore || !m.into || m.perIcDayT <= 0) continue;
        const availOre = Math.max(0, stock.get(m.ore) ?? 0);
        const maxOre = Math.min(Math.floor(m.perIcDayT), availOre);
        let cycles = Math.floor(maxOre / m.ratioOre);
        if (m.withGood && m.withPerRatio > 0) {
          const availWith = Math.max(0, stock.get(m.withGood) ?? 0);
          cycles = Math.min(cycles, Math.floor(availWith / m.withPerRatio));
        }
        if (cycles > 0) {
          stock.set(m.ore, availOre - cycles * m.ratioOre);
          if (m.withGood && m.withPerRatio > 0) {
            stock.set(
              m.withGood,
              (stock.get(m.withGood) ?? 0) - cycles * m.withPerRatio,
            );
          }
          stock.set(m.into, (stock.get(m.into) ?? 0) + cycles * m.ratioProduct);
        }
      }

      // 3. Ask sales depart
      for (const g of askGoods) {
        const avail = Math.max(0, stock.get(g) ?? 0);
        const target = dailyAskQty.get(g) ?? 0;
        const soldQty = Math.min(avail, target);
        if (soldQty > 0) {
          cash += roundAwayFromZero(soldQty * (askPriceByGood.get(g) ?? 0));
          stock.set(g, avail - soldQty);
        }
        if ((stock.get(g) ?? 0) <= 0 && !stockoutDayByGood.has(g)) {
          stockoutDayByGood.set(g, day);
        }
      }

      // 4. Solvency check
      if (cash < minCashCr) {
        minCashCr = cash;
      }
      if (cash < 0 && daysToInsolvency === null) {
        daysToInsolvency = day;
      }
    }

    const stockoutGoods: VendorStockoutEntry[] = [...stockoutDayByGood.entries()]
      .sort((a, b) => (a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0))
      .map(([good, stockoutDay]) => ({ good, stockoutDay }));

    const netDailyCashflowCr = roundAwayFromZero(
      (cash - startingCapitalCr) / horizon,
    );
    const status: VendorSolvencyStatus =
      daysToInsolvency !== null
        ? "insolvent"
        : stockoutGoods.length > 0
          ? "stockout"
          : "healthy";

    if (status === "insolvent") insolventVendorCount += 1;
    else if (status === "stockout") stockoutVendorCount += 1;
    else healthyVendorCount += 1;

    totalNetDailyCashflowCr += netDailyCashflowCr;
    totalProjectedEndingCapitalCr += cash;

    vendors.push({
      vendorIndex: v.vendorIndex,
      org: v.org,
      startingCapitalCr,
      projectedEndingCapitalCr: cash,
      minCashCr,
      netDailyCashflowCr,
      daysToInsolvency,
      stockoutGoods,
      status,
    });
  }

  const solvencyHealthScore =
    vendors.length === 0
      ? 100
      : Math.max(
          0,
          100 - insolventVendorCount * 35 - stockoutVendorCount * 15,
        );

  return {
    venue: econ.venue,
    horizonDays: horizon,
    demandFillPct: fillPct,
    vendors,
    healthyVendorCount,
    stockoutVendorCount,
    insolventVendorCount,
    totalNetDailyCashflowCr,
    totalProjectedEndingCapitalCr,
    solvencyHealthScore,
  };
}

export interface PortStabilizationAction {
  vendorIndex: number;
  org: string;
  kind: "restock_bid" | "capital_top_up";
  good: string;
  amount: number;
  summary: string;
}

export interface PortSolvencyStabilizationResult {
  nextDef: Record<string, unknown>;
  beforeScore: number;
  afterScore: number;
  vendorsStabilized: number;
  restockBidsAdded: number;
  capitalTopUpsApplied: number;
  totalCapitalInjectedCr: number;
  actions: PortStabilizationAction[];
}

/**
 * 1-click port storefront solvency & stockout auto-stabilizer:
 * 1) Injects or boosts below-ask replenishment bids (`75%` of lowest port ask)
 *    for every good that stocks out during the stress horizon.
 * 2) Re-simulates cashflow and tops up org `capital_major` (with `safetyMarginPct`
 *    headroom rounded up to nearest 1,000 cr) for any vendor dipping insolvent.
 */
export function stabilizePortSolvency(
  portDef: Record<string, unknown>,
  goods: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "reference_major">> = [],
  horizonDays = 30,
  demandFillPct = 50,
  safetyMarginPct = 20,
): PortSolvencyStabilizationResult {
  const horizon = Math.max(1, Math.min(365, roundAwayFromZero(horizonDays)));
  const fillPct = Math.max(10, Math.min(100, roundAwayFromZero(demandFillPct)));
  const marginPct = Math.max(0, Math.min(100, roundAwayFromZero(safetyMarginPct)));

  const initial = simulatePortSolvencyStress(portDef, goods, horizon, fillPct);
  if (initial.insolventVendorCount === 0 && initial.stockoutVendorCount === 0) {
    return {
      nextDef: portDef,
      beforeScore: initial.solvencyHealthScore,
      afterScore: initial.solvencyHealthScore,
      vendorsStabilized: 0,
      restockBidsAdded: 0,
      capitalTopUpsApplied: 0,
      totalCapitalInjectedCr: 0,
      actions: [],
    };
  }

  const nextDef = JSON.parse(JSON.stringify(portDef)) as Record<string, unknown>;
  const econ = analyzePortStorefrontEconomics(nextDef, goods);
  const rawVendors = Array.isArray(nextDef.vendors) ? (nextDef.vendors as unknown[]) : [];
  const rawOrgs = Array.isArray(nextDef.orgs) ? (nextDef.orgs as unknown[]) : [];
  nextDef.orgs = rawOrgs;

  // Compute lowest port-wide ask per good so added restock bids never create exploit loops
  const minPortAsk = new Map<string, number>();
  for (const rawV of rawVendors) {
    const v = asObj(rawV);
    if (!v) continue;
    for (const rawAsk of asArr(v.asks)) {
      const a = asObj(rawAsk);
      if (!a) continue;
      const g = asStr(a.good);
      const p = asNum(a.price_major, 0);
      if (!g || p <= 0) continue;
      const prev = minPortAsk.get(g);
      if (prev === undefined || p < prev) minPortAsk.set(g, p);
    }
  }

  const touchedVendors = new Set<number>();
  const actions: PortStabilizationAction[] = [];
  let restockBidsAdded = 0;

  // Phase 1: Heal stockout goods with below-ask replenishment bids
  for (const vs of initial.vendors) {
    if (vs.stockoutGoods.length === 0) continue;
    const rawV = asObj(rawVendors[vs.vendorIndex]);
    const vEcon = econ.vendors.find((ev) => ev.vendorIndex === vs.vendorIndex);
    if (!rawV || !vEcon) continue;

    const bids = Array.isArray(rawV.bids) ? (rawV.bids as unknown[]) : [];
    rawV.bids = bids;

    let defaultBoard = "exchange";
    for (const rawAsk of asArr(rawV.asks)) {
      const a = asObj(rawAsk);
      const boards = a ? asArr(a.boards) : [];
      if (boards.length > 0 && typeof boards[0] === "string" && boards[0].trim()) {
        defaultBoard = boards[0].trim();
        break;
      }
    }

    for (const st of vs.stockoutGoods) {
      const sp = vEcon.spreads.find((s) => s.good === st.good);
      const baseAsk = Math.max(1, Math.floor((sp?.stockQty ?? 0) * 0.05));
      const dailyAsk = Math.max(1, Math.floor((baseAsk * fillPct + 50) / 100));
      const neededPerIcDay = Math.max(1, Math.floor((dailyAsk * 100 + fillPct - 1) / fillPct));
      const lowestAsk = minPortAsk.get(st.good) ?? sp?.askCr ?? 100;
      const safeBidCr =
        lowestAsk <= 1
          ? 1
          : Math.max(1, Math.min(lowestAsk - 1, Math.floor(lowestAsk * 0.75)));
      if (lowestAsk <= 1) {
        for (const rv of rawVendors) {
          const vo = asObj(rv);
          if (!vo) continue;
          for (const ra of asArr(vo.asks)) {
            const ao = asObj(ra);
            if (ao && asStr(ao.good) === st.good && asNum(ao.price_major, 0) <= 1) {
              ao.price_major = 2;
            }
          }
        }
      }

      let existingBid: Record<string, unknown> | null = null;
      for (const rawB of bids) {
        const bo = asObj(rawB);
        if (bo && asStr(bo.good) === st.good) {
          existingBid = bo;
          break;
        }
      }

      const targetCap = neededPerIcDay * 5;
      if (existingBid) {
        const curPrice = asNum(existingBid.price_major, 0);
        if (curPrice <= 0 || curPrice >= lowestAsk) {
          existingBid.price_major = safeBidCr;
        }
        existingBid.intake = Math.max(Math.round(asNum(existingBid.intake, 0)), targetCap);
        const refObj = asObj(existingBid.refresh) ?? {};
        refObj.per_ic_day = Math.max(Math.round(asNum(refObj.per_ic_day, 0)), neededPerIcDay);
        refObj.cap = Math.max(Math.round(asNum(refObj.cap, 0)), targetCap);
        existingBid.refresh = refObj;
      } else {
        bids.push({
          good: st.good,
          price_major: safeBidCr,
          intake: targetCap,
          boards: [defaultBoard],
          refresh: { per_ic_day: neededPerIcDay, cap: targetCap },
        });
      }

      restockBidsAdded += 1;
      touchedVendors.add(vs.vendorIndex);
      actions.push({
        vendorIndex: vs.vendorIndex,
        org: vs.org,
        kind: "restock_bid",
        good: st.good,
        amount: neededPerIcDay,
        summary: `Restock bid for ${st.good} at ${safeBidCr} cr (${neededPerIcDay}/day) on ${vs.org}.`,
      });
    }
  }

  // Phase 2: Re-evaluate cashflow post-restock and inject capital top-ups for insolvent vendors
  const postStock = simulatePortSolvencyStress(nextDef, goods, horizon, fillPct);
  let capitalTopUpsApplied = 0;
  let totalCapitalInjectedCr = 0;

  for (const vs of postStock.vendors) {
    const peakDeficitCr = Math.max(0, -vs.minCashCr);
    if (peakDeficitCr <= 0 && vs.daysToInsolvency === null) continue;
    const rawTopUp = Math.floor((peakDeficitCr * (100 + marginPct) + 99) / 100);
    const topUpCr = Math.max(1000, Math.floor((rawTopUp + 999) / 1000) * 1000);

    let orgObj: Record<string, unknown> | null = null;
    for (const rawO of rawOrgs) {
      const oo = asObj(rawO);
      if (oo && asStr(oo.id) === vs.org) {
        orgObj = oo;
        break;
      }
    }
    if (!orgObj) {
      orgObj = {
        id: vs.org,
        name: vs.org,
        capital_major: 0,
        faction: "freeport",
      };
      rawOrgs.push(orgObj);
    }
    const curCap = roundAwayFromZero(asNum(orgObj.capital_major, 0));
    orgObj.capital_major = curCap + topUpCr;

    capitalTopUpsApplied += 1;
    totalCapitalInjectedCr += topUpCr;
    touchedVendors.add(vs.vendorIndex);
    actions.push({
      vendorIndex: vs.vendorIndex,
      org: vs.org,
      kind: "capital_top_up",
      good: "",
      amount: topUpCr,
      summary: `Injected +${topUpCr} cr capital buffer into ${vs.org}.`,
    });
  }

  const after = simulatePortSolvencyStress(nextDef, goods, horizon, fillPct);
  return {
    nextDef: touchedVendors.size > 0 ? nextDef : portDef,
    beforeScore: initial.solvencyHealthScore,
    afterScore: after.solvencyHealthScore,
    vendorsStabilized: touchedVendors.size,
    restockBidsAdded,
    capitalTopUpsApplied,
    totalCapitalInjectedCr,
    actions,
  };
}

// =========================================================================
// Unified Port Storefront Economics & Solvency Readiness Scorecard &
// 1-Click 5-Stage Full Port Economy Healer (PR 216, Engine #98)
// =========================================================================

export type StorefrontReadinessGrade = "A" | "B" | "C" | "D" | "F";

export type StorefrontReadinessFindingCode =
  | "EMPTY_STOREFRONT_PORT"
  | "ORPHAN_VENDOR_ORG"
  | "SAME_PORT_ARBITRAGE"
  | "UNPRICED_QUOTE"
  | "UNSTOCKED_ASK"
  | "INVALID_MILL_SCHEMA"
  | "INVALID_MILL_BOUNDS"
  | "UNPROFITABLE_MILL"
  | "EXCESS_BID_LIABILITY"
  | "VENDOR_INSOLVENT"
  | "VENDOR_STOCKOUT";

export interface StorefrontReadinessFinding {
  severity: "error" | "warning";
  code: StorefrontReadinessFindingCode;
  vendorOrg: string;
  good: string;
  message: string;
  autoFixable: boolean;
}

export interface PortStorefrontReadinessReport {
  economics: PortStorefrontEconomicsReport;
  solvency: PortSolvencyStressReport;
  venue: string;
  vendorCount: number;
  arbitrageLoopCount: number;
  unpricedQuoteCount: number;
  unstockedAskCount: number;
  invalidMillCount: number;
  unprofitableMillCount: number;
  orphanOrgCount: number;
  insolventVendorCount: number;
  stockoutVendorCount: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: StorefrontReadinessGrade;
  readyForRelease: boolean;
  findings: StorefrontReadinessFinding[];
  nextPriorityAction: string;
}

export interface PortStorefrontFullHealResult {
  nextDef: Record<string, unknown>;
  changed: boolean;
  bootstrappedVendor: boolean;
  synthesizedOrgsCount: number;
  repairedMillsCount: number;
  repairedQuotesAndStockCount: number;
  stabilizedVendorsCount: number;
  restockBidsCount: number;
  capitalTopUpsCount: number;
  totalCapitalInjectedCr: number;
  totalActions: number;
  beforeScore: number;
  afterScore: number;
  beforeGrade: StorefrontReadinessGrade;
  afterGrade: StorefrontReadinessGrade;
  afterReadiness: PortStorefrontReadinessReport;
}

function gradeFromStorefrontScore(score: number): StorefrontReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

/**
 * Unified port storefront release readiness scorecard combining quote/spread/stock
 * audit, mill schema & profitability audit, backing org solvency coverage, and
 * multi-day solvency stress simulation.
 */
export function analyzePortStorefrontReadiness(
  portDef: Record<string, unknown>,
  goods: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "reference_major">> = [],
  horizonDays = 30,
  demandFillPct = 50,
): PortStorefrontReadinessReport {
  const economics = analyzePortStorefrontEconomics(portDef, goods);
  const solvency = simulatePortSolvencyStress(portDef, goods, horizonDays, demandFillPct);
  const findings: StorefrontReadinessFinding[] = [];

  const declaredOrgIds = new Set<string>();
  for (const rawOrg of asArr(portDef.orgs)) {
    const o = asObj(rawOrg);
    const id = o ? asStr(o.id).trim() : "";
    if (id) declaredOrgIds.add(id);
  }

  let orphanOrgCount = 0;
  let invalidMillCount = 0;
  let unprofitableMillCount = 0;

  if (economics.vendors.length === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_STOREFRONT_PORT",
      vendorOrg: "",
      good: "",
      message: `Port "${economics.venue}" declares zero storefronts; stamp a starter chandlery vendor.`,
      autoFixable: true,
    });
  }

  for (const g of economics.samePortArbitrageGoods) {
    findings.push({
      severity: "error",
      code: "SAME_PORT_ARBITRAGE",
      vendorOrg: "",
      good: g,
      message: `Same-port bid/ask arbitrage loop detected on "${g}".`,
      autoFixable: true,
    });
  }

  const rawVendors = asArr(portDef.vendors);
  for (const v of economics.vendors) {
    if (!v.org || !declaredOrgIds.has(v.org)) {
      orphanOrgCount += 1;
      findings.push({
        severity: "error",
        code: "ORPHAN_VENDOR_ORG",
        vendorOrg: v.org,
        good: "",
        message: `Vendor org "${v.org}" is missing from port orgs table.`,
        autoFixable: true,
      });
    }

    for (const sp of v.spreads) {
      if (sp.unpricedQuote) {
        findings.push({
          severity: "error",
          code: "UNPRICED_QUOTE",
          vendorOrg: v.org,
          good: sp.good,
          message: `Vendor "${v.org}" has unpriced quote (<= 0 cr) on "${sp.good}".`,
          autoFixable: true,
        });
      }
      if (sp.askWithoutStock) {
        findings.push({
          severity: "warning",
          code: "UNSTOCKED_ASK",
          vendorOrg: v.org,
          good: sp.good,
          message: `Vendor "${v.org}" lists ask for "${sp.good}" with 0 stock.`,
          autoFixable: true,
        });
      }
    }

    const rawV = asObj(rawVendors[v.vendorIndex]);
    const rawMills = rawV ? asArr(rawV.mill) : [];
    let mIdx = 0;
    for (const rawM of rawMills) {
      const m = asObj(rawM);
      if (!m) continue;
      const metrics = v.mills[mIdx];
      mIdx += 1;
      const ore = asStr(m.ore).trim();
      const into = asStr(m.into).trim();
      const ratio = asObj(m.ratio);
      const rawRatioOre = asNum(ratio?.ore ?? m.ratio_ore, 1);
      const rawRatioProduct = asNum(ratio?.product ?? m.ratio_product, 1);
      const rawPerDay = asNum(m.per_ic_day_t, 0);

      let millInvalid = false;
      if (!ore || !into || ore === into) {
        invalidMillCount += 1;
        millInvalid = true;
        findings.push({
          severity: "error",
          code: "INVALID_MILL_SCHEMA",
          vendorOrg: v.org,
          good: into || ore,
          message: `Vendor "${v.org}" mill has missing or identical ore/output ("${ore}" -> "${into}").`,
          autoFixable: true,
        });
      }
      if (rawRatioOre <= 0 || rawRatioProduct <= 0 || rawPerDay <= 0) {
        invalidMillCount += 1;
        millInvalid = true;
        findings.push({
          severity: "error",
          code: "INVALID_MILL_BOUNDS",
          vendorOrg: v.org,
          good: into || ore,
          message: `Vendor "${v.org}" mill requires positive ratio and per_ic_day_t.`,
          autoFixable: true,
        });
      }
      if (!millInvalid && metrics && !metrics.profitable) {
        unprofitableMillCount += 1;
        findings.push({
          severity: "warning",
          code: "UNPROFITABLE_MILL",
          vendorOrg: v.org,
          good: metrics.into,
          message: `Vendor "${v.org}" mill ${metrics.ore} -> ${metrics.into} loses ${Math.abs(metrics.marginPerOutputCr)} cr/unit.`,
          autoFixable: true,
        });
      }
    }

    if (v.bidLiabilityCr > 0 && (v.orgCapitalCr <= 0 || v.bidLiabilityCr > v.orgCapitalCr * 5)) {
      findings.push({
        severity: "warning",
        code: "EXCESS_BID_LIABILITY",
        vendorOrg: v.org,
        good: "",
        message: `Vendor "${v.org}" bid liability (${v.bidLiabilityCr} cr) exceeds 5x org capital (${v.orgCapitalCr} cr).`,
        autoFixable: true,
      });
    }
  }

  for (const vs of solvency.vendors) {
    if (vs.daysToInsolvency !== null) {
      findings.push({
        severity: "error",
        code: "VENDOR_INSOLVENT",
        vendorOrg: vs.org,
        good: "",
        message: `Vendor "${vs.org}" becomes insolvent on day ${vs.daysToInsolvency} under ${solvency.demandFillPct}% traffic.`,
        autoFixable: true,
      });
    } else if (vs.stockoutGoods.length > 0) {
      findings.push({
        severity: "warning",
        code: "VENDOR_STOCKOUT",
        vendorOrg: vs.org,
        good: vs.stockoutGoods[0]?.good ?? "",
        message: `Vendor "${vs.org}" stocks out on ${vs.stockoutGoods.length} good(s) during ${solvency.horizonDays}d stress.`,
        autoFixable: true,
      });
    }
  }

  let totalErrors = 0;
  let totalWarnings = 0;
  let autoFixableCount = 0;
  for (const f of findings) {
    if (f.severity === "error") totalErrors += 1;
    else totalWarnings += 1;
    if (f.autoFixable) autoFixableCount += 1;
  }

  const readinessScore = Math.max(0, 100 - totalErrors * 15 - totalWarnings * 6);
  const grade = gradeFromStorefrontScore(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 80;
  const nextPriorityAction =
    totalErrors === 0 && totalWarnings === 0
      ? "Port storefront spreads, mills, stock, and 30d solvency are release-ready."
      : economics.vendors.length === 0
        ? "Run Heal Port Economy to stamp a starter Water Chandlery storefront."
        : `Run Heal Port Economy to auto-repair ${autoFixableCount} spread, mill, stock, capital, and solvency issue(s).`;

  return {
    economics,
    solvency,
    venue: economics.venue,
    vendorCount: economics.vendors.length,
    arbitrageLoopCount: economics.samePortArbitrageGoods.length,
    unpricedQuoteCount: economics.totalUnpricedQuotes,
    unstockedAskCount: economics.totalUnstockedAsks,
    invalidMillCount,
    unprofitableMillCount,
    orphanOrgCount,
    insolventVendorCount: solvency.insolventVendorCount,
    stockoutVendorCount: solvency.stockoutVendorCount,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
    nextPriorityAction,
  };
}

/**
 * 1-click 5-stage full port storefront healer:
 * 1) Bootstrap empty port with starter Water Chandlery + synthesize missing backing orgs
 * 2) Repair invalid mill schema/bounds & lift unprofitable mill output asks to +20% margin
 * 3) Repair unpriced quotes, seed missing ask stock & clamp inverted same-port spreads
 * 4) Run 30-day solvency stress auto-stabilizer (restock bids + capital top-ups)
 * 5) Enforce 5x bid-liability capital coverage floor so every vendor is capitalized
 */
export function healPortStorefrontFull(
  portDef: Record<string, unknown>,
  goods: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "reference_major">> = [],
  portId = "",
  horizonDays = 30,
  demandFillPct = 50,
): PortStorefrontFullHealResult {
  const before = analyzePortStorefrontReadiness(portDef, goods, horizonDays, demandFillPct);
  let workDef = JSON.parse(JSON.stringify(portDef)) as Record<string, unknown>;

  let bootstrappedVendor = false;
  let synthesizedOrgsCount = 0;
  let repairedMillsCount = 0;

  // Stage 1a: Bootstrap empty port
  if (asArr(workDef.vendors).length === 0) {
    workDef = stampStorefrontVendorPreset(workDef, "water_chandlery", portId).nextDef;
    bootstrappedVendor = true;
  }

  // Stage 1b: Synthesize missing backing orgs
  const rawOrgs = Array.isArray(workDef.orgs) ? (workDef.orgs as unknown[]) : [];
  workDef.orgs = rawOrgs;
  const orgSet = new Set<string>();
  for (const ro of rawOrgs) {
    const o = asObj(ro);
    const id = o ? asStr(o.id).trim() : "";
    if (id) orgSet.add(id);
  }
  const rawVendors = Array.isArray(workDef.vendors) ? (workDef.vendors as unknown[]) : [];
  for (let vIdx = 0; vIdx < rawVendors.length; vIdx++) {
    const v = asObj(rawVendors[vIdx]);
    if (!v) continue;
    const orgId = asStr(v.org).trim() || `vendor_${vIdx + 1}`;
    if (!asStr(v.org).trim()) v.org = orgId;
    if (!orgSet.has(orgId)) {
      rawOrgs.push({
        id: orgId,
        name: orgId,
        capital_major: 100000,
        faction: "freeport",
        roles: ["acceptor"],
      });
      orgSet.add(orgId);
      synthesizedOrgsCount += 1;
    }
  }

  // Stage 2a: Repair invalid mill schema & bounds
  for (let vIdx = 0; vIdx < rawVendors.length; vIdx++) {
    const v = asObj(rawVendors[vIdx]);
    if (!v) continue;
    for (const rawM of asArr(v.mill)) {
      const m = asObj(rawM);
      if (!m) continue;
      const ore = asStr(m.ore).trim();
      const into = asStr(m.into).trim();
      if (!ore || !into || ore === into) {
        m.ore = "metal_ore";
        m.into = "metals";
        repairedMillsCount += 1;
      }
      const ratio = asObj(m.ratio) ?? {};
      const rawOre = asNum(ratio.ore ?? m.ratio_ore, 1);
      const rawProd = asNum(ratio.product ?? m.ratio_product, 1);
      const rawPerDay = asNum(m.per_ic_day_t, 0);
      if (rawOre <= 0 || rawProd <= 0 || rawPerDay <= 0) {
        if (rawOre <= 0) ratio.ore = 5;
        if (rawProd <= 0) ratio.product = 2;
        m.ratio = ratio;
        if (rawPerDay <= 0) m.per_ic_day_t = 20;
        repairedMillsCount += 1;
      }
    }
  }

  // Stage 2b: Lift unprofitable mill output asks to +20% margin
  const midEcon = analyzePortStorefrontEconomics(workDef, goods);
  for (const vEcon of midEcon.vendors) {
    const rawV = asObj(rawVendors[vEcon.vendorIndex]);
    if (!rawV) continue;
    for (const m of vEcon.mills) {
      if (m.profitable || !m.into) continue;
      const inputCostPerOutput = m.productUnitPriceCr - m.marginPerOutputCr;
      const targetAskCr = Math.max(2, Math.ceil(inputCostPerOutput * 1.2));
      const asks = Array.isArray(rawV.asks) ? (rawV.asks as unknown[]) : [];
      rawV.asks = asks;
      let matched = false;
      for (const rawA of asks) {
        const a = asObj(rawA);
        if (a && asStr(a.good) === m.into) {
          matched = true;
          if (asNum(a.price_major, 0) < targetAskCr) {
            a.price_major = targetAskCr;
            repairedMillsCount += 1;
          }
        }
      }
      if (!matched) {
        asks.push({ good: m.into, price_major: targetAskCr, boards: ["exchange"] });
        repairedMillsCount += 1;
      }
    }
  }

  // Stage 3: Repair unpriced quotes, seed missing ask stock & clamp inverted spreads
  const s3 = repairPortStorefrontIssues(workDef, goods, 10, 100);
  workDef = s3.nextDef;
  const repairedQuotesAndStockCount = s3.totalFixed;

  // Stage 4: Stabilize 30d solvency & stockouts
  const s4 = stabilizePortSolvency(workDef, goods, horizonDays, demandFillPct, 20);
  workDef = s4.nextDef;
  const stabilizedVendorsCount = s4.vendorsStabilized;
  const restockBidsCount = s4.restockBidsAdded;
  let capitalTopUpsCount = s4.capitalTopUpsApplied;
  let totalCapitalInjectedCr = s4.totalCapitalInjectedCr;

  // Stage 5: Enforce 5x bid-liability capital coverage floor
  const postEcon = analyzePortStorefrontEconomics(workDef, goods);
  const s5Def = JSON.parse(JSON.stringify(workDef)) as Record<string, unknown>;
  const s5Orgs = Array.isArray(s5Def.orgs) ? (s5Def.orgs as unknown[]) : [];
  s5Def.orgs = s5Orgs;
  let s5Changed = false;
  for (const vEcon of postEcon.vendors) {
    if (vEcon.bidLiabilityCr <= 0) continue;
    if (vEcon.orgCapitalCr > 0 && vEcon.bidLiabilityCr <= vEcon.orgCapitalCr * 5) continue;
    const minRequiredCap = Math.max(
      1000,
      Math.ceil(vEcon.bidLiabilityCr / 5 / 1000) * 1000,
    );
    let orgObj: Record<string, unknown> | null = null;
    for (const ro of s5Orgs) {
      const oo = asObj(ro);
      if (oo && asStr(oo.id) === vEcon.org) {
        orgObj = oo;
        break;
      }
    }
    if (!orgObj) {
      orgObj = { id: vEcon.org, name: vEcon.org, capital_major: 0, faction: "freeport" };
      s5Orgs.push(orgObj);
    }
    const curCap = roundAwayFromZero(asNum(orgObj.capital_major, 0));
    if (minRequiredCap > curCap) {
      const delta = minRequiredCap - curCap;
      orgObj.capital_major = minRequiredCap;
      capitalTopUpsCount += 1;
      totalCapitalInjectedCr += delta;
      s5Changed = true;
    }
  }
  if (s5Changed) workDef = s5Def;

  const totalActions =
    (bootstrappedVendor ? 1 : 0) +
    synthesizedOrgsCount +
    repairedMillsCount +
    repairedQuotesAndStockCount +
    restockBidsCount +
    capitalTopUpsCount;
  const changed = totalActions > 0;
  const finalDef = changed ? workDef : portDef;
  const afterReadiness = analyzePortStorefrontReadiness(
    finalDef,
    goods,
    horizonDays,
    demandFillPct,
  );

  return {
    nextDef: finalDef,
    changed,
    bootstrappedVendor,
    synthesizedOrgsCount,
    repairedMillsCount,
    repairedQuotesAndStockCount,
    stabilizedVendorsCount,
    restockBidsCount,
    capitalTopUpsCount,
    totalCapitalInjectedCr,
    totalActions,
    beforeScore: before.readinessScore,
    afterScore: afterReadiness.readinessScore,
    beforeGrade: before.grade,
    afterGrade: afterReadiness.grade,
    afterReadiness,
  };
}
