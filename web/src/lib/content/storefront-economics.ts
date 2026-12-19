// Pure DOM-free Station Storefront Economics, Bid/Ask Spread Exploit Guard,
// Capital Coverage, and Ore Mill Daily Throughput & Profit Analyzer (PR 33).
import type { GoodCatalogEntry } from "./store";

export interface StorefrontMillMetrics {
  ore: string;
  into: string;
  ratioOre: number;
  ratioProduct: number;
  yieldPct: number;
  batchT: number;
  perIcDayT: number;
  dailyOutputT: number;
  oreUnitCostCr: number;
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
  warnings: string[];
}

export interface PortStorefrontEconomicsReport {
  venue: string;
  vendors: VendorEconomicsSummary[];
  totalStockValuationCr: number;
  totalBidLiabilityCr: number;
  totalDailyMillProfitCr: number;
  samePortArbitrageGoods: string[];
  totalWarnings: number;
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

  // Track port-wide min ask and max bid per good to catch cross-vendor same-port loops
  const portMinAsk = new Map<string, number>();
  const portMaxBid = new Map<string, number>();
  const vendors: VendorEconomicsSummary[] = [];

  const rawVendors = asArr(portDef.vendors);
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
    for (const rawAsk of asArr(v.asks)) {
      const a = asObj(rawAsk);
      if (!a) continue;
      const g = asStr(a.good);
      const p = Math.max(0, asNum(a.price_major, 0));
      if (!g) continue;
      askByGood.set(g, p);
      const prev = portMinAsk.get(g);
      if (prev === undefined || p < prev) portMinAsk.set(g, p);
    }

    const bidByGood = new Map<string, { price: number; intake: number }>();
    for (const rawBid of asArr(v.bids)) {
      const b = asObj(rawBid);
      if (!b) continue;
      const g = asStr(b.good);
      const p = Math.max(0, asNum(b.price_major, 0));
      const intake = Math.max(0, asNum(b.intake, 0));
      if (!g) continue;
      bidByGood.set(g, { price: p, intake });
      const prev = portMaxBid.get(g);
      if (prev === undefined || p > prev) portMaxBid.set(g, p);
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

    for (const g of [...goodIds].sort()) {
      const ref = refByGood.get(g) ?? null;
      const askCr = askByGood.get(g) ?? null;
      const bidInfo = bidByGood.get(g) ?? null;
      const bidCr = bidInfo ? bidInfo.price : null;
      const intakeQty = bidInfo ? bidInfo.intake : 0;
      const stockQty = stockQtyByGood.get(g) ?? 0;

      const unitVal = askCr ?? ref ?? bidCr ?? 0;
      stockValuationCr += stockQty * unitVal;
      if (bidCr !== null) bidLiabilityCr += bidCr * intakeQty;

      const inverted = askCr !== null && bidCr !== null && bidCr >= askCr;
      const askWithoutStock = askCr !== null && stockQty <= 0;
      const spreadPct =
        askCr !== null && bidCr !== null && askCr > 0
          ? Number((((askCr - bidCr) / askCr) * 100).toFixed(1))
          : null;

      if (inverted) {
        invertedSpreadCount += 1;
        warnings.push(
          `Inverted spread on '${g}' (bid ${bidCr} >= ask ${askCr} cr) creates an infinite-credit loop.`,
        );
      }
      if (askWithoutStock) {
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
      });
    }

    const mills: StorefrontMillMetrics[] = [];
    let dailyMillProfitCr = 0;
    for (const rawMill of asArr(v.mill)) {
      const m = asObj(rawMill);
      if (!m) continue;
      const ore = asStr(m.ore);
      const into = asStr(m.into);
      const ratio = asObj(m.ratio);
      const ratioOre = Math.max(1, asNum(ratio?.ore ?? m.ratio_ore, 1));
      const ratioProduct = Math.max(1, asNum(ratio?.product ?? m.ratio_product, 1));
      const batchT = Math.max(0, asNum(m.batch_t, 0));
      const perIcDayT = Math.max(0, asNum(m.per_ic_day_t, 0));
      const yieldPct = Number(((ratioProduct / ratioOre) * 100).toFixed(1));
      const dailyOutputT = Number(((perIcDayT * ratioProduct) / ratioOre).toFixed(2));

      const oreUnitCostCr = bidByGood.get(ore)?.price ?? refByGood.get(ore) ?? 0;
      const productUnitPriceCr = askByGood.get(into) ?? refByGood.get(into) ?? 0;
      const inputCostPerOutput = (ratioOre / ratioProduct) * oreUnitCostCr;
      const marginPerOutputCr = Number((productUnitPriceCr - inputCostPerOutput).toFixed(1));
      const dailyProfitCr = Math.round(dailyOutputT * marginPerOutputCr);
      dailyMillProfitCr += dailyProfitCr;

      if (marginPerOutputCr < 0) {
        warnings.push(
          `Mill ${ore} -> ${into} loses ${Math.abs(marginPerOutputCr)} cr per refined unit.`,
        );
      }

      mills.push({
        ore,
        into,
        ratioOre,
        ratioProduct,
        yieldPct,
        batchT,
        perIcDayT,
        dailyOutputT,
        oreUnitCostCr,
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
  for (const rawV of rawVendors) {
    const v = asObj(rawV);
    if (!v) continue;
    for (const rawBid of asArr(v.bids)) {
      const b = asObj(rawBid);
      if (!b) continue;
      const g = asStr(b.good);
      const ask = minAskByGood.get(g);
      if (ask !== undefined && asNum(b.price_major, 0) >= ask) {
        b.price_major = Math.max(1, Math.floor(ask * factor));
        fixedCount += 1;
      }
    }
  }
  return { nextDef, fixedCount };
}
