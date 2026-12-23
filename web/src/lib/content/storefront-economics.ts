// Pure DOM-free Station Storefront Economics, Bid/Ask Spread Exploit Guard,
// Capital Coverage, and Ore Mill Daily Throughput & Profit Analyzer (PR 33).
import type { GoodCatalogEntry } from "./store";

export interface StorefrontMillMetrics {
  kind: string;
  ore: string;
  into: string;
  /** The further inputs, joined for a label; `withInputs` holds each. */
  withGood: string;
  withInputs: Array<{ good: string; perRatio: number }>;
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
    // The capital with every raise (`PortOrgDef::capital_total`, crates/tacsim/src/port/def.rs).
    const raised = asArr(o.raises).reduce<number>((sum, r) => sum + asNum(r, 0), 0);
    if (id) orgCapById.set(id, Math.max(0, asNum(o.capital_major, 0) + raised));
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
      const kind = asStr(m.kind, "mill");
      const ore = asStr(m.ore);
      const into = asStr(m.into);
      const ratio = asObj(m.ratio);
      const rawRatioOre = asNum(ratio?.ore ?? m.ratio_ore, 1);
      const rawRatioProduct = asNum(ratio?.product ?? m.ratio_product, 1);
      const ratioOre = Math.max(1, rawRatioOre);
      const ratioProduct = Math.max(1, rawRatioProduct);
      // One further input reads as an object, several as a list (`MillDef::with`, port/def.rs).
      const withInputs = (Array.isArray(m.with) ? m.with : [m.with])
        .map((w) => ({ good: asStr(asObj(w)?.good), perRatio: Math.max(0, asNum(asObj(w)?.per_ratio, 1)) }))
        .filter((w) => w.good);
      const withGood = withInputs.map((w) => w.good).join(" + ");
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
      const withUnitCostCr = withInputs.reduce((sum, w) => sum + resolveInputCost(w.good), 0);
      const productUnitPriceCr = resolveOutputPrice(into);
      const inputCostPerOutput =
        (ratioOre / ratioProduct) * oreUnitCostCr +
        withInputs.reduce((sum, w) => sum + (w.perRatio / ratioProduct) * resolveInputCost(w.good), 0);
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
        withInputs,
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

/** The counter item and the signing person, both already in the port's own station. */
export interface StorefrontPresetObjects {
  storefront: string;
  signatory: string;
}

export interface StorefrontPresetStampResult {
  nextDef: Record<string, unknown>;
  /** The vendor's org; blank when the preset was refused. */
  createdOrgId: string;
  presetId: StorefrontVendorPresetId;
  /** Why the preset cannot stand at this port, or null. */
  blocked: string | null;
}

/** Whether a port is a mining site. The loader lets a site have no orgs and no vendors. */
export function isSitePort(portDef: Record<string, unknown>): boolean {
  return asObj(portDef.site) !== null;
}

/**
 * Why a preset cannot stand at this port, or null: a mining site keeps no vendor, and only the
 * operator of the port's refinery may run a `refine` mill.
 */
export function storefrontPresetBlocker(
  portDef: Record<string, unknown>,
  presetId: StorefrontVendorPresetId,
): string | null {
  if (isSitePort(portDef)) return "A mining site keeps no vendors.";
  if (presetId !== "alloy_foundry") return null;
  const operator = asStr(asObj(portDef.refinery)?.operator).trim();
  if (!operator) return "A foundry needs the port's refinery, and this port has none.";
  if (asArr(portDef.vendors).some((v) => asStr(asObj(v)?.org).trim() === operator)) {
    return `Only the refinery's operator, ${operator}, may run a foundry, and they already keep a storefront here.`;
  }
  return null;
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
 * Stamps a storefront vendor, and the org that backs it, onto a copy of a port definition. A
 * foundry's org is the refinery's operator. The counter and the signatory are objects that the
 * author picked: the server refuses a vendor that names one nothing creates.
 */
export function stampStorefrontVendorPreset(
  portDef: Record<string, unknown>,
  presetId: StorefrontVendorPresetId,
  portId = "",
  objects: StorefrontPresetObjects = { storefront: "", signatory: "" },
): StorefrontPresetStampResult {
  const meta =
    STOREFRONT_VENDOR_PRESETS.find((p) => p.id === presetId) ??
    STOREFRONT_VENDOR_PRESETS[0]!;
  const blocked = storefrontPresetBlocker(portDef, meta.id);
  if (blocked) return { nextDef: portDef, createdOrgId: "", presetId: meta.id, blocked };
  const nextDef = JSON.parse(JSON.stringify(portDef)) as Record<string, unknown>;
  const operator =
    meta.id === "alloy_foundry" ? asStr(asObj(nextDef.refinery)?.operator).trim() : "";
  const orgId = operator || allocateUniqueOrgId(nextDef, meta.id);
  const rooms = asObj(nextDef.rooms) ?? {};
  const board = (role: string): string[] => (role in rooms ? [role] : []);
  const portSlug = slugifyPort(portId || asStr(nextDef.venue, "port"));

  const orgs = Array.isArray(nextDef.orgs) ? (nextDef.orgs as unknown[]) : [];
  if (!orgs.some((o) => asStr(asObj(o)?.id) === orgId)) {
    orgs.push({
      id: orgId,
      name: meta.orgName,
      capital_major: meta.capitalMajor,
      faction: meta.faction,
      roles: ["acceptor"],
    });
  }
  nextDef.orgs = orgs;

  const vendor: Record<string, unknown> = {
    org: orgId,
    storefront: objects.storefront,
    // Every vendor of a port names the port's one stock clerk.
    agent: asStr(asObj(asArr(nextDef.vendors)[0])?.agent).trim() || `${portSlug}.clerk`,
    signatory: objects.signatory,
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
      { good: "volatiles", price_major: 100, boards: board("exchange") },
      { good: "propellant", price_major: 40, boards: board("exchange") },
    ];
    vendor.bids = [
      {
        good: "ice_ore",
        price_major: 35,
        intake: 240,
        boards: board("exchange"),
        refresh: { per_ic_day: 40, cap: 240 },
      },
    ];
    vendor.mill = [
      {
        ore: "ice_ore",
        into: "volatiles",
        ratio: { ore: 5, product: 2 },
        batch_t: 20,
        per_ic_day_t: 40,
      },
    ];
  } else if (meta.id === "ore_smelter") {
    vendor.stock = [{ good: "metals", qty: 2000, grade: 50, issue: 1 }];
    vendor.asks = [{ good: "metals", price_major: 200, boards: board("exchange") }];
    vendor.bids = [
      {
        good: "metal_ore",
        price_major: 70,
        intake: 240,
        boards: board("exchange"),
        refresh: { per_ic_day: 40, cap: 240 },
      },
    ];
    vendor.mill = [
      {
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
      { good: "structural_alloys", price_major: 400, boards: board("exchange") },
      { good: "industrial_parts", price_major: 420, boards: board("exchange") },
    ];
    vendor.bids = [
      {
        good: "metals",
        price_major: 180,
        intake: 200,
        boards: board("exchange"),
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
      { good: "provisions", price_major: 10, boards: board("chandlery") },
      { good: "ammo_ap_30", price_major: 12, boards: board("chandlery") },
      { good: "ammo_he_105", price_major: 150, boards: board("chandlery") },
    ];
    vendor.bids = [
      {
        good: "industrial_parts",
        price_major: 360,
        intake: 120,
        boards: board("chandlery"),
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
    blocked: null,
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
        const further = m.withInputs.filter((w) => w.perRatio > 0);
        for (const w of further) {
          cycles = Math.min(cycles, Math.floor(Math.max(0, stock.get(w.good) ?? 0) / w.perRatio));
        }
        if (cycles > 0) {
          stock.set(m.ore, availOre - cycles * m.ratioOre);
          for (const w of further) {
            stock.set(w.good, (stock.get(w.good) ?? 0) - cycles * w.perRatio);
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
  readinessScore: number;
  grade: StorefrontReadinessGrade;
  readyForRelease: boolean;
  findings: StorefrontReadinessFinding[];
  nextPriorityAction: string;
}

function gradeFromStorefrontScore(score: number): StorefrontReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

/**
 * Advice on a port's storefronts, combining quote/spread/stock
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

  // The loader refuses a vendor at a mining site, so a site without one lacks nothing.
  if (economics.vendors.length === 0 && !isSitePort(portDef)) {
    findings.push({
      severity: "error",
      code: "EMPTY_STOREFRONT_PORT",
      vendorOrg: "",
      good: "",
      message: `Port "${economics.venue}" has no storefront.`,
    });
  }

  for (const g of economics.samePortArbitrageGoods) {
    findings.push({
      severity: "error",
      code: "SAME_PORT_ARBITRAGE",
      vendorOrg: "",
      good: g,
      message: `Same-port bid/ask arbitrage loop detected on "${g}".`,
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
        });
      }
      if (sp.askWithoutStock) {
        findings.push({
          severity: "warning",
          code: "UNSTOCKED_ASK",
          vendorOrg: v.org,
          good: sp.good,
          message: `Vendor "${v.org}" lists ask for "${sp.good}" with 0 stock.`,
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
      });
    } else if (vs.stockoutGoods.length > 0) {
      findings.push({
        severity: "warning",
        code: "VENDOR_STOCKOUT",
        vendorOrg: vs.org,
        good: vs.stockoutGoods[0]?.good ?? "",
        message: `Vendor "${vs.org}" stocks out on ${vs.stockoutGoods.length} good(s) during ${solvency.horizonDays}d stress.`,
      });
    }
  }

  let totalErrors = 0;
  let totalWarnings = 0;
  for (const f of findings) {
    if (f.severity === "error") totalErrors += 1;
    else totalWarnings += 1;
  }

  const readinessScore = Math.max(0, 100 - totalErrors * 15 - totalWarnings * 6);
  const grade = gradeFromStorefrontScore(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 80;
  const nextPriorityAction =
    (findings.find((f) => f.severity === "error") ?? findings[0])?.message ??
    "This advice finds nothing to look at in the storefronts.";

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
    readinessScore,
    grade,
    readyForRelease,
    findings,
    nextPriorityAction,
  };
}
