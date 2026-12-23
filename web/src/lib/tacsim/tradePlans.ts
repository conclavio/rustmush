// The trade code that only the windows over the scene use: margins, routes, price and stock previews, and the
// simulator's boards. It comes with those windows (doc 53 unit CL.15, B-135). What a store or a screen needs
// as well is in `trade.ts`, which loads with the login page and may not import from here.

import { type CargoLine, type SimulatorDebriefSummary, type StowageSnapshot } from "./spatial";
import {
  type BestDestinationCargoPayout,
  bestPaying,
  canonicalCargoGoodSlug,
  cargoLineUnitCostMinor,
  computeRemainingFitUnits,
  computeSaleNetProceeds,
  computeSmartVendorQuickBuy,
  CORRIDOR_DESTINATIONS,
  DEFAULT_GOOD_REFERENCE_MINOR,
  type DestinationCargoNetPnl,
  estimateBestDestinationCargoPayout,
  estimateDestinationCargoNetPnl,
  findBulletinBidForPort,
  formatMinorCredits,
  getBestBulletinBid,
  getOwnedHoldCostBasis,
  type GoodItemDef,
  isPartGood,
  type MarketBulletinSnapshot,
  pickCheapestVendorAsk,
  type PortBulletinQuote,
  type PortListingRow,
  type PortLockerSnapshot,
  type PortTradeSnapshot,
  type PricedUnits,
  priceFromBook,
  quotedBid,
  resolveCanonicalVenuePortId,
  resolveGoodReferencePriceMinor,
  resolveWashFamilyOreMarket,
  type SimulatorTournamentRow,
  titleCaseGoodSlug,
} from "./trade";

export * from "./trade";

export type TournamentBoardScope = "all" | "this_hull" | "my_best";

/**
 * Wave 216: Formats a run's elapsed time against drill PAR target (`-X.Xs vs PAR`,
 * `+X.Xs vs PAR`, or `ON PAR`), matching Unity & SSH TUI.
 */
export function formatSimSplitPaceDelta(elapsedMs: number, targetS: number): string {
  if (!Number.isFinite(elapsedMs) || !Number.isFinite(targetS) || elapsedMs <= 0 || targetS <= 0) {
    return "";
  }
  const deltaMs = elapsedMs - targetS * 1000;
  if (Math.abs(deltaMs) < 50) return "ON PAR";
  const absSec = (Math.abs(deltaMs) / 1000).toFixed(1);
  return `${deltaMs < 0 ? "-" : "+"}${absSec}s vs PAR`;
}

/**
 * Wave 216: Formats a pilot's score delta against the current drill #1 leader.
 */
export function formatSimLeaderGap(
  myScore: number | null | undefined,
  leaderScore: number | null | undefined,
): string {
  if (
    typeof myScore !== "number" ||
    typeof leaderScore !== "number" ||
    !Number.isFinite(myScore) ||
    !Number.isFinite(leaderScore) ||
    myScore <= 0 ||
    leaderScore <= 0
  ) {
    return "";
  }
  if (myScore > leaderScore) return "Leads #1";
  if (myScore === leaderScore) return "Tied #1";
  return `-${Math.trunc(leaderScore - myScore)} to #1`;
}

/**
 * Wave 216: Filters tournament leaderboard rows by scope (`all`, `this_hull`, `my_best`).
 */
export function filterTournamentRows(
  rows: readonly SimulatorTournamentRow[] | null | undefined,
  scope: TournamentBoardScope,
  activeHullName: string | null | undefined,
  myBestRank: number | null | undefined,
  myBestScore: number | null | undefined,
): SimulatorTournamentRow[] {
  if (!rows || rows.length === 0) return [];
  if (scope === "all") return [...rows];
  const hullNeedle = (activeHullName ?? "").trim().toLowerCase();
  return rows.filter((row) => {
    if (scope === "this_hull") {
      if (!hullNeedle) return false;
      const h = (row.hullName ?? "").trim().toLowerCase();
      return h === hullNeedle || h.includes(hullNeedle);
    }
    const matchesRank = typeof myBestRank === "number" && myBestRank > 0 && row.rank === myBestRank;
    const matchesScore = typeof myBestScore === "number" && myBestScore > 0 && row.score === myBestScore;
    return matchesRank || matchesScore;
  });
}

/** What is shown in place of a locker while {@link isLockerUnread}. */
export const LOCKER_UNREAD = "Your port locker cannot be read right now.";

/**
 * At a port the server sends a locker, open or not. It sends `null` there only when the goods in the
 * locker do not read, so `null` does not mean that there is none (B-432).
 */
export function isLockerUnread(
  trade: { venueId?: string | null; locker?: object | null } | null | undefined,
): boolean {
  return Boolean(trade?.venueId) && trade?.locker === null;
}

/** The port or site whose whole name stands last in `text`: where a job from the board goes, or where its work is. */
export function lastVenueIn(text: string | null | undefined): (typeof CORRIDOR_DESTINATIONS)[number] | null {
  const low = (text ?? "").toLowerCase();
  const at = (venue: (typeof CORRIDOR_DESTINATIONS)[number]): number => low.lastIndexOf(venue.label.toLowerCase());
  return CORRIDOR_DESTINATIONS.filter((venue) => at(venue) >= 0).sort((a, b) => at(b) - at(a))[0] ?? null;
}

export function computeMaxFitQuantity(
  row: PortListingRow,
  goodsById: ReadonlyMap<string, GoodItemDef>,
  stowage: StowageSnapshot,
  creditsMinor: number,
  hasKnownBalance = true,
): number {
  let cap = Math.max(1, row.quantity);
  const knownBal = hasKnownBalance && Number.isFinite(creditsMinor) && creditsMinor >= 0;
  if (row.unitPriceMinor > 0 && knownBal) {
    cap = Math.min(cap, Math.max(1, Math.floor(creditsMinor / row.unitPriceMinor)));
  }
  const good =
    goodsById.get(row.goodId) ?? goodsById.get(row.goodId.replace(/^tacsim:/i, ""));
  if (good) {
    if (good.stowage === "stow.propellant") {
      const remKg = Math.max(0, stowage.propellantMaxKg - stowage.propellantKg);
      if (good.massKgPerUnit > 0) cap = Math.min(cap, Math.max(1, Math.floor(remKg / good.massKgPerUnit)));
    } else if (good.stowage === "stow.provisions") {
      const remDays = Math.max(0, stowage.provisionsMaxCrewDays - stowage.provisionsCrewDays);
      cap = Math.min(cap, Math.max(1, Math.floor(remDays)));
    } else {
      const remKg = Math.max(0, stowage.cargoMaxKg - stowage.cargoKg);
      const remL = Math.max(0, stowage.cargoMaxL - stowage.cargoL);
      if (good.massKgPerUnit > 0) cap = Math.min(cap, Math.max(1, Math.floor(remKg / good.massKgPerUnit)));
      if (good.volumeLPerUnit > 0) cap = Math.min(cap, Math.max(1, Math.floor(remL / good.volumeLPerUnit)));
    }
  }
  return Math.max(1, cap);
}

/**
 * Honest reference corridor margin badge for Exchange Ask listings so new traders
 * can immediately identify profitable Ceres <-> Stickney trade cargo.
 */
export function getCorridorMarginHint(
  venue: string | null | undefined,
  goodId: string | null | undefined,
  askUnitPriceMinor = 0,
): string | null {
  if (!venue || !goodId) return null;
  const v = venue.trim().toLowerCase();
  const g = goodId
    .trim()
    .toLowerCase()
    .replace(/^tacsim:/, "")
    .replace(/[\s-]+/g, "_");
  const isCeres = v.includes("ceres") || v.includes("occator") || v.includes("freeport");
  const isStickney = v.includes("stickney") || v.includes("phobos");

  if (isCeres) {
    if (g === "metals" || g === "metal_concentrate" || g === "refined_metals") {
      if (askUnitPriceMinor > 0 && askUnitPriceMinor < 28000) {
        const deltaCr = Math.floor((28000 - askUnitPriceMinor) / 100);
        return `→ Stickney (~280cr bid, +${deltaCr}cr/t ref)`;
      }
      return "→ Stickney (~280cr bid ref)";
    }
    if (g === "carbon_ore") {
      return "→ Stickney (mill bid)";
    }
  } else if (isStickney) {
    if (g === "industrial_parts") {
      if (askUnitPriceMinor > 0 && askUnitPriceMinor < 60000) {
        const deltaCr = Math.floor((60000 - askUnitPriceMinor) / 100);
        return `→ Ceres (~600cr bid, +${deltaCr}cr/t ref)`;
      }
      return "→ Ceres (~600cr bid ref)";
    }
  }
  return null;
}

export type InventoryCategory = "all" | "cargo" | "supplies" | "ores" | "parts";

export interface CommodityBadgeInfo {
  glyph: string;
  tag: string;
  tone: "ore" | "metal" | "ice" | "alloy" | "part" | "fuel" | "stores" | "ammo" | "cargo";
}

export function classifyInventoryCategory(
  item: Pick<CargoLine, "good" | "category" | "stowage" | "isSupply">,
): Exclude<InventoryCategory, "all"> {
  const g = (item.good ?? "").toLowerCase().replace(/^tacsim:/, "");
  const cat = (item.category ?? "").toLowerCase();
  const stow = (item.stowage ?? "").toLowerCase();
  if (
    item.isSupply ||
    stow === "stow.propellant" ||
    stow === "stow.provisions" ||
    g === "propellant" ||
    g === "provisions" ||
    cat === "ship_supply"
  ) {
    return "supplies";
  }
  if (stow === "stow.ore" || g.endsWith("_ore") || cat.includes("ore")) {
    return "ores";
  }
  if (
    g.startsWith("tacsim.part.") ||
    g.startsWith("ammo_") ||
    g === "torpedo" ||
    g === "industrial_parts" ||
    cat === "parts" ||
    cat === "ammo" ||
    cat === "ordnance"
  ) {
    return "parts";
  }
  return "cargo";
}

export function getCommodityBadge(
  goodId: string | null | undefined,
  category?: string | null,
  stowage?: string | null,
): CommodityBadgeInfo {
  const g = (goodId ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
  const cat = (category ?? "").trim().toLowerCase();
  const stow = (stowage ?? "").trim().toLowerCase();
  if (g === "propellant" || stow === "stow.propellant") {
    return { glyph: "⚡", tag: "FUEL", tone: "fuel" };
  }
  if (g === "provisions" || stow === "stow.provisions") {
    return { glyph: "✚", tag: "FOOD", tone: "stores" };
  }
  if (g.startsWith("ammo_") || g === "torpedo" || cat === "ammo" || cat === "ordnance") {
    return { glyph: "✦", tag: "AMMO", tone: "ammo" };
  }
  if (g.startsWith("tacsim.part.") || g === "industrial_parts" || cat === "parts") {
    return { glyph: "⚙", tag: "PART", tone: "part" };
  }
  if (g.endsWith("_ore") || stow === "stow.ore" || cat.includes("ore")) {
    return { glyph: "◆", tag: "ORE", tone: "ore" };
  }
  if (g === "volatiles" || g.includes("ice") || g.includes("water")) {
    return { glyph: "❄", tag: "ICE", tone: "ice" };
  }
  if (g === "structural_alloys" || g.includes("alloy")) {
    return { glyph: "⬡", tag: "ALLOY", tone: "alloy" };
  }
  if (g === "metals" || g.includes("metal")) {
    return { glyph: "⬢", tag: "METL", tone: "metal" };
  }
  return { glyph: "▣", tag: "CARGO", tone: "cargo" };
}

export function formatMassKg(kg: number): string {
  if (!Number.isFinite(kg) || kg <= 0) return "0 kg";
  if (kg >= 1000) return `${(kg / 1000).toFixed(1)} t`;
  return `${Math.round(kg)} kg`;
}

export function formatVolumeL(liters: number): string {
  if (!Number.isFinite(liters) || liters <= 0) return "0 L";
  if (liters >= 1000) return `${(liters / 1000).toFixed(1)} m³`;
  return `${Math.round(liters)} L`;
}

/**
 * Returns the live owned quantity across stowed cargo lots and ship supplies
 * (propellant tank tonnes and crew provisions days), for Vendor Shop `[Owned: N]` badges.
 */
export function getOwnedQuantity(
  stowage: StowageSnapshot | null | undefined,
  goodId: string | null | undefined,
  itemName?: string | null,
): number {
  if (!stowage) return 0;
  const want = canonicalCargoGoodSlug(goodId) || canonicalCargoGoodSlug(itemName);
  if (!want) return 0;

  if (want === "propellant") {
    const supply = (stowage.supplyLines ?? []).find(
      (s) => canonicalCargoGoodSlug(s.good) === "propellant",
    );
    if (supply) return Math.max(0, Math.floor(supply.qty));
    return Math.max(0, Math.floor((stowage.propellantKg ?? 0) / 1000));
  }
  if (want === "provisions") {
    const supply = (stowage.supplyLines ?? []).find(
      (s) => canonicalCargoGoodSlug(s.good) === "provisions",
    );
    if (supply) return Math.max(0, Math.floor(supply.qty));
    return Math.max(0, Math.floor(stowage.provisionsCrewDays ?? 0));
  }

  let total = 0;
  for (const line of stowage.cargoLines ?? []) {
    const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (slug === want && line.qty > 0) {
      total += Math.floor(line.qty);
    }
  }
  for (const line of stowage.supplyLines ?? []) {
    const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (slug === want && line.qty > 0) {
      total += Math.floor(line.qty);
    }
  }
  return total;
}

type HeldUnits = Pick<CargoLine, "good" | "qty" | "movableQty">;

/** What a delivery can take of a cargo line: its loose units, or every part. Never a sealed lot. */
export function deliverableUnits(line: HeldUnits): number {
  return isPartGood(line.good) ? line.qty : (line.movableQty ?? 0);
}

/** What one sale can take of a cargo line: its loose units, or one part, for parts sell one at a time. */
export function sellableUnits(line: HeldUnits): number {
  return Math.min(deliverableUnits(line), isPartGood(line.good) ? 1 : Number.POSITIVE_INFINITY);
}

/** What one sale can take of a good from `stowage`. */
export function getSellableQuantity(
  stowage: Pick<StowageSnapshot, "cargoLines" | "supplyLines">,
  goodId: string,
  itemName = "",
): number {
  const want = canonicalCargoGoodSlug(goodId) || canonicalCargoGoodSlug(itemName);
  return [...(stowage.cargoLines ?? []), ...(stowage.supplyLines ?? [])]
    .filter((line) => (canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label)) === want)
    .reduce((sum, line) => sum + sellableUnits(line), 0);
}

/**
 * The open locker in the shape of a hold, so that a sale from it is sized and priced by the same
 * code. The Co-op's share falls on a chartered hold, never on the locker.
 */
export function lockerAsStowage(hold: StowageSnapshot, items: readonly CargoLine[]): StowageSnapshot {
  const isSupply = (line: CargoLine): boolean =>
    ["propellant", "provisions"].includes(canonicalCargoGoodSlug(line.good));
  return {
    ...hold,
    charterLocked: false,
    propellantKg: 0,
    provisionsCrewDays: 0,
    cargoLines: items.filter((line) => !isSupply(line)),
    supplyLines: items.filter(isSupply),
  };
}

/**
 * Merges stowed cargo lots and ship supplies into a single normalized inventory list,
 * synthesizing reaction mass and voyage provisions rows from tank/stores gauges when
 * `supplyLines` was not emitted by a legacy snapshot.
 */
export function getAllStowedItems(
  stowage: StowageSnapshot | null | undefined,
  goodsById?: ReadonlyMap<string, GoodItemDef>,
): CargoLine[] {
  if (!stowage) return [];
  const out: CargoLine[] = [];
  const seenSupplies = new Set<string>();

  for (const line of stowage.cargoLines ?? []) {
    if (line.qty <= 0) continue;
    const shortGood = line.good.replace(/^tacsim:/i, "");
    const meta = goodsById?.get(line.good) ?? goodsById?.get(shortGood);
    const unitMassKg = line.unitMassKg ?? (meta?.massKgPerUnit || (line.qty > 0 ? line.massKg / line.qty : 0));
    const unitVolumeL = line.unitVolumeL ?? meta?.volumeLPerUnit ?? 0;
    out.push({
      ...line,
      unitMassKg,
      unitVolumeL,
      volumeL: line.volumeL ?? unitVolumeL * line.qty,
      isSupply: false,
    });
  }

  for (const line of stowage.supplyLines ?? []) {
    if (line.qty <= 0) continue;
    const slug = canonicalCargoGoodSlug(line.good);
    seenSupplies.add(slug);
    const shortGood = line.good.replace(/^tacsim:/i, "");
    const meta = goodsById?.get(line.good) ?? goodsById?.get(shortGood);
    const unitMassKg = line.unitMassKg ?? (meta?.massKgPerUnit || (line.qty > 0 ? line.massKg / line.qty : 0));
    const unitVolumeL = line.unitVolumeL ?? meta?.volumeLPerUnit ?? 0;
    out.push({
      ...line,
      unitMassKg,
      unitVolumeL,
      volumeL: line.volumeL ?? unitVolumeL * line.qty,
      isSupply: true,
    });
  }

  const fuelT = Math.floor(Math.max(0, stowage.propellantKg ?? 0) / 1000);
  if (fuelT > 0 && !seenSupplies.has("propellant")) {
    const meta = goodsById?.get("propellant");
    out.push({
      good: "propellant",
      label: meta?.label ?? "reaction mass",
      qty: fuelT,
      unit: meta?.ledgerUnit ?? "t",
      massKg: stowage.propellantKg,
      unitMassKg: meta?.massKgPerUnit ?? 1000,
      unitVolumeL: meta?.volumeLPerUnit ?? 1000,
      volumeL: fuelT * (meta?.volumeLPerUnit ?? 1000),
      stowage: "stow.propellant",
      category: "ship_supply",
      referenceMinor: (meta?.referencePriceCr ?? 40) * 100,
      isSupply: true,
    });
  }

  const storesD = Math.floor(Math.max(0, stowage.provisionsCrewDays ?? 0));
  if (storesD > 0 && !seenSupplies.has("provisions")) {
    const meta = goodsById?.get("provisions");
    out.push({
      good: "provisions",
      label: meta?.label ?? "voyage provisions",
      qty: storesD,
      unit: meta?.ledgerUnit ?? "crew_day",
      massKg: storesD * (meta?.massKgPerUnit ?? 4),
      unitMassKg: meta?.massKgPerUnit ?? 4,
      unitVolumeL: meta?.volumeLPerUnit ?? 10,
      volumeL: storesD * (meta?.volumeLPerUnit ?? 10),
      stowage: "stow.provisions",
      category: "ship_supply",
      referenceMinor: (meta?.referencePriceCr ?? 10) * 100,
      isSupply: true,
    });
  }

  return out;
}

/**
 * Resale hint for Vendor Shop ask rows: prefers real daily published cross-port bids,
 * falling back to the reference corridor hint when bulletins are absent.
 */
export function formatBulletinResaleHint(
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  venue: string | null | undefined,
  goodId: string | null | undefined,
  askUnitPriceMinor = 0,
): string | null {
  const best = getBestBulletinBid(trade, goodId, true);
  if (best && best.bestBidMinor !== null) {
    const bidStr = best.bestBidText || formatMinorCredits(best.bestBidMinor);
    if (askUnitPriceMinor > 0) {
      const deltaMinor = best.bestBidMinor - askUnitPriceMinor;
      if (deltaMinor > 0) {
        return `→ ${best.portName} (${bidStr} bid, +${Math.floor(deltaMinor / 100)}cr/u · daily)`;
      }
      return `→ ${best.portName} (${bidStr} bid · daily)`;
    }
    return `→ ${best.portName} (${bidStr} bid · daily)`;
  }
  return getCorridorMarginHint(venue, goodId, askUnitPriceMinor);
}

export function formatBulletinAgeSummary(
  bulletin: MarketBulletinSnapshot | null | undefined,
): string {
  if (!bulletin) return "Daily Port Bulletin · syncing…";
  const ageText = bulletin.ageIcHours > 0 ? `${bulletin.ageIcHours}h IC ago` : "fresh";
  return `Daily Port Bulletin · IC Day ${bulletin.publishedIcDay} (${ageText})`;
}

export interface SellableCargoOffer {
  bid: PortListingRow;
  heldQty: number;
  sellQty: number;
  unit: string;
  grossMinor: number;
  sellAll: boolean;
}

/**
 * Wave 172: Matches held non-consumable cargo lots against funded Port Bids at the current
 * venue so arriving traders get a 1-click `[SELL CARGO]` payday strip without hunting the
 * Port Bids table. Picks the highest-paying funded bid per held good, sorted by largest gross.
 */
export function computeSellableCargoOffers(
  bids: readonly PortListingRow[],
  stowage: StowageSnapshot,
): SellableCargoOffer[] {
  const cargoLines = stowage.cargoLines ?? [];
  if (bids.length === 0 || cargoLines.length === 0) return [];

  const heldBySlug = new Map<string, { qty: number; sellable: number; unit: string }>();
  for (const line of cargoLines) {
    const qty = Math.floor(line.qty);
    if (!Number.isFinite(qty) || qty <= 0) continue;
    const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (!slug || slug === "propellant" || slug === "provisions") continue;
    const prev = heldBySlug.get(slug);
    heldBySlug.set(slug, {
      qty: (prev?.qty ?? 0) + qty,
      sellable: (prev?.sellable ?? 0) + sellableUnits(line),
      unit: prev?.unit || line.unit || "t",
    });
  }
  if (heldBySlug.size === 0) return [];

  const bestBySlug = new Map<string, SellableCargoOffer>();
  for (const bid of bids) {
    if (bid.side !== "bid" || !bid.funded || bid.quantity <= 0 || bid.unitPriceMinor <= 0) {
      continue;
    }
    const slug = canonicalCargoGoodSlug(bid.goodId) || canonicalCargoGoodSlug(bid.itemName);
    if (!slug) continue;
    const held = heldBySlug.get(slug);
    if (!held || held.qty <= 0) continue;

    const sellQty = Math.min(held.sellable, Math.floor(bid.quantity));
    if (sellQty <= 0) continue;
    const grossMinor = sellQty * bid.unitPriceMinor;
    const candidate: SellableCargoOffer = {
      bid,
      heldQty: held.qty,
      sellQty,
      unit: bid.unit || held.unit || "t",
      grossMinor,
      sellAll: sellQty >= held.qty,
    };

    const existing = bestBySlug.get(slug);
    if (
      !existing ||
      bid.unitPriceMinor > existing.bid.unitPriceMinor ||
      (bid.unitPriceMinor === existing.bid.unitPriceMinor &&
        (sellQty > existing.sellQty ||
          (sellQty === existing.sellQty && bid.listingId < existing.bid.listingId)))
    ) {
      bestBySlug.set(slug, candidate);
    }
  }

  return [...bestBySlug.values()].sort(
    (a, b) => b.grossMinor - a.grossMinor || a.bid.listingId - b.bid.listingId,
  );
}

export interface RouteSupplyTopUpItem {
  slug: "propellant" | "provisions";
  haveQty: number;
  needQty: number;
  qty: number;
  unit: "t" | "d";
  label: string;
  destLabel: string;
  ask: PortListingRow;
  costMinor: number;
  costText: string;
}

export interface RouteSupplyTopUpPlan {
  destLabel: string;
  items: RouteSupplyTopUpItem[];
  canBuyAll: boolean;
  totalCostMinor: number;
  totalCostText: string;
}

export interface ChartRouteSupplyInput {
  venue: string;
  body: string;
  to: string;
  loaded?: { burn_t: number; crew_days: number } | null;
  empty?: { burn_t: number; crew_days: number } | null;
}

/**
 * Wave 174: Computes exact route propellant & provisions top-ups from live `sky.chart` telemetry,
 * picking the cheapest in-stock port ask for each consumable, reporting `have/need` progress,
 * and surfacing a 1-click "Top Up All" plan whenever both supplies are short and affordable.
 */
export function computeRouteSupplyTopUps(
  routes: readonly ChartRouteSupplyInput[],
  asks: readonly PortListingRow[],
  goodsById: ReadonlyMap<string, GoodItemDef>,
  stowage: StowageSnapshot,
  creditsMinor: number,
  targetPort: string | null | undefined,
): RouteSupplyTopUpPlan | null {
  if (routes.length === 0 || asks.length === 0) return null;
  const target = (targetPort || "stickney").trim().toLowerCase();
  const matched = routes.find(
    (r) =>
      r.venue.toLowerCase() === target ||
      r.body.toLowerCase() === target ||
      r.to.toLowerCase().includes(target),
  );
  const passage = matched?.loaded ?? matched?.empty ?? null;
  if (!passage) return null;

  const destLabel = matched?.to || target;
  const items: RouteSupplyTopUpItem[] = [];

  const haveFuelT = Math.floor(Math.max(0, stowage.propellantKg) / 1000);
  const needFuelT = Math.ceil(passage.burn_t);
  if (needFuelT > 0 && haveFuelT < needFuelT) {
    const fuelAsk = pickCheapestVendorAsk(asks, "propellant");
    if (fuelAsk) {
      const res = computeSmartVendorQuickBuy(
        fuelAsk,
        "propellant",
        needFuelT,
        false,
        goodsById,
        stowage,
        creditsMinor,
      );
      if (res.qty > 0) {
        const costMinor = fuelAsk.unitPriceMinor * res.qty;
        items.push({
          slug: "propellant",
          haveQty: haveFuelT,
          needQty: needFuelT,
          qty: res.qty,
          unit: "t",
          label: `Top Up +${res.qty}t Fuel`,
          destLabel,
          ask: fuelAsk,
          costMinor,
          costText: `${(costMinor / 100).toFixed(2)}cr`,
        });
      }
    }
  }

  const haveStoresD = Math.max(0, Math.floor(stowage.provisionsCrewDays));
  const needStoresD = Math.ceil(passage.crew_days);
  if (needStoresD > 0 && haveStoresD < needStoresD) {
    const provAsk = pickCheapestVendorAsk(asks, "provisions");
    if (provAsk) {
      const res = computeSmartVendorQuickBuy(
        provAsk,
        "provisions",
        needStoresD,
        false,
        goodsById,
        stowage,
        creditsMinor,
      );
      if (res.qty > 0) {
        const costMinor = provAsk.unitPriceMinor * res.qty;
        items.push({
          slug: "provisions",
          haveQty: haveStoresD,
          needQty: needStoresD,
          qty: res.qty,
          unit: "d",
          label: `Top Up +${res.qty}d Provisions`,
          destLabel,
          ask: provAsk,
          costMinor,
          costText: `${(costMinor / 100).toFixed(2)}cr`,
        });
      }
    }
  }

  if (items.length === 0) return null;
  const totalCostMinor = items.reduce((sum, it) => sum + it.costMinor, 0);
  const canBuyAll =
    items.length >= 2 &&
    (!Number.isFinite(creditsMinor) || creditsMinor < 0 || totalCostMinor <= creditsMinor);
  return {
    destLabel,
    items,
    canBuyAll,
    totalCostMinor,
    totalCostText: `${(totalCostMinor / 100).toFixed(2)}cr`,
  };
}

export interface VendorQuickBuyPlan {
  ask: PortListingRow;
  slug: string;
  qty: number;
  isTopUp: boolean;
  capacityFull: boolean;
  routeBoosted: boolean;
  reservedFuelMinor: number;
  costMinor: number;
  costText: string;
  buttonLabel: string;
}

/**
 * Wave 175: Picks the best funded bid matching held ship cargo for a vendor NPC modal,
 * prioritizing an active sell-only quest commodity and skipping unfunded bids & consumables.
 */
export function pickBestFundedVendorBid(
  bids: readonly PortListingRow[],
  stowage: StowageSnapshot,
  questSellSlug?: string | null,
): { bid: PortListingRow; qty: number; sellAll: boolean; isQuest: boolean } | null {
  const offers = computeSellableCargoOffers(bids, stowage);
  if (offers.length === 0) return null;
  const wantQuest = questSellSlug ? canonicalCargoGoodSlug(questSellSlug) : "";
  if (wantQuest) {
    const qMatch = offers.find(
      (o) =>
        canonicalCargoGoodSlug(o.bid.goodId) === wantQuest ||
        canonicalCargoGoodSlug(o.bid.itemName) === wantQuest,
    );
    if (qMatch) {
      return { bid: qMatch.bid, qty: qMatch.sellQty, sellAll: qMatch.sellAll, isQuest: true };
    }
  }
  const top = offers[0]!;
  return { bid: top.bid, qty: top.sellQty, sellAll: top.sellAll, isQuest: false };
}

/**
 * Wave 175: Computes a route-aware, fuel-safe 1-click NPC vendor buy plan:
 * - For propellant & provisions (including active Step 2 quest prompts), boosts target to cover
 *   live `sky.chart` corridor burn/crew-days so new pilots never under-buy fuel and have to walk
 *   back off their ship.
 * - For commercial cargo (metals, industrial_parts, etc.), reserves credits needed for missing
 *   route fuel/stores so clicking Buy at a merchant never drains fuel money.
 */
export function computeVendorQuickBuyPlan(params: {
  ask: PortListingRow;
  slug: string;
  isQuestTarget: boolean;
  questTargetQty: number;
  routes: readonly ChartRouteSupplyInput[];
  targetPort: string | null | undefined;
  asks: readonly PortListingRow[];
  goodsById: ReadonlyMap<string, GoodItemDef>;
  stowage: StowageSnapshot;
  creditsMinor: number;
}): VendorQuickBuyPlan {
  const {
    ask,
    isQuestTarget,
    questTargetQty,
    routes,
    targetPort,
    asks,
    goodsById,
    stowage,
    creditsMinor,
  } = params;
  const slug = canonicalCargoGoodSlug(params.slug || ask.goodId);
  const target = (targetPort || "stickney").trim().toLowerCase();
  const matchedRoute = routes.find(
    (r) =>
      r.venue.toLowerCase() === target ||
      r.body.toLowerCase() === target ||
      r.to.toLowerCase().includes(target),
  );
  const passage = matchedRoute?.loaded ?? matchedRoute?.empty ?? null;
  const needFuelT = passage && passage.burn_t > 0 ? Math.ceil(passage.burn_t) : 0;
  const needStoresD = passage && passage.crew_days > 0 ? Math.ceil(passage.crew_days) : 0;

  const haveQty =
    slug === "propellant"
      ? Math.floor(Math.max(0, stowage.propellantKg) / 1000)
      : slug === "provisions"
        ? Math.max(0, Math.floor(stowage.provisionsCrewDays))
        : (stowage.cargoLines ?? []).reduce(
            (acc, l) => (canonicalCargoGoodSlug(l.good) === slug ? acc + l.qty : acc),
            0,
          );

  let routeBoosted = false;
  let desiredQty: number;
  if (slug === "propellant") {
    if (isQuestTarget && questTargetQty > 0) {
      const targetTotal = Math.max(questTargetQty, needFuelT);
      routeBoosted = needFuelT > questTargetQty;
      desiredQty = Math.max(1, targetTotal - haveQty);
    } else {
      desiredQty = Math.max(70, needFuelT);
    }
  } else if (slug === "provisions") {
    if (isQuestTarget && questTargetQty > 0) {
      const targetTotal = Math.max(questTargetQty, needStoresD);
      routeBoosted = needStoresD > questTargetQty;
      desiredQty = Math.max(1, targetTotal - haveQty);
    } else {
      desiredQty = Math.max(30, needStoresD);
    }
  } else {
    desiredQty =
      isQuestTarget && questTargetQty > 0
        ? Math.max(1, questTargetQty - haveQty)
        : slug === "metals"
          ? 60
          : slug === "industrial_parts"
            ? 35
            : 10;
  }

  let effectiveCredits = creditsMinor;
  let reservedFuelMinor = 0;
  if (slug !== "propellant" && slug !== "provisions" && creditsMinor > 0 && (needFuelT > 0 || needStoresD > 0)) {
    const topUpPlan = computeRouteSupplyTopUps(routes, asks, goodsById, stowage, creditsMinor, targetPort);
    const neededReserve = topUpPlan?.totalCostMinor ?? 0;
    if (neededReserve > 0) {
      const spendable = Math.max(0, creditsMinor - neededReserve);
      if (!isQuestTarget || spendable >= ask.unitPriceMinor) {
        reservedFuelMinor = neededReserve;
        effectiveCredits = spendable;
      }
    }
  }

  let qty = 0;
  let isTopUp = false;
  let capacityFull = false;
  if (reservedFuelMinor > 0 && effectiveCredits < ask.unitPriceMinor) {
    // Check capacity first so a full hold reports capacityFull accurately.
    const capProbe = computeSmartVendorQuickBuy(ask, slug, desiredQty, isQuestTarget, goodsById, stowage, -1);
    capacityFull = capProbe.capacityFull;
    qty = 0;
  } else {
    const smart = computeSmartVendorQuickBuy(
      ask,
      slug,
      desiredQty,
      isQuestTarget,
      goodsById,
      stowage,
      effectiveCredits,
    );
    qty = smart.qty;
    isTopUp = smart.isTopUp;
    capacityFull = smart.capacityFull;
  }

  const costMinor = ask.unitPriceMinor * qty;
  const costText = `${(costMinor / 100).toFixed(2)}cr`;
  const showTopUpPrefix =
    isTopUp || (isQuestTarget && haveQty > 0 && (slug === "propellant" || slug === "provisions"));
  const verb = showTopUpPrefix ? `Top Up +${qty}` : `Buy ${qty}`;
  const tagSuffix = routeBoosted
    ? " · Route-Ready"
    : reservedFuelMinor > 0
      ? " · fuel reserved"
      : "";
  const buttonLabel = `${verb} ${ask.itemName}${tagSuffix} (${costText})`;

  return {
    ask,
    slug,
    qty,
    isTopUp: showTopUpPrefix,
    capacityFull,
    routeBoosted,
    reservedFuelMinor,
    costMinor,
    costText,
    buttonLabel,
  };
}

export interface ProfitableCorridorLoadPlan {
  ask: PortListingRow;
  qty: number;
  destLabel: string;
  totalCostMinor: number;
  estProfitMinor: number;
  unitProfitCr: number;
  reservedFuelMinor: number;
}

export interface BulletinArbitrageOpportunity {
  ask: PortListingRow;
  qty: number;
  destPortId: string;
  destLabel: string;
  totalCostMinor: number;
  estProfitMinor: number;
  unitProfitCr: number;
  remoteUnitBidMinor: number;
  reservedFuelMinor: number;
  isBulletinBacked: boolean;
}

function normalizeArbitrageGoodSlug(raw: string): string {
  const s = (raw ?? "")
    .trim()
    .toLowerCase()
    .replace(/^tacsim:/, "")
    .replace(/[\s-]+/g, "_");
  if (s === "metal_concentrate" || s === "refined_metals") return "metals";
  return s;
}

/**
 * Wave E: Ranks profitable cross-port trade runs from the current port by crossing every
 * in-stock local Ask against live Daily Port Bulletin remote bids (with credit reservation for
 * missing route fuel/stores and hold mass/volume clamping). Falls back to the classic
 * Ceres <-> Stickney corridor reference rates when no bulletins are loaded yet.
 */
export function computeBulletinArbitrageOpportunities(opts: {
  venue: string | null | undefined;
  asks: readonly PortListingRow[];
  marketBulletins?: MarketBulletinSnapshot | null;
  goodsById: ReadonlyMap<string, GoodItemDef>;
  stowage: StowageSnapshot;
  creditsMinor: number;
  routeReserveMinor?: number;
  maxResults?: number;
}): BulletinArbitrageOpportunity[] {
  const {
    venue,
    asks,
    marketBulletins,
    goodsById,
    stowage,
    creditsMinor,
    routeReserveMinor = 0,
    maxResults = 3,
  } = opts;
  if (asks.length === 0 || creditsMinor <= 0) return [];

  const reserved = Math.max(0, Math.trunc(routeReserveMinor));
  const spendableMinor = Math.max(0, creditsMinor - reserved);
  if (spendableMinor <= 0) return [];

  const byGood = marketBulletins?.byGood ?? null;
  const bestByKey = new Map<string, BulletinArbitrageOpportunity>();

  if (byGood && Object.keys(byGood).length > 0) {
    const normalizedBulletinIndex = new Map<string, PortBulletinQuote[]>();
    for (const [key, quotes] of Object.entries(byGood)) {
      const nk = normalizeArbitrageGoodSlug(key);
      if (!nk || !Array.isArray(quotes)) continue;
      const existing = normalizedBulletinIndex.get(nk);
      if (existing) existing.push(...quotes);
      else normalizedBulletinIndex.set(nk, [...quotes]);
    }

    for (const ask of asks) {
      if (ask.side !== "ask" || ask.quantity <= 0 || ask.unitPriceMinor <= 0) continue;
      const canon = normalizeArbitrageGoodSlug(ask.goodId);
      const quotes = normalizedBulletinIndex.get(canon);
      if (!quotes || quotes.length === 0) continue;

      const fitUnits = computeRemainingFitUnits(ask, goodsById, stowage);
      if (fitUnits === null || fitUnits <= 0) continue;
      const affordUnits = Math.floor(spendableMinor / ask.unitPriceMinor);
      if (affordUnits <= 0) continue;

      for (const q of quotes) {
        if (q.isCurrentPort) continue;
        if (typeof q.bestBidMinor !== "number" || q.bestBidMinor <= ask.unitPriceMinor) continue;
        // Review B-55: exhausted remote bid (`bidQty <= 0`) buys zero units — never treat as unlimited.
        if (q.bidQty <= 0) continue;
        const unitMarginMinor = q.bestBidMinor - ask.unitPriceMinor;
        const capByBid = Math.min(ask.quantity, q.bidQty);
        const qty = Math.min(capByBid, fitUnits, affordUnits);
        if (qty <= 0 || (ask.soldWhole && qty < ask.quantity)) continue;

        const destPortId = (q.portId || q.venue || "").trim().toLowerCase() || "stickney";
        const destLabel = (q.portName || q.portId || q.venue || destPortId).trim();
        const candidate: BulletinArbitrageOpportunity = {
          ask,
          qty,
          destPortId,
          destLabel,
          totalCostMinor: qty * ask.unitPriceMinor,
          estProfitMinor: qty * unitMarginMinor,
          unitProfitCr: Math.floor(unitMarginMinor / 100),
          remoteUnitBidMinor: q.bestBidMinor,
          reservedFuelMinor: reserved,
          isBulletinBacked: true,
        };
        const dedupeKey = `${canon}->${destPortId}`;
        const prev = bestByKey.get(dedupeKey);
        if (!prev || candidate.estProfitMinor > prev.estProfitMinor) {
          bestByKey.set(dedupeKey, candidate);
        }
      }
    }
  }

  // Review B-44: Show nothing when no live remote bulletin bid is known (never fall back to hard-coded bids).
  void venue;

  const ranked = [...bestByKey.values()].sort(
    (a, b) => b.estProfitMinor - a.estProfitMinor || b.unitProfitCr - a.unitProfitCr,
  );
  return maxResults > 0 ? ranked.slice(0, maxResults) : ranked;
}

/**
 * Wave 171 / Review B-44: Computes a fuel-safe profitable corridor cargo load that fits the ship's remaining
 * hold mass & volume while reserving credits for any missing route fuel & provisions top-up.
 * Requires live remote Daily Port Bulletin bids — returns `null` when remote bids are unknown.
 */
export function computeProfitableCorridorLoad(
  venue: string | null | undefined,
  asks: readonly PortListingRow[],
  goodsById: ReadonlyMap<string, GoodItemDef>,
  stowage: StowageSnapshot,
  creditsMinor: number,
  routeReserveMinor = 0,
  marketBulletins?: PortTradeSnapshot["marketBulletins"],
): ProfitableCorridorLoadPlan | null {
  if (!venue || asks.length === 0 || creditsMinor <= 0 || !marketBulletins) return null;
  const best = computeBulletinArbitrageOpportunities({
    venue,
    asks,
    marketBulletins,
    goodsById,
    stowage,
    creditsMinor,
    routeReserveMinor,
    maxResults: 1,
  })[0];
  if (!best) return null;
  return {
    ask: best.ask,
    qty: best.qty,
    destLabel: best.destLabel,
    totalCostMinor: best.totalCostMinor,
    estProfitMinor: best.estProfitMinor,
    unitProfitCr: best.unitProfitCr,
    reservedFuelMinor: best.reservedFuelMinor,
  };
}

export function supportsKirkwoodViaOption(
  originPort: string | null | undefined,
  destPort: string | null | undefined,
): boolean {
  if (!destPort) return false;
  const dest = destPort.trim().toLowerCase();
  const origin = (originPort ?? "").trim().toLowerCase();
  const destIsStickney = dest === "stickney" || dest.includes("stickney") || dest === "phobos";
  const destIsCeres = dest === "ceres" || dest.includes("ceres") || dest.includes("freeport");
  if (!origin) return destIsStickney || destIsCeres;
  const originIsCeres = origin === "ceres" || origin.includes("ceres") || origin.includes("freeport");
  const originIsStickney = origin === "stickney" || origin.includes("stickney") || origin === "phobos";
  return (originIsCeres && destIsStickney) || (originIsStickney && destIsCeres);
}

export function formatCorridorPlanCommand(
  verb: "plan" | "undock" | "order depart",
  destPort: string,
  viaKirkwood: boolean,
  originPort?: string | null,
): string {
  const cleanDest = destPort.trim() || "stickney";
  const suffix = viaKirkwood && supportsKirkwoodViaOption(originPort, cleanDest) ? " via=kirkwood" : "";
  return `+ship/${verb} ${cleanDest}${suffix}`;
}

/**
 * Wave H: Formats an authoritative `@inv/move <fromVault>/<good>:<qty>=<toVault>` transfer
 * between a docked ship's hold vault and the player's port storage locker vault.
 */
export function formatVaultMoveCommand(
  fromVaultId: number | null | undefined,
  toVaultId: number | null | undefined,
  goodId: string,
  quantity: number,
): string | null {
  if (
    typeof fromVaultId !== "number" ||
    typeof toVaultId !== "number" ||
    !Number.isFinite(fromVaultId) ||
    !Number.isFinite(toVaultId) ||
    fromVaultId <= 0 ||
    toVaultId <= 0 ||
    fromVaultId === toVaultId
  ) {
    return null;
  }
  const qty = Math.trunc(quantity);
  if (!Number.isFinite(qty) || qty <= 0) return null;
  const cleanGood = (goodId ?? "").trim().replace(/^tacsim:/i, "");
  if (!cleanGood) return null;
  return `@inv/move ${Math.trunc(fromVaultId)}/${cleanGood}:${qty}=${Math.trunc(toVaultId)}`;
}

export function buildNpcTopics(npcName: string): Array<{ label: string; command: string }> {
  const low = npcName.toLowerCase();
  if (low.includes("ilse")) {
    return [
      { label: "How do I enroll a Dray?", command: `say ${npcName}, how do I enroll for a Co-op Dray?` },
      { label: "Explain the lay & buyout", command: `say ${npcName}, how do the lay and buyout work?` },
      { label: "Check my statement", command: `say ${npcName}, can you check where my Co-op statement stands?` },
    ];
  }
  if (low.includes("qureshi")) {
    return [
      { label: "Ask about volatiles & fuel", command: `say ${npcName}, what are Occator's volatiles and reaction mass lines looking like?` },
      { label: "Ask about +survey work", command: `say ${npcName}, what survey commissions is Occator running?` },
    ];
  }
  if (low.includes("margit") || low.includes("søndergaard") || low.includes("sondergaard")) {
    return [
      { label: "Ask about concentrate & alloy", command: `say ${npcName}, how are the concentrate ask and Freeport Works alloy bid looking?` },
      { label: "Which claims consign here?", command: `say ${npcName}, which Belt claims consigned the concentrate on the board?` },
    ];
  }
  if (low.includes("dov")) {
    return [
      { label: "Ask about provisions cases", command: `say ${npcName}, how many cases of provisions do I need for Stickney?` },
      { label: "Ask about bunkering schedule", command: `say ${npcName}, how do I put reaction mass on my loading schedule?` },
    ];
  }
  if (low.includes("halvorsen")) {
    return [
      { label: "Ask about Clearing & +credit", command: `say ${npcName}, how does Ceres Clearing handle pilot accounts?` },
      { label: "What is dry money?", command: `say ${npcName}, what do people mean by dry money versus wet money?` },
    ];
  }
  if (low.includes("mbatha")) {
    return [
      { label: "Ask about hull valuation", command: `say ${npcName}, how does Tycho Mutual value a Dray on the board?` },
      { label: "Ask about Re-float Program", command: `say ${npcName}, how does the Re-float Program work?` },
    ];
  }
  return [
    { label: "Ask about First Captain hulls", command: `say ${npcName}, how do I charter a Co-op Dray?` },
    { label: "Ask about Stickney & Kirkwood lane", command: `say ${npcName}, how is the lane to Stickney looking?` },
  ];
}

/**
 * Wave 212: Formats a deterministic, shareable Onboard Ship Simulator run receipt
 * mirroring Unity's `FormatShipSimRunReceipt` and TUI's `format_last_sim_debrief_receipt`.
 */
export function formatShipSimRunReceipt(d: SimulatorDebriefSummary): string {
  const title = (d.drillTitle || d.drillId || "Drill").trim();
  const medal =
    d.medal && d.medal.trim().length > 0 && d.medal.trim().toLowerCase() !== "none"
      ? ` (${d.medal.trim()})`
      : "";
  const totalS = Math.max(0, Math.floor((d.elapsedMs || 0) / 1000));
  const mm = String(Math.floor(totalS / 60)).padStart(2, "0");
  const ss = String(totalS % 60).padStart(2, "0");
  const accPct =
    d.shots > 0 ? Math.min(100, Math.max(0, Math.round((d.hits * 100) / d.shots))) : 0;
  const rankPart = d.rank && d.rank > 0 ? ` · #${d.rank}` : "";
  const digestPart = d.digest && d.digest.trim().length > 0 ? ` · digest:${d.digest.trim()}` : "";
  const lagPart = d.relayDelayS > 0 ? ` (+${d.relayDelayS}s lag)` : " (port LAN)";
  return `[SIM] ${title} · ${d.score} pts${medal} · ${mm}:${ss} · ${d.kills}K · ${accPct}% acc · ${d.integrityPct}% hull${rankPart}${digestPart}${lagPart}`;
}

// ── Wave LU: Exchange Live P/L, Affordability & Search/Quick-Filter Helpers ──

export type ExchangeQuickFilter = "all" | "in_hold" | "profitable";

// ── Review B-78 / B-83: Authoritative Server Sale Proceeds & Fee Deductions ──
// Mirrors `crates/tacsim/src/port/proceeds.rs:92-109` (Co-op share above reference),
// `crates/mush-market/src/fees.rs:29-33` (1% listing fee, 3% operator cut, 1% sink levy),
// and `crates/tacsim/src/port/import_duty.rs:9-10` (import duty on catalog reference value).

export const PERSONAL_LISTING_FEE_PERMILLE = 10;
/** The least listing fee at a port, 10 cr (`berth.rs`, `LISTING_FLOOR_CR`). */
export const PERSONAL_LISTING_FEE_FLOOR_MINOR = 1_000;

/** What a personal listing of `grossMinor` costs to post (53a B-235). */
export function personalListingFeeMinor(grossMinor: number): number {
  if (grossMinor <= 0) return 0;
  return Math.max(PERSONAL_LISTING_FEE_FLOOR_MINOR, Math.floor((grossMinor * PERSONAL_LISTING_FEE_PERMILLE) / 1000));
}
export const PORT_LOCKER_MAX_KG = 20_000;
export const PORT_LOCKER_MAX_L = 40_000;

/**
 * Review B-198: Import duty reference price (`crates/tacsim/src/port/import_duty.rs:74-82`)
 * ALWAYS uses `goods.json` `reference_major` first rather than Co-op `programme.reference_minor`.
 */
export function resolveImportDutyReferencePriceMinor(
  goodSlug: string | null | undefined,
  stowage?: StowageSnapshot | null,
  goodsById?: ReadonlyMap<string, GoodItemDef> | null,
): number {
  const slug = canonicalCargoGoodSlug(goodSlug);
  if (!slug) return 0;
  if (goodsById) {
    const def = goodsById.get(slug) ?? goodsById.get(`tacsim:${slug}`);
    if (def && def.referencePriceCr > 0) {
      return Math.round(def.referencePriceCr * 100);
    }
  }
  for (const line of stowage?.cargoLines ?? []) {
    const g = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (g === slug && typeof line.referenceMinor === "number" && line.referenceMinor > 0) {
      return Math.round(line.referenceMinor);
    }
  }
  const builtIn = DEFAULT_GOOD_REFERENCE_MINOR[slug];
  return typeof builtIn === "number" && builtIn > 0 ? builtIn : 0;
}

export interface BidProfitPreview {
  grossMinor: number;
  netProceedsMinor: number;
  deductionsMinor: number;
  unitBasisMinor: number | null;
  costSource: string | null;
  profitMinor: number | null;
  tone: "profit" | "loss" | "even" | "none";
  label: string | null;
}

export function computeBidProfitPreview(
  row: PortListingRow,
  qty: number,
  stowage: StowageSnapshot | null | undefined,
  opts?: {
    goodsById?: ReadonlyMap<string, GoodItemDef> | null;
    coopSharePermille?: number;
    importDutyPermille?: number;
  },
): BidProfitPreview {
  const safeQty = Math.max(1, Math.trunc(qty || 1));
  const grossMinor = row.unitPriceMinor > 0 ? row.unitPriceMinor * safeQty : 0;
  if (grossMinor <= 0) {
    return {
      grossMinor: 0,
      netProceedsMinor: 0,
      deductionsMinor: 0,
      unitBasisMinor: null,
      costSource: null,
      profitMinor: null,
      tone: "none",
      label: null,
    };
  }
  const refMinor = resolveGoodReferencePriceMinor(
    row.goodId || row.itemName,
    stowage,
    opts?.goodsById,
    row.unitPriceMinor,
  );
  const breakdown = computeSaleNetProceeds({
    unitPriceMinor: row.unitPriceMinor,
    quantity: safeQty,
    referenceMinor: refMinor,
    charterLocked: Boolean(stowage?.charterLocked),
    coopSharePermille: opts?.coopSharePermille,
    isPersonal: Boolean(row.isPersonal),
    importDutyPermille: opts?.importDutyPermille,
  });
  const basis = getOwnedHoldCostBasis(stowage, row.goodId, row.itemName);
  if (!basis) {
    return {
      grossMinor,
      netProceedsMinor: breakdown.netProceedsMinor,
      deductionsMinor: breakdown.totalDeductionsMinor,
      unitBasisMinor: null,
      costSource: null,
      profitMinor: null,
      tone: "none",
      label: getOwnedQuantity(stowage, row.goodId, row.itemName) > 0 ? "Cost unknown" : null,
    };
  }
  const profitMinor = breakdown.netProceedsMinor - basis.avgCostMinor * safeQty;
  if (basis.costSource === "mined") {
    return {
      grossMinor,
      netProceedsMinor: breakdown.netProceedsMinor,
      deductionsMinor: breakdown.totalDeductionsMinor,
      unitBasisMinor: 0,
      costSource: "mined",
      profitMinor: breakdown.netProceedsMinor,
      tone: "profit",
      label: `Mined (+${formatMinorCredits(breakdown.netProceedsMinor)} net)`,
    };
  }
  if (profitMinor > 0) {
    return {
      grossMinor,
      netProceedsMinor: breakdown.netProceedsMinor,
      deductionsMinor: breakdown.totalDeductionsMinor,
      unitBasisMinor: basis.avgCostMinor,
      costSource: basis.costSource,
      profitMinor,
      tone: "profit",
      label: `Est. +${formatMinorCredits(profitMinor)} profit`,
    };
  }
  if (profitMinor < 0) {
    return {
      grossMinor,
      netProceedsMinor: breakdown.netProceedsMinor,
      deductionsMinor: breakdown.totalDeductionsMinor,
      unitBasisMinor: basis.avgCostMinor,
      costSource: basis.costSource,
      profitMinor,
      tone: "loss",
      label: `Est. -${formatMinorCredits(Math.abs(profitMinor))} loss`,
    };
  }
  return {
    grossMinor,
    netProceedsMinor: breakdown.netProceedsMinor,
    deductionsMinor: breakdown.totalDeductionsMinor,
    unitBasisMinor: basis.avgCostMinor,
    costSource: basis.costSource,
    profitMinor: 0,
    tone: "even",
    label: "Break-even",
  };
}

export interface AskTradePreview {
  lineTotalMinor: number;
  creditShortfallMinor: number;
  fitsNow: number | null;
  exceedsHold: boolean;
  bestRemoteBidMinor: number | null;
  bestRemotePortName: string | null;
  projectedProfitMinor: number | null;
}

export function computeAskTradePreview(
  trade: Pick<PortTradeSnapshot, "marketBulletins" | "creditsMinor">,
  venue: string | null | undefined,
  row: PortListingRow,
  qty: number,
  goodsById: ReadonlyMap<string, GoodItemDef>,
  stowage: StowageSnapshot,
  hasActiveHull: boolean,
): AskTradePreview {
  const safeQty = Math.max(1, Math.trunc(qty || 1));
  const lineTotalMinor = row.unitPriceMinor > 0 ? row.unitPriceMinor * safeQty : 0;
  const creditShortfallMinor =
    lineTotalMinor > 0 && trade.creditsMinor >= 0 && lineTotalMinor > trade.creditsMinor
      ? lineTotalMinor - trade.creditsMinor
      : 0;
  const fitsNow = hasActiveHull ? computeRemainingFitUnits(row, goodsById, stowage) : null;
  const exceedsHold = fitsNow !== null && safeQty > fitsNow;

  let bestRemoteBidMinor: number | null = null;
  let bestRemotePortName: string | null = null;
  // Review B-44: Only show remote resale profit backed by live Daily Bulletin bids; never fall back to hard-coded bids.
  void venue;
  const bestRemote = getBestBulletinBid(trade, row.goodId, true, safeQty);
  if (bestRemote && bestRemote.bestBidMinor !== null && bestRemote.bestBidMinor > row.unitPriceMinor && row.unitPriceMinor > 0) {
    bestRemoteBidMinor = bestRemote.bestBidMinor;
    bestRemotePortName = bestRemote.portName;
  }
  let projectedProfitMinor: number | null = null;
  if (bestRemoteBidMinor !== null && row.unitPriceMinor > 0 && bestRemoteBidMinor > row.unitPriceMinor) {
    const sellQty = bestRemote && bestRemote.bidQty > 0 ? Math.min(safeQty, bestRemote.bidQty) : safeQty;
    const refMinor = resolveGoodReferencePriceMinor(row.goodId || row.itemName, stowage, goodsById, bestRemoteBidMinor);
    const proceeds = computeSaleNetProceeds({
      unitPriceMinor: bestRemoteBidMinor,
      quantity: sellQty,
      referenceMinor: refMinor,
      charterLocked: Boolean(stowage?.charterLocked),
    });
    projectedProfitMinor = proceeds.netProceedsMinor - row.unitPriceMinor * sellQty;
  }

  return {
    lineTotalMinor,
    creditShortfallMinor,
    fitsNow,
    exceedsHold,
    bestRemoteBidMinor,
    bestRemotePortName,
    projectedProfitMinor,
  };
}

export function matchesExchangeSearchAndFilter(
  row: PortListingRow,
  query: string,
  quickFilter: ExchangeQuickFilter,
  stowage: StowageSnapshot,
  trade: Pick<PortTradeSnapshot, "marketBulletins" | "creditsMinor">,
  venue: string | null | undefined,
): boolean {
  const q = (query ?? "").trim().toLowerCase();
  if (q.length > 0) {
    const idToken = `#${row.listingId}`;
    const hit =
      row.itemName.toLowerCase().includes(q) ||
      row.goodId.toLowerCase().includes(q) ||
      row.vendorName.toLowerCase().includes(q) ||
      row.venue.toLowerCase().includes(q) ||
      idToken.includes(q) ||
      String(row.listingId).includes(q);
    if (!hit) return false;
  }

  if (quickFilter === "in_hold") {
    return getOwnedQuantity(stowage, row.goodId, row.itemName) > 0;
  }

  if (quickFilter === "profitable") {
    if (row.side === "ask") {
      const preview = computeAskTradePreview(trade, venue, row, 1, new Map(), stowage, false);
      return (preview.projectedProfitMinor ?? 0) > 0;
    }
    if (!row.funded) return false;
    const owned = getOwnedQuantity(stowage, row.goodId, row.itemName);
    if (owned <= 0) return false;
    return (computeBidProfitPreview(row, 1, stowage).profitMinor ?? 0) > 0;
  }

  return true;
}

// ── Wave LX: Cargo Portfolio Valuation, Sorting & Inventory Search Helpers ───

export type InventorySortMode = "default" | "value" | "profit" | "mass" | "name";

export interface CargoPortfolioSummary {
  lotCount: number;
  totalTonnes: number;
  hasCostBasis: boolean;
  totalCostBasisMinor: number;
  estimatedBestMarketValueMinor: number;
  hasNetPnl: boolean;
  /** Over the lots with a known cost, and over the units that the best bid wants. */
  estimatedNetPnlMinor: number;
  /** Lots whose cost the server does not know: no profit is worked out for them. */
  unknownCostLotCount: number;
  bestPort: BestDestinationCargoPayout | null;
}

/** The bulletin bid that pays the most for a line: what it pays, and the units it takes at that price. */
function cargoLineBestSale(
  item: CargoLine,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
): { soldQty: number; valueMinor: number } {
  if (!item || item.qty <= 0) return { soldQty: 0, valueMinor: 0 };
  const best = getBestBulletinBid(trade, item.good, false, item.qty);
  if (best && best.bestBidMinor !== null) {
    const soldQty = Math.min(item.qty, best.bidQty);
    return { soldQty, valueMinor: best.bestBidMinor * soldQty };
  }
  return { soldQty: item.qty, valueMinor: Math.max(0, item.referenceMinor ?? 0) * item.qty };
}

export function estimateCargoLineBestValueMinor(
  item: CargoLine,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
): number {
  return cargoLineBestSale(item, trade).valueMinor;
}

export function estimateCargoLineNetProfitMinor(
  item: CargoLine,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
): number | null {
  const sale = cargoLineBestSale(item, trade);
  const unitCostMinor = cargoLineUnitCostMinor(item);
  if (sale.valueMinor <= 0 || unitCostMinor === null) return null;
  return sale.valueMinor - unitCostMinor * sale.soldQty;
}

/**
 * Wave LX: Computes aggregate commercial/mined cargo cost basis, estimated best-port market
 * value, unrealized net P/L, and highest-paying single destination port across all 5 ports.
 */
export function computeCargoPortfolioSummary(
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
  goodsById?: ReadonlyMap<string, GoodItemDef>,
): CargoPortfolioSummary {
  const items = getAllStowedItems(stowage, goodsById).filter((it) => !it.isSupply);
  let lotCount = 0;
  let totalMassKg = 0;
  let hasCostBasis = false;
  let totalCostBasisMinor = 0;
  let estimatedBestMarketValueMinor = 0;
  let hasNetPnl = false;
  let estimatedNetPnlMinor = 0;
  let unknownCostLotCount = 0;

  for (const item of items) {
    if (item.qty <= 0) continue;
    lotCount++;
    // Review B-139: Sum actual mass (kg -> tonnes) instead of summing raw ledger unit counts.
    totalMassKg +=
      typeof item.massKg === "number" && Number.isFinite(item.massKg) && item.massKg > 0
        ? item.massKg
        : item.qty * (item.unitMassKg && item.unitMassKg > 0 ? item.unitMassKg : 1000);
    const unitCostMinor = cargoLineUnitCostMinor(item);
    if (unitCostMinor === null) {
      unknownCostLotCount++;
    } else {
      hasCostBasis = true;
      totalCostBasisMinor += unitCostMinor === 0 ? 0 : (item.totalCostMinor ?? unitCostMinor * item.qty);
    }
    estimatedBestMarketValueMinor += estimateCargoLineBestValueMinor(item, trade);
    const netMinor = estimateCargoLineNetProfitMinor(item, trade);
    if (netMinor !== null) {
      hasNetPnl = true;
      estimatedNetPnlMinor += netMinor;
    }
  }
  const totalTonnes = totalMassKg > 0 ? Math.round(totalMassKg / 1000) : 0;

  const bestPort = estimateBestDestinationCargoPayout(stowage, trade?.marketBulletins);

  return {
    lotCount,
    totalTonnes,
    hasCostBasis,
    totalCostBasisMinor,
    estimatedBestMarketValueMinor,
    hasNetPnl,
    estimatedNetPnlMinor,
    unknownCostLotCount,
    bestPort,
  };
}

/**
 * Wave LX: Filters stowed inventory items by category and text search, then sorts by
 * default stowage order, best market value, estimated net profit, total mass, or name.
 */
export function filterAndSortInventoryItems(
  items: readonly CargoLine[],
  category: InventoryCategory,
  searchQuery: string,
  sortMode: InventorySortMode,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
): CargoLine[] {
  const q = (searchQuery ?? "").trim().toLowerCase();
  const filtered = items.filter((item) => {
    if (category !== "all" && classifyInventoryCategory(item) !== category) return false;
    if (q.length > 0) {
      const hit =
        (item.label ?? "").toLowerCase().includes(q) ||
        (item.good ?? "").toLowerCase().includes(q) ||
        (item.category ?? "").toLowerCase().includes(q) ||
        (item.note ?? "").toLowerCase().includes(q);
      if (!hit) return false;
    }
    return true;
  });

  if (sortMode === "default" || filtered.length <= 1) return filtered;

  return [...filtered].sort((a, b) => {
    if (sortMode === "value") {
      const diff = estimateCargoLineBestValueMinor(b, trade) - estimateCargoLineBestValueMinor(a, trade);
      if (diff !== 0) return diff;
    } else if (sortMode === "profit") {
      const pa = estimateCargoLineNetProfitMinor(a, trade) ?? Number.NEGATIVE_INFINITY;
      const pb = estimateCargoLineNetProfitMinor(b, trade) ?? Number.NEGATIVE_INFINITY;
      if (pb !== pa) return pb - pa;
    } else if (sortMode === "mass") {
      const diff = (b.massKg ?? 0) - (a.massKg ?? 0);
      if (diff !== 0) return diff;
    }
    return (a.label || a.good).localeCompare(b.label || b.good);
  });
}

// ── Wave MA: System-Wide Multi-Port Daily Bulletin Spread Matrix ─────────────

export interface BulletinCommoditySpreadRow {
  goodSlug: string;
  goodLabel: string;
  buyPortId: string;
  buyPortName: string;
  buyAskMinor: number;
  buyAskQty: number;
  isBuyAtCurrentPort: boolean;
  sellPortId: string;
  sellPortName: string;
  sellBidMinor: number;
  sellBidQty: number;
  unitSpreadMinor: number;
  roiPct: number;
  bookDepthQty: number;
  holdLoadQty: number;
  estLoadProfitMinor: number;
  /** Wave NY: Route & refining-adjusted arbitrage metrics */
  routeDays?: number;
  estBurnTonnes?: number;
  estTripCostMinor?: number;
  estNetLoadProfitMinor?: number;
  netProfitPerDayMinor?: number;
  refinedProductSlug?: string | null;
  refinedProductLabel?: string | null;
  refinedExtraPerInputMinor?: number;
}

export interface CorridorTransitEstimate {
  days: number;
  burnTonnes: number;
}

const BASELINE_CORRIDOR_TRANSITS: Readonly<Record<string, CorridorTransitEstimate>> = {
  "ceres:deimos": { days: 12.0, burnTonnes: 19 },
  "ceres:isidis": { days: 12.5, burnTonnes: 20 },
  "ceres:luna": { days: 16.0, burnTonnes: 24 },
  "ceres:stickney": { days: 11.5, burnTonnes: 18 },
  "ceres:titan": { days: 28.0, burnTonnes: 42 },
  "deimos:isidis": { days: 1.5, burnTonnes: 4 },
  "deimos:luna": { days: 14.5, burnTonnes: 22 },
  "deimos:stickney": { days: 1.0, burnTonnes: 2 },
  "deimos:titan": { days: 24.5, burnTonnes: 36 },
  "isidis:luna": { days: 15.0, burnTonnes: 23 },
  "isidis:stickney": { days: 1.5, burnTonnes: 4 },
  "isidis:titan": { days: 25.0, burnTonnes: 37 },
  "luna:stickney": { days: 14.0, burnTonnes: 22 },
  "luna:titan": { days: 34.0, burnTonnes: 48 },
  "stickney:titan": { days: 24.0, burnTonnes: 36 },
};

const SPREAD_REFINING_UPGRADES: Readonly<
  Record<string, { productSlug: string; productLabel: string; inputPerBatch: number; outputPerBatch: number }>
> = {
  metal_ore: { productSlug: "metals", productLabel: "Refined Metals", inputPerBatch: 10, outputPerBatch: 4 },
  ice_ore: { productSlug: "volatiles", productLabel: "Volatiles & Ice", inputPerBatch: 20, outputPerBatch: 8 },
  carbon_ore: { productSlug: "carbon_feedstock", productLabel: "Carbon Feedstock", inputPerBatch: 5, outputPerBatch: 4 },
  metals: { productSlug: "structural_alloys", productLabel: "Structural Alloys", inputPerBatch: 5, outputPerBatch: 4 },
};

/**
 * Wave NY: Estimates inter-port transit time (IC days) and propellant burn (t) from live `sky.chart`
 * routes when available for the current origin, falling back to canonical corridor baselines.
 */
export function estimateCorridorTransitEconomics(
  buyPortId: string,
  sellPortId: string,
  currentOriginPortId?: string | null,
  skyChartRoutes?: readonly ChartRouteSupplyInput[] | null,
): CorridorTransitEstimate {
  const a = (buyPortId ?? "").trim().toLowerCase();
  const b = (sellPortId ?? "").trim().toLowerCase();
  if (!a || !b || a === b) return { days: 1, burnTonnes: 0 };

  const curOrigin = (currentOriginPortId ?? "").trim().toLowerCase();
  if (skyChartRoutes && skyChartRoutes.length > 0 && curOrigin && curOrigin === a) {
    const match = skyChartRoutes.find((r) => {
      const target = (r.venue || r.to || r.body || "").trim().toLowerCase();
      return target === b || target.includes(b);
    });
    const passage = match?.loaded ?? match?.empty ?? null;
    if (passage && passage.crew_days > 0) {
      return {
        days: Math.max(0.5, passage.crew_days),
        burnTonnes: Math.max(0, passage.burn_t),
      };
    }
  }

  const pairKey = a < b ? `${a}:${b}` : `${b}:${a}`;
  return BASELINE_CORRIDOR_TRANSITS[pairKey] ?? { days: 12.0, burnTonnes: 18 };
}

/**
 * Wave MA: Scans every commodity across all ports in the Daily Port Bulletin to identify the
 * highest-spread cross-port arbitrage corridors (lowest ask at Port A -> highest bid at Port B),
 * scaled to remaining ship hold capacity when a hull is active.
 */
export function computeBulletinSpreadMatrix(params: {
  marketBulletins: MarketBulletinSnapshot | null | undefined;
  goodsById?: ReadonlyMap<string, GoodItemDef>;
  stowage?: StowageSnapshot | null;
  hasActiveHull?: boolean;
  currentVenue?: string | null;
  searchQuery?: string;
  onlyFromCurrentPort?: boolean;
  skyChartRoutes?: readonly ChartRouteSupplyInput[] | null;
  sortBy?: "spread" | "net_per_day";
}): BulletinCommoditySpreadRow[] {
  const {
    marketBulletins,
    goodsById,
    stowage,
    hasActiveHull,
    currentVenue,
    searchQuery,
    onlyFromCurrentPort,
    skyChartRoutes,
    sortBy = "spread",
  } = params;
  if (!marketBulletins?.byGood) return [];

  const q = (searchQuery ?? "").trim().toLowerCase();
  const curVen = (currentVenue ?? "").trim().toLowerCase();
  const gMap = goodsById ?? new Map<string, GoodItemDef>();
  const visitedSlugs = new Set<string>();
  const results: BulletinCommoditySpreadRow[] = [];

  const lookupConsumableMinor = (slug: string, fallbackMinor: number, portId: string): number => {
    const qs = marketBulletins.byGood?.[slug];
    if (Array.isArray(qs)) {
      const local = qs.find((x) => (x.portId || x.venue || "").toLowerCase() === portId && x.bestAskMinor && x.bestAskMinor > 0);
      if (local?.bestAskMinor) return local.bestAskMinor;
      const any = qs.find((x) => x.bestAskMinor && x.bestAskMinor > 0);
      if (any?.bestAskMinor) return any.bestAskMinor;
    }
    const def = gMap.get(slug);
    return def && def.referencePriceCr > 0 ? Math.round(def.referencePriceCr * 100) : fallbackMinor;
  };

  const lookupBestBidAtPortOrAny = (slug: string, portId: string): number => {
    const qs = marketBulletins.byGood?.[slug];
    if (!Array.isArray(qs)) return 0;
    const atPort = qs.find((x) => (x.portId || x.venue || "").toLowerCase() === portId && x.bestBidMinor && x.bestBidMinor > 0);
    if (atPort?.bestBidMinor) return atPort.bestBidMinor;
    let best = 0;
    for (const x of qs) {
      if (x.bestBidMinor && x.bestBidMinor > best) best = x.bestBidMinor;
    }
    return best;
  };

  for (const [rawKey, quotes] of Object.entries(marketBulletins.byGood)) {
    if (!Array.isArray(quotes) || quotes.length < 2) continue;
    const slug = canonicalCargoGoodSlug(rawKey);
    if (!slug || slug === "propellant" || slug === "provisions") continue;
    if (visitedSlugs.has(slug)) continue;
    visitedSlugs.add(slug);

    const goodDef = gMap.get(rawKey) ?? gMap.get(slug) ?? gMap.get(`tacsim:${slug}`);
    const goodLabel = goodDef?.label || titleCaseGoodSlug(slug);

    let holdFit: number | null = null;
    if (stowage && hasActiveHull !== false) {
      const dummyRow: PortListingRow = {
        listingId: 0,
        side: "ask",
        goodId: goodDef?.id ?? slug,
        itemName: goodLabel,
        vendorName: "",
        venue: "",
        quantity: 999999,
        unit: goodDef?.ledgerUnit ?? "t",
        unitPriceMinor: 100,
        unitPriceText: "1.00cr",
        funded: true,
      };
      const fits = computeRemainingFitUnits(dummyRow, gMap, stowage);
      if (fits !== null) {
        holdFit = Math.max(0, fits);
      } else if (typeof stowage.cargoMaxKg === "number" && stowage.cargoMaxKg > 0) {
        holdFit = Math.floor(Math.max(0, stowage.cargoMaxKg - (stowage.cargoKg ?? 0)) / 1000);
      }
    }

    let best: BulletinCommoditySpreadRow | null = null;
    for (let b = 0; b < quotes.length; b++) {
      const buyQ = quotes[b];
      if (!buyQ || buyQ.bestAskMinor === null || buyQ.bestAskMinor <= 0 || buyQ.askQty <= 0) {
        continue;
      }
      const buyPortId = (buyQ.portId || buyQ.venue || "").trim().toLowerCase();
      if (!buyPortId) continue;
      const isBuyHere =
        Boolean(buyQ.isCurrentPort) ||
        (curVen.length > 0 &&
          (buyPortId === curVen || (buyQ.venue ?? "").trim().toLowerCase() === curVen));
      if (onlyFromCurrentPort && !isBuyHere) continue;

      const askMinor = buyQ.bestAskMinor;
      for (let s = 0; s < quotes.length; s++) {
        if (s === b) continue;
        const sellQ = quotes[s];
        if (!sellQ || sellQ.bestBidMinor === null || sellQ.bestBidMinor <= askMinor || sellQ.bidQty <= 0) {
          continue;
        }
        const sellPortId = (sellQ.portId || sellQ.venue || "").trim().toLowerCase();
        if (!sellPortId || sellPortId === buyPortId) continue;

        const bidMinor = sellQ.bestBidMinor;
        const unitSpreadMinor = bidMinor - askMinor;
        const bookDepthQty = Math.min(buyQ.askQty, sellQ.bidQty);
        const holdLoadQty = holdFit !== null ? Math.min(bookDepthQty, holdFit) : bookDepthQty;
        const estLoadProfitMinor = holdLoadQty > 0 ? unitSpreadMinor * holdLoadQty : 0;
        const roiPct = Math.round((unitSpreadMinor * 100) / askMinor);
        const transit = estimateCorridorTransitEconomics(buyPortId, sellPortId, curVen, skyChartRoutes);
        const fuelPriceMinor = lookupConsumableMinor("propellant", 4_000, buyPortId);
        const storesPriceMinor = lookupConsumableMinor("provisions", 1_000, buyPortId);
        const estTripCostMinor =
          Math.ceil(transit.burnTonnes) * fuelPriceMinor + Math.ceil(transit.days) * storesPriceMinor;
        const estNetLoadProfitMinor = estLoadProfitMinor - estTripCostMinor;
        const netProfitPerDayMinor = Math.round(estNetLoadProfitMinor / Math.max(0.5, transit.days));

        let refinedProductSlug: string | null = null;
        let refinedProductLabel: string | null = null;
        let refinedExtraPerInputMinor = 0;
        const upg = SPREAD_REFINING_UPGRADES[slug];
        if (upg) {
          const prodBid = lookupBestBidAtPortOrAny(upg.productSlug, sellPortId);
          if (prodBid > 0) {
            // Works conversion value per input tonne vs direct raw resale, before the works fee.
            const refinedGrossPerInput = Math.round((prodBid * upg.outputPerBatch) / upg.inputPerBatch);
            const delta = refinedGrossPerInput - bidMinor;
            if (delta > 0) {
              refinedProductSlug = upg.productSlug;
              refinedProductLabel = upg.productLabel;
              refinedExtraPerInputMinor = delta;
            }
          }
        }

        // By what the load earns: one high bid for a unit or two never hides the port that takes the rest.
        const better =
          !best ||
          estLoadProfitMinor > best.estLoadProfitMinor ||
          (estLoadProfitMinor === best.estLoadProfitMinor && unitSpreadMinor > best.unitSpreadMinor) ||
          (unitSpreadMinor === best.unitSpreadMinor &&
            estLoadProfitMinor === best.estLoadProfitMinor &&
            isBuyHere &&
            !best.isBuyAtCurrentPort);
        if (better) {
          best = {
            goodSlug: slug,
            goodLabel,
            buyPortId,
            buyPortName: buyQ.portName || buyPortId,
            buyAskMinor: askMinor,
            buyAskQty: buyQ.askQty,
            isBuyAtCurrentPort: isBuyHere,
            sellPortId,
            sellPortName: sellQ.portName || sellPortId,
            sellBidMinor: bidMinor,
            sellBidQty: sellQ.bidQty,
            unitSpreadMinor,
            roiPct,
            bookDepthQty,
            holdLoadQty,
            estLoadProfitMinor,
            routeDays: transit.days,
            estBurnTonnes: transit.burnTonnes,
            estTripCostMinor,
            estNetLoadProfitMinor,
            netProfitPerDayMinor,
            refinedProductSlug,
            refinedProductLabel,
            refinedExtraPerInputMinor,
          };
        }
      }
    }

    if (!best) continue;
    if (q.length > 0) {
      const hit =
        best.goodLabel.toLowerCase().includes(q) ||
        best.goodSlug.toLowerCase().includes(q) ||
        best.buyPortName.toLowerCase().includes(q) ||
        best.buyPortId.toLowerCase().includes(q) ||
        best.sellPortName.toLowerCase().includes(q) ||
        best.sellPortId.toLowerCase().includes(q);
      if (!hit) continue;
    }
    results.push(best);
  }

  results.sort((a, b) => {
    if (sortBy === "net_per_day") {
      const bNpd = b.netProfitPerDayMinor ?? b.estLoadProfitMinor;
      const aNpd = a.netProfitPerDayMinor ?? a.estLoadProfitMinor;
      if (bNpd !== aNpd) return bNpd - aNpd;
      const bNet = b.estNetLoadProfitMinor ?? b.estLoadProfitMinor;
      const aNet = a.estNetLoadProfitMinor ?? a.estLoadProfitMinor;
      if (bNet !== aNet) return bNet - aNet;
    }
    if (b.estLoadProfitMinor !== a.estLoadProfitMinor) {
      return b.estLoadProfitMinor - a.estLoadProfitMinor;
    }
    if (b.unitSpreadMinor !== a.unitSpreadMinor) {
      return b.unitSpreadMinor - a.unitSpreadMinor;
    }
    if (b.roiPct !== a.roiPct) return b.roiPct - a.roiPct;
    return a.goodLabel.localeCompare(b.goodLabel);
  });
  return results;
}

// ── Wave MB: Sailing Plan Fuel-Adjusted Trip Margin & Round-Trip Reserve ─────

export interface SailingTripEconomics {
  needFuelTonnes: number;
  needStoresDays: number;
  roundTripFuelTonnes: number;
  roundTripFuelReady: boolean;
  roundTripFuelDeficit: number;
  fuelBurnCostMinor: number;
  storesBurnCostMinor: number;
  totalBurnCostMinor: number;
  cargoNetPnl: DestinationCargoNetPnl | null;
  netTripProfitMinor: number;
}

function resolveBestConsumableAskUnitMinor(
  slug: string,
  asks: readonly PortListingRow[] | null | undefined,
  marketBulletins: MarketBulletinSnapshot | null | undefined,
  fallbackMinor: number,
): number {
  let best = 0;
  for (const row of asks ?? []) {
    if (!row || row.side !== "ask" || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
    const g = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
    if (g === slug && (best === 0 || row.unitPriceMinor < best)) {
      best = row.unitPriceMinor;
    }
  }
  if (best > 0) return best;

  const quotes = marketBulletins?.byGood?.[slug] ?? marketBulletins?.byGood?.[`tacsim:${slug}`];
  for (const q of quotes ?? []) {
    if (!q || q.bestAskMinor === null || q.bestAskMinor <= 0 || q.askQty <= 0) continue;
    if (best === 0 || q.bestAskMinor < best) {
      best = q.bestAskMinor;
    }
  }
  return best > 0 ? best : fallbackMinor;
}

/**
 * Wave MB: Evaluates fuel & provisions trip burn cost, round-trip fuel reserve check,
 * and burn-adjusted net trip profit for a planned passage to `destPort`.
 */
export function evaluateSailingTripEconomics(params: {
  destPort: string | null | undefined;
  needFuelTonnes: number;
  needStoresDays: number;
  stowage: StowageSnapshot | null | undefined;
  asks?: readonly PortListingRow[] | null;
  marketBulletins?: MarketBulletinSnapshot | null;
}): SailingTripEconomics {
  const safeFuel = Math.max(0, Math.ceil(params.needFuelTonnes || 0));
  const safeStores = Math.max(0, Math.ceil(params.needStoresDays || 0));
  const rtFuel = safeFuel * 2;
  const haveFuel = params.stowage
    ? Math.floor(Math.max(0, params.stowage.propellantKg ?? 0) / 1000)
    : 0;
  const fuelUnitMinor =
    safeFuel > 0
      ? resolveBestConsumableAskUnitMinor("propellant", params.asks, params.marketBulletins, 1200)
      : 0;
  const storesUnitMinor =
    safeStores > 0
      ? resolveBestConsumableAskUnitMinor("provisions", params.asks, params.marketBulletins, 1500)
      : 0;
  const fuelBurnCostMinor = safeFuel * fuelUnitMinor;
  const storesBurnCostMinor = safeStores * storesUnitMinor;
  const totalBurnCostMinor = fuelBurnCostMinor + storesBurnCostMinor;

  const cargoNetPnl = estimateDestinationCargoNetPnl(
    params.destPort,
    params.stowage,
    params.marketBulletins,
  );
  const baseReturn = cargoNetPnl
    ? cargoNetPnl.hasBasis
      ? cargoNetPnl.netPnlMinor
      : cargoNetPnl.payout.estGrossMinor
    : 0;

  return {
    needFuelTonnes: safeFuel,
    needStoresDays: safeStores,
    roundTripFuelTonnes: rtFuel,
    roundTripFuelReady: safeFuel <= 0 || haveFuel >= rtFuel,
    roundTripFuelDeficit: Math.max(0, rtFuel - haveFuel),
    fuelBurnCostMinor,
    storesBurnCostMinor,
    totalBurnCostMinor,
    cargoNetPnl,
    netTripProfitMinor: baseReturn - totalBurnCostMinor,
  };
}

// ── Wave ME: Port Works Refining Value-Add & Hold Input Readiness ────────────

export interface WorksRecipeMarginSummary {
  recipeId: string;
  inputValueMinor: number;
  outputValueMinor: number;
  valueAddMinor: number;
  hasOutputValuation: boolean;
  bestSellPortName: string;
  isLiveBulletin: boolean;
  inputsReadyInHold: boolean;
  hasPartialInputsInHold: boolean;
  holdProgressText: string | null;
  maxCraftableBatches: number;
  maxBatchValueAddMinor: number;
  maxBatchOutputValueMinor: number;
}

const WORKS_INPUT_REF_MINOR: Record<string, number> = {
  metal_ore: 7_000,
  carbon_ore: 6_000,
  ice_ore: 3_500,
  strategic_ore: 70_000,
  metals: 24_000,
  volatiles: 12_000,
  carbon_feedstock: 15_000,
  structural_alloys: 38_000,
  industrial_parts: 52_000,
  instrument_boards: 75_000,
};

const WORKS_OUTPUT_REF_SELL: Record<string, { minor: number; port: string }> = {
  metals: { minor: 28_000, port: "Stickney Yards" },
  carbon_feedstock: { minor: 18_000, port: "Stickney Yards" },
  volatiles: { minor: 15_000, port: "Stickney Yards" },
  structural_alloys: { minor: 45_000, port: "Ceres Freeport" },
  industrial_parts: { minor: 60_000, port: "Ceres Freeport" },
  instrument_boards: { minor: 85_000, port: "Ceres Freeport" },
};

/**
 * The prices for a works input, in the order that a buyer takes them: the asks here, then the other ports' best asks, and
 * past them, with no limit, the best bid in the bulletins or the reference price (53a B-041).
 */
function worksInputLevels(
  slug: string,
  trade: Pick<PortTradeSnapshot, "asks" | "marketBulletins"> | null | undefined,
): PricedUnits[] {
  const cheapestFirst = (a: PricedUnits, b: PricedUnits): number => a.unitMinor - b.unitMinor;
  const here = (trade?.asks ?? [])
    .filter((row) => row?.side === "ask" && row.quantity > 0 && row.unitPriceMinor > 0)
    .filter((row) => (canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName)) === slug)
    .map((row) => ({ unitMinor: row.unitPriceMinor, qty: row.quantity }))
    .sort(cheapestFirst);
  const quotes =
    trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`] ?? [];
  const posted = quotes
    .filter((q) => (q?.bestAskMinor ?? 0) > 0 && q.askQty > 0 && !(q.isCurrentPort && here.length > 0))
    .map((q) => ({ unitMinor: q.bestAskMinor!, qty: q.askQty }))
    .sort(cheapestFirst);
  const bestBid = Math.max(0, ...quotes.filter((q) => q && q.bidQty > 0).map((q) => q.bestBidMinor ?? 0));
  const rest = { unitMinor: bestBid || (WORKS_INPUT_REF_MINOR[slug] ?? 0), qty: Number.POSITIVE_INFINITY };
  return [...here, ...posted, rest];
}

function resolveWorksInputUnitMinor(
  slug: string,
  trade: Pick<PortTradeSnapshot, "asks" | "marketBulletins"> | null | undefined,
): number {
  return worksInputLevels(slug, trade)[0]!.unitMinor;
}

/** The bid that pays the most for `qty` units of `slug`: a port's in the bulletin, else one here. */
function resolveWorksOutputBestSell(
  slug: string,
  trade: Pick<PortTradeSnapshot, "bids" | "marketBulletins" | "venueId"> | null | undefined,
  qty: number,
): { minor: number; qty: number; portName: string; isLiveBulletin: boolean } | null {
  const quotes =
    trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
  const best = bestPaying(quotes ?? [], qty, quotedBid);
  if (best) {
    const { unitMinor, qty: bidQty } = quotedBid(best);
    return { minor: unitMinor, qty: bidQty, portName: best.portName || best.portId || best.venue, isLiveBulletin: true };
  }

  const localBids = (trade?.bids ?? []).filter(
    (row) =>
      row.side === "bid" && (canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName)) === slug,
  );
  const bestLocal = bestPaying(localBids, qty, (row) => ({ unitMinor: row.unitPriceMinor, qty: row.quantity }));
  if (bestLocal) {
    return {
      minor: bestLocal.unitPriceMinor,
      qty: bestLocal.quantity,
      portName: trade?.venueId ? titleCaseGoodSlug(trade.venueId) : "Local Port",
      isLiveBulletin: false,
    };
  }

  const ref = WORKS_OUTPUT_REF_SELL[slug];
  if (ref) {
    return { minor: ref.minor, qty: Number.POSITIVE_INFINITY, portName: ref.port, isLiveBulletin: false };
  }
  return null;
}
export const BULK_MATERIALS_ONLY = "bulk materials only, without the hull's parts and the yard fee";

/**
 * Wave ME: Evaluates Port Works recipe input market value, ship hold input readiness,
 * best cross-port output market value (preferring live Daily Bulletins), and refining value-add before the works fee.
 */
export function evaluateWorksRecipeMargin(
  recipe: { id: string; inputsSummary: string; outputSummary: string },
  trade: Pick<PortTradeSnapshot, "asks" | "bids" | "marketBulletins" | "venueId"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
): WorksRecipeMarginSummary | null {
  const parts = recipe.inputsSummary.split("+").map((s) => s.trim()).filter(Boolean);
  if (parts.length === 0) return null;

  const heldBySlug = new Map<string, number>();
  for (const line of stowage?.cargoLines ?? []) {
    if (!line || line.qty <= 0) continue;
    const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (!slug) continue;
    heldBySlug.set(slug, (heldBySlug.get(slug) ?? 0) + line.qty);
  }

  const inputs: Array<{ slug: string; qty: number }> = [];
  let allReady = Boolean(stowage);
  let anyInHold = false;
  let minBatches = Number.POSITIVE_INFINITY;
  let firstShortfall: string | null = null;

  for (const p of parts) {
    const m = p.match(/^(\d+)\s+([a-z0-9_]+)$/i);
    if (!m) continue;
    const qty = Number(m[1]);
    const slug = canonicalCargoGoodSlug(m[2]!) || m[2]!.toLowerCase();
    if (!Number.isFinite(qty) || qty <= 0 || !slug) continue;
    inputs.push({ slug, qty });
    const held = heldBySlug.get(slug) ?? 0;
    if (held > 0) anyInHold = true;
    const batchesForInput = Math.max(0, Math.floor(held / qty));
    if (batchesForInput < minBatches) minBatches = batchesForInput;
    if (held < qty) {
      allReady = false;
      if (held > 0 && !firstShortfall) {
        firstShortfall = `Hold ${held}/${qty} ${titleCaseGoodSlug(slug)}`;
      }
    }
  }
  if (inputs.length === 0) return null;
  const maxCraftableBatches =
    stowage && Number.isFinite(minBatches) ? Math.min(100, Math.max(0, Math.floor(minBatches))) : 0;
  const inputsFor = (batches: number): number =>
    inputs.reduce((sum, { slug, qty }) => sum + priceFromBook(worksInputLevels(slug, trade), qty * batches).totalMinor, 0);
  const inputValueMinor = inputsFor(1);

  let outputValueMinor = 0;
  let maxBatchOutputValueMinor = 0;
  let hasOutputValuation = false;
  let bestSellPortName = "";
  let isLiveBulletin = false;
  const outMatch = recipe.outputSummary.trim().match(/^(\d+)\s+([a-z0-9_]+)$/i);
  if (outMatch) {
    const outQty = Number(outMatch[1]);
    const outSlug = canonicalCargoGoodSlug(outMatch[2]!) || outMatch[2]!.toLowerCase();
    const outSell = outQty > 0 ? resolveWorksOutputBestSell(outSlug, trade, outQty) : null;
    if (outSell) {
      outputValueMinor = Math.min(outQty, outSell.qty) * outSell.minor;
      const maxOutQty = outQty * maxCraftableBatches;
      const maxSell = maxOutQty > 0 ? resolveWorksOutputBestSell(outSlug, trade, maxOutQty) : null;
      maxBatchOutputValueMinor = maxSell ? Math.min(maxOutQty, maxSell.qty) * maxSell.minor : 0;
      hasOutputValuation = true;
      bestSellPortName = outSell.portName;
      isLiveBulletin = outSell.isLiveBulletin;
    }
  }

  const valueAddMinor = hasOutputValuation ? outputValueMinor - inputValueMinor : 0;
  return {
    recipeId: recipe.id,
    inputValueMinor,
    outputValueMinor,
    valueAddMinor,
    hasOutputValuation,
    bestSellPortName,
    isLiveBulletin,
    inputsReadyInHold: allReady,
    hasPartialInputsInHold: anyInHold && !allReady,
    holdProgressText: allReady ? "Inputs Ready" : firstShortfall,
    maxCraftableBatches,
    maxBatchValueAddMinor: hasOutputValuation
      ? maxBatchOutputValueMinor - inputsFor(maxCraftableBatches)
      : 0,
    maxBatchOutputValueMinor,
  };
}

// ── Wave NV: Ore-to-Refined Multi-Stage Value Chain Comparator ───────────────

export interface OreRefiningChainStage {
  stageLabel: string;
  recipeId: string | null;
  goodSlug: string;
  yieldTonnes: number;
  valueMinor: number;
  upliftVsRawMinor: number;
  bestPortName: string;
  isLiveBulletin: boolean;
}

export interface OreRefiningChainSummary {
  oreSlug: string;
  oreLabel: string;
  batchOreTonnes: number;
  primaryRecipeId: string;
  heldOreTonnes: number;
  craftableBatches: number;
  rawBatchMinor: number;
  bestStage: OreRefiningChainStage;
  stages: OreRefiningChainStage[];
}

/**
 * Wave NV: Evaluates the 3 canonical raw-ore refining chains (`metal_ore -> metals -> structural_alloys`,
 * `ice_ore -> volatiles`, `carbon_ore -> carbon_feedstock`) against live port bids/bulletins and
 * current hold ore reserves so miners can compare raw ore sales vs multi-stage milling/smelting.
 */
export function evaluateOreRefiningChains(
  trade: Pick<PortTradeSnapshot, "asks" | "bids" | "marketBulletins" | "venueId"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
): OreRefiningChainSummary[] {
  const heldBySlug = new Map<string, number>();
  for (const line of stowage?.cargoLines ?? []) {
    if (!line || line.qty <= 0) continue;
    const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (!slug) continue;
    heldBySlug.set(slug, (heldBySlug.get(slug) ?? 0) + line.qty);
  }

  const sellOf = (
    slug: string,
    tonnes: number,
  ): { minor: number; qty: number; portName: string; isLiveBulletin: boolean } => {
    const live = resolveWorksOutputBestSell(slug, trade, tonnes);
    if (live) return live;
    return {
      minor: resolveWorksInputUnitMinor(slug, trade),
      qty: Number.POSITIVE_INFINITY,
      portName: "Corridor Ref",
      isLiveBulletin: false,
    };
  };

  const defs: Array<{
    oreSlug: string;
    oreLabel: string;
    batchOreTonnes: number;
    primaryRecipeId: string;
    downstream: Array<{ stageLabel: string; recipeId: string; goodSlug: string; yieldTonnes: number }>;
  }> = [
    {
      oreSlug: "metal_ore",
      oreLabel: "Metal Ore",
      batchOreTonnes: 10,
      primaryRecipeId: "metals",
      downstream: [
        { stageLabel: "Milled Metals", recipeId: "metals", goodSlug: "metals", yieldTonnes: 4 },
        { stageLabel: "Smelted Alloys", recipeId: "structural_alloys", goodSlug: "structural_alloys", yieldTonnes: 3.2 },
      ],
    },
    {
      oreSlug: "ice_ore",
      oreLabel: "Ice Ore",
      batchOreTonnes: 20,
      primaryRecipeId: "volatiles",
      downstream: [
        { stageLabel: "Milled Volatiles", recipeId: "volatiles", goodSlug: "volatiles", yieldTonnes: 8 },
      ],
    },
    {
      oreSlug: "carbon_ore",
      oreLabel: "Carbon Ore",
      batchOreTonnes: 5,
      primaryRecipeId: "carbon_feedstock",
      downstream: [
        { stageLabel: "Pressed Carbon", recipeId: "carbon_feedstock", goodSlug: "carbon_feedstock", yieldTonnes: 4 },
      ],
    },
  ];

  return defs.map((d) => {
    const rawQuote = sellOf(d.oreSlug, d.batchOreTonnes);
    const rawBatchMinor = Math.round(Math.min(d.batchOreTonnes, rawQuote.qty) * rawQuote.minor);
    const rawStage: OreRefiningChainStage = {
      stageLabel: "Raw Ore",
      recipeId: null,
      goodSlug: d.oreSlug,
      yieldTonnes: d.batchOreTonnes,
      valueMinor: rawBatchMinor,
      upliftVsRawMinor: 0,
      bestPortName: rawQuote.portName,
      isLiveBulletin: rawQuote.isLiveBulletin,
    };
    const stages: OreRefiningChainStage[] = [rawStage];
    let bestStage = rawStage;
    for (const step of d.downstream) {
      const q = sellOf(step.goodSlug, step.yieldTonnes);
      const val = Math.round(Math.min(step.yieldTonnes, q.qty) * q.minor);
      const st: OreRefiningChainStage = {
        stageLabel: step.stageLabel,
        recipeId: step.recipeId,
        goodSlug: step.goodSlug,
        yieldTonnes: step.yieldTonnes,
        valueMinor: val,
        upliftVsRawMinor: val - rawBatchMinor,
        bestPortName: q.portName,
        isLiveBulletin: q.isLiveBulletin,
      };
      stages.push(st);
      if (st.valueMinor > bestStage.valueMinor) bestStage = st;
    }
    const heldOreTonnes = heldBySlug.get(d.oreSlug) ?? 0;
    const craftableBatches = Math.min(99, Math.floor(heldOreTonnes / d.batchOreTonnes));
    return {
      oreSlug: d.oreSlug,
      oreLabel: d.oreLabel,
      batchOreTonnes: d.batchOreTonnes,
      primaryRecipeId: d.primaryRecipeId,
      heldOreTonnes,
      craftableBatches,
      rawBatchMinor,
      bestStage,
      stages,
    };
  });
}

// ── Wave MH: Port Locker Market Valuation & Storage Arrears Summary ──────────

export interface PortLockerLotValuation {
  good: string;
  goodSlug: string;
  unitBidMinor: number;
  estValueMinor: number;
  bestPortName: string;
}

export interface PortLockerValuationSummary {
  lotCount: number;
  totalTonnes: number;
  totalEstValueMinor: number;
  bestPortLabel: string | null;
  bestPortPayoutMinor: number;
  hasArrears: boolean;
  arrearsMinor: number;
  arrearsText: string;
  byGood: ReadonlyMap<string, PortLockerLotValuation>;
}

/**
 * Wave MH: Evaluates stowed Port Locker cargo lots against live Daily Port Bulletins (falling
 * back to local bids and corridor reference bids) to surface total locker market valuation,
 * per-lot resale hints, best sell port, and arrears urgency.
 */
export function evaluatePortLockerValuation(
  locker: PortLockerSnapshot | null | undefined,
  trade: Pick<PortTradeSnapshot, "bids" | "marketBulletins" | "venueId"> | null | undefined,
): PortLockerValuationSummary {
  const byGood = new Map<string, PortLockerLotValuation>();
  if (!locker) {
    return {
      lotCount: 0,
      totalTonnes: 0,
      totalEstValueMinor: 0,
      bestPortLabel: null,
      bestPortPayoutMinor: 0,
      hasArrears: false,
      arrearsMinor: 0,
      arrearsText: "0.00cr",
      byGood,
    };
  }

  let totalEstValueMinor = 0;
  let totalMassKg = 0;
  const portTotals = new Map<string, number>();

  for (const item of locker.items ?? []) {
    if (!item || item.qty <= 0) continue;
    // Review B-139: Sum actual mass (kg -> tonnes) rather than raw ledger unit counts.
    totalMassKg +=
      typeof item.massKg === "number" && Number.isFinite(item.massKg) && item.massKg > 0
        ? item.massKg
        : item.qty * (item.unitMassKg && item.unitMassKg > 0 ? item.unitMassKg : 1000);
    const slug = canonicalCargoGoodSlug(item.good) || canonicalCargoGoodSlug(item.label);
    if (!slug) continue;

    // Review B-80: Cap locker valuation by live bid quantity when available.
    let unitBidMinor = 0;
    let bestPortName = "";
    let bidQtyCap = 0;
    const liveQ = getBestBulletinBid(trade, slug, false, item.qty);
    if (liveQ && liveQ.bestBidMinor !== null && liveQ.bestBidMinor > 0 && liveQ.bidQty > 0) {
      unitBidMinor = liveQ.bestBidMinor;
      bestPortName = liveQ.portName || liveQ.portId || liveQ.venue;
      bidQtyCap = liveQ.bidQty;
    } else {
      let outSell = resolveWorksOutputBestSell(slug, trade, item.qty);
      if (!outSell) {
        const oreQ = resolveWashFamilyOreMarket(slug, trade ?? null, null, item.qty);
        if (oreQ && oreQ.bestBidMinor > 0) {
          outSell = {
            minor: oreQ.bestBidMinor,
            qty: oreQ.isLiveBulletin ? oreQ.bestBidQty : Number.POSITIVE_INFINITY,
            portName: oreQ.bestPortLabel,
            isLiveBulletin: oreQ.isLiveBulletin,
          };
        }
      }
      if (outSell && outSell.minor > 0) {
        unitBidMinor = outSell.minor;
        bestPortName = outSell.portName;
        bidQtyCap = outSell.qty;
      }
    }
    if (unitBidMinor <= 0) continue;

    const sellableQty = Math.min(item.qty, bidQtyCap);
    const estValueMinor = unitBidMinor * sellableQty;
    totalEstValueMinor += estValueMinor;
    if (bestPortName) {
      portTotals.set(bestPortName, (portTotals.get(bestPortName) ?? 0) + estValueMinor);
    }
    byGood.set(item.good, {
      good: item.good,
      goodSlug: slug,
      unitBidMinor,
      estValueMinor,
      bestPortName,
    });
  }
  const totalTonnes = totalMassKg > 0 ? Math.round(totalMassKg / 1000) : 0;

  let bestPortLabel: string | null = null;
  let bestPortPayoutMinor = 0;
  for (const [portName, minor] of portTotals.entries()) {
    if (minor > bestPortPayoutMinor) {
      bestPortPayoutMinor = minor;
      bestPortLabel = portName;
    }
  }

  let arrearsMinor = Math.max(0, Math.round(locker.arrearsMinor ?? 0));
  if (arrearsMinor <= 0 && locker.arrearsText) {
    const m = locker.arrearsText.replaceAll(",", "").match(/(\d+(?:\.\d+)?)/);
    if (m) {
      const parsed = Number(m[1]);
      if (Number.isFinite(parsed) && parsed > 0) arrearsMinor = Math.round(parsed * 100);
    }
  }

  return {
    lotCount: (locker.items ?? []).length,
    totalTonnes,
    totalEstValueMinor,
    bestPortLabel,
    bestPortPayoutMinor,
    hasArrears: arrearsMinor > 0,
    arrearsMinor,
    arrearsText: locker.arrearsText || "0.00cr",
    byGood,
  };
}

// ── Wave NE: Port Locker Bulk Staging & 7-Day Storage Rent Burn ──────────────

export interface PortLockerBulkPlan {
  dailyRentMinor: number;
  weeklyRentMinor: number;
  stowCommands: string[];
  stowLotCount: number;
  stowTonnes: number;
  loadCommands: string[];
  loadLotCount: number;
  loadTonnes: number;
}

export function planPortLockerBulkMoves(
  stowage: StowageSnapshot | null | undefined,
  locker: PortLockerSnapshot | null | undefined,
  holdItems: readonly CargoLine[],
  lockerItems: readonly CargoLine[],
): PortLockerBulkPlan {
  if (!locker || !locker.open) {
    return {
      dailyRentMinor: 0,
      weeklyRentMinor: 0,
      stowCommands: [],
      stowLotCount: 0,
      stowTonnes: 0,
      loadCommands: [],
      loadLotCount: 0,
      loadTonnes: 0,
    };
  }

  const dailyRentMinor =
    locker.rateMinor > 0
      ? locker.rateMinor
      : locker.massKg > 0
        ? Math.ceil(locker.massKg / 1000) * 100
        : 0;
  const weeklyRentMinor = dailyRentMinor * 7;

  const holdVaultId = stowage?.vaultId ?? null;
  const lockerVaultId = locker.vaultId ?? null;

  const stowCommands: string[] = [];
  let stowTonnes = 0;
  let remLkMassKg = locker.massLimitKg > 0 ? Math.max(0, locker.massLimitKg - locker.massKg) : Number.POSITIVE_INFINITY;
  let remLkVolL = locker.volumeLimitL > 0 ? Math.max(0, locker.volumeLimitL - locker.volumeL) : Number.POSITIVE_INFINITY;

  if (!stowage?.charterLocked && holdVaultId && lockerVaultId) {
    for (const item of holdItems) {
      const movableQty = item?.movableQty ?? 0;
      if (movableQty <= 0) continue;
      const unitMassKg = item.massKg > 0 ? Math.max(1, Math.floor(item.massKg / item.qty)) : 1000;
      const unitVolL = item.volumeL && item.volumeL > 0 ? Math.floor(item.volumeL / item.qty) : 0;
      const fitMass = Number.isFinite(remLkMassKg) ? Math.min(movableQty, Math.floor(remLkMassKg / unitMassKg)) : movableQty;
      const fitVol = Number.isFinite(remLkVolL) && unitVolL > 0 ? Math.min(movableQty, Math.floor(remLkVolL / unitVolL)) : movableQty;
      const fitQty = Math.max(0, Math.min(fitMass, fitVol));
      if (fitQty <= 0) continue;
      const cmd = formatVaultMoveCommand(holdVaultId, lockerVaultId, item.good, fitQty);
      if (!cmd) continue;
      stowCommands.push(cmd);
      if (Number.isFinite(remLkMassKg)) remLkMassKg = Math.max(0, remLkMassKg - unitMassKg * fitQty);
      if (Number.isFinite(remLkVolL) && unitVolL > 0) remLkVolL = Math.max(0, remLkVolL - unitVolL * fitQty);
      stowTonnes += Math.round((unitMassKg * fitQty) / 1000);
    }
  }

  const loadCommands: string[] = [];
  let loadTonnes = 0;
  let remHoldMassKg =
    stowage && stowage.cargoMaxKg > 0 ? Math.max(0, stowage.cargoMaxKg - stowage.cargoKg) : Number.POSITIVE_INFINITY;
  let remHoldVolL =
    stowage && stowage.cargoMaxL > 0 ? Math.max(0, stowage.cargoMaxL - stowage.cargoL) : Number.POSITIVE_INFINITY;

  if (holdVaultId && lockerVaultId) {
    for (const item of lockerItems) {
      const movableQty = item?.movableQty ?? 0;
      if (movableQty <= 0) continue;
      const unitMassKg = item.massKg > 0 ? Math.max(1, Math.floor(item.massKg / item.qty)) : 1000;
      const unitVolL = item.volumeL && item.volumeL > 0 ? Math.floor(item.volumeL / item.qty) : 0;
      const fitMass = Number.isFinite(remHoldMassKg) ? Math.min(movableQty, Math.floor(remHoldMassKg / unitMassKg)) : movableQty;
      const fitVol = Number.isFinite(remHoldVolL) && unitVolL > 0 ? Math.min(movableQty, Math.floor(remHoldVolL / unitVolL)) : movableQty;
      const fitQty = Math.max(0, Math.min(fitMass, fitVol));
      if (fitQty <= 0) continue;
      const cmd = formatVaultMoveCommand(lockerVaultId, holdVaultId, item.good, fitQty);
      if (!cmd) continue;
      loadCommands.push(cmd);
      if (Number.isFinite(remHoldMassKg)) remHoldMassKg = Math.max(0, remHoldMassKg - unitMassKg * fitQty);
      if (Number.isFinite(remHoldVolL) && unitVolL > 0) remHoldVolL = Math.max(0, remHoldVolL - unitVolL * fitQty);
      loadTonnes += Math.round((unitMassKg * fitQty) / 1000);
    }
  }

  return {
    dailyRentMinor,
    weeklyRentMinor,
    stowCommands,
    stowLotCount: stowCommands.length,
    stowTonnes,
    loadCommands,
    loadLotCount: loadCommands.length,
    loadTonnes,
  };
}

// ── Wave MJ: Personal Market Order Posting Pricing Assistant ─────────────────

export interface PersonalPostPricingHint {
  goodSlug: string;
  bestAskMinor: number;
  bestBidMinor: number;
  undercutAskCr: number;
  matchAskCr: number;
  matchBidCr: number;
  holdQty: number;
  estHoldProceedsMinor: number;
  competitivenessKind: "instant" | "competitive" | "matched" | "high" | "neutral";
  competitivenessText: string | null;
}

/**
 * Wave MJ: Evaluates a personal `+market/post` draft price against the local port book
 * (falling back to current-port Daily Port Bulletin quotes), computing 1-click Undercut/Match
 * presets, competitiveness status, and estimated hold proceeds.
 */
export function evaluatePersonalPostPricing(
  targetRef: string | null | undefined,
  draftPriceCr: number,
  trade: Pick<PortTradeSnapshot, "asks" | "bids" | "marketBulletins" | "venueId"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
): PersonalPostPricingHint | null {
  if (!targetRef) return null;
  const slug = canonicalCargoGoodSlug(targetRef);
  if (!slug) return null;

  let bestAskMinor = 0;
  let bestBidMinor = 0;
  for (const row of trade?.asks ?? []) {
    if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
    const g = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
    if (g === slug && (bestAskMinor === 0 || row.unitPriceMinor < bestAskMinor)) {
      bestAskMinor = row.unitPriceMinor;
    }
  }
  for (const row of trade?.bids ?? []) {
    if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
    const g = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
    if (g === slug && row.unitPriceMinor > bestBidMinor) {
      bestBidMinor = row.unitPriceMinor;
    }
  }

  if (bestAskMinor === 0 || bestBidMinor === 0) {
    const quotes =
      trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
    const curVen = (trade?.venueId ?? "").trim().toLowerCase();
    for (const q of quotes ?? []) {
      const isHere =
        Boolean(q.isCurrentPort) ||
        (curVen.length > 0 &&
          ((q.portId ?? "").trim().toLowerCase() === curVen ||
            (q.venue ?? "").trim().toLowerCase() === curVen));
      if (!isHere) continue;
      if (bestAskMinor === 0 && q.bestAskMinor !== null && q.bestAskMinor > 0 && q.askQty > 0) {
        bestAskMinor = q.bestAskMinor;
      }
      if (bestBidMinor === 0 && q.bestBidMinor !== null && q.bestBidMinor > 0 && q.bidQty > 0) {
        bestBidMinor = q.bestBidMinor;
      }
    }
  }

  let holdQty = 0;
  for (const line of stowage?.cargoLines ?? []) {
    if (!line || line.qty <= 0) continue;
    const g = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (g === slug) holdQty += line.qty;
  }

  if (bestAskMinor === 0 && bestBidMinor === 0 && holdQty <= 0) return null;

  const matchAskCr = bestAskMinor > 0 ? Math.max(1, Math.round(bestAskMinor / 100)) : 0;
  let undercutAskCr = 0;
  if (bestAskMinor > 0) {
    const raw99 = Math.floor((bestAskMinor * 0.99) / 100);
    undercutAskCr = Math.max(1, matchAskCr > 1 ? Math.min(matchAskCr - 1, raw99) : 1);
  }
  const matchBidCr = bestBidMinor > 0 ? Math.max(1, Math.round(bestBidMinor / 100)) : 0;

  const draftMinor = Number.isFinite(draftPriceCr) && draftPriceCr > 0 ? Math.round(draftPriceCr * 100) : 0;
  let competitivenessKind: PersonalPostPricingHint["competitivenessKind"] = "neutral";
  let competitivenessText: string | null = null;
  if (draftMinor > 0) {
    if (bestBidMinor > 0 && draftMinor <= bestBidMinor) {
      // Review B-79: `+market/post` only lists the lot and charges a 1% listing fee — it never auto-fills bids.
      competitivenessKind = "instant";
      competitivenessText = "At/below best bid — sell into bid to avoid 1% listing fee";
    } else if (bestAskMinor > 0 && draftMinor < bestAskMinor) {
      const pct = Math.max(1, Math.round(((bestAskMinor - draftMinor) * 100) / bestAskMinor));
      competitivenessKind = "competitive";
      competitivenessText = `Undercuts best ask (-${pct}%)`;
    } else if (bestAskMinor > 0 && draftMinor === bestAskMinor) {
      competitivenessKind = "matched";
      competitivenessText = "Matches best ask";
    } else if (bestAskMinor > 0 && draftMinor > bestAskMinor) {
      const pct = Math.max(1, Math.round(((draftMinor - bestAskMinor) * 100) / bestAskMinor));
      competitivenessKind = "high";
      competitivenessText = `Above best ask (+${pct}%)`;
    }
  }

  // Review B-79: Show personal post hold proceeds net of 1% listing fee + 3% operator cut + 1% sink levy.
  const estGrossMinor = holdQty > 0 && draftMinor > 0 ? draftMinor * holdQty : 0;
  const estListingFeeMinor = personalListingFeeMinor(estGrossMinor);
  const postSaleNet = computeSaleNetProceeds({
    unitPriceMinor: draftMinor,
    quantity: holdQty,
    referenceMinor: resolveGoodReferencePriceMinor(slug, stowage, null, draftMinor),
    charterLocked: Boolean(stowage?.charterLocked),
    isPersonal: true,
  });
  const estHoldProceedsMinor =
    estGrossMinor > 0 ? Math.max(0, postSaleNet.netProceedsMinor - estListingFeeMinor) : 0;

  return {
    goodSlug: slug,
    bestAskMinor,
    bestBidMinor,
    undercutAskCr,
    matchAskCr,
    matchBidCr,
    holdQty,
    estHoldProceedsMinor,
    competitivenessKind,
    competitivenessText,
  };
}

// ── Wave MK: Co-op Charter Buyout Liquidation & Corridor Run Forecast ────────

export interface CoopBuyoutForecast {
  shortfallMinor: number;
  layPct: number;
  keepRatePct: number;
  holdLiquidationGrossMinor: number;
  effectiveHoldNetMinor: number;
  holdBestPortId: string | null;
  holdBestPortLabel: string | null;
  holdClosesBuyout: boolean;
  surplusAfterHoldMinor: number;
  remainingAfterHoldMinor: number;
  lockerLiquidationMinor: number;
  topRunLabel: string | null;
  netKeeperPerRunMinor: number;
  estimatedRunsRemaining: number;
  summaryText: string;
}

/**
 * Wave MK: Projects Co-op charter buyout completion using ship hold liquidation value,
 * Port Locker value, and lay-adjusted runs on the top Daily Port Bulletin spread corridor.
 */
export function evaluateCoopBuyoutForecast(
  statement: {
    hasStatement?: boolean;
    charterStatus?: string | null;
    shortfallMinor?: number | null;
    sharePermille?: number | null;
  } | null | undefined,
  trade: Pick<PortTradeSnapshot, "stowage" | "locker" | "bids" | "marketBulletins" | "venueId" | "hullId"> | null | undefined,
  goodsById?: ReadonlyMap<string, GoodItemDef>,
): CoopBuyoutForecast | null {
  if (!statement?.hasStatement || statement.charterStatus !== "in_force") return null;
  const shortfallMinor = Math.max(0, Math.round(statement.shortfallMinor ?? 0));
  if (shortfallMinor <= 0) return null;

  const layPermille = Math.max(0, Math.min(900, Math.round(statement.sharePermille ?? 0)));
  const layPct = Math.round(layPermille / 10);
  const keepRatePct = 100 - layPct;

  let holdGross = 0;
  let holdNet = 0;
  let holdBestPortId: string | null = null;
  let holdBestPortLabel: string | null = null;
  const bestHold = trade?.stowage
    ? estimateBestDestinationCargoPayout(trade.stowage, trade.marketBulletins)
    : null;
  if (bestHold && bestHold.payout.estGrossMinor > 0 && trade?.stowage) {
    holdGross = bestHold.payout.estGrossMinor;
    holdBestPortId = bestHold.portId;
    holdBestPortLabel = bestHold.payout.destLabel;
    // Review B-83: Compute Co-op share strictly from price above reference (`crates/tacsim/src/port/proceeds.rs:92-109`):
    // `basis = max(0, price - reference) * qty`, `share = floor(basis * layPermille / 1000)`.
    const heldBySlug = new Map<string, number>();
    for (const line of trade.stowage.cargoLines ?? []) {
      const qty = Math.floor(line.qty);
      if (!Number.isFinite(qty) || qty <= 0) continue;
      const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
      if (!slug || slug === "propellant" || slug === "provisions") continue;
      heldBySlug.set(slug, (heldBySlug.get(slug) ?? 0) + qty);
    }
    let totalLayCut = 0;
    for (const [slug, qty] of heldBySlug.entries()) {
      const bMatch = findBulletinBidForPort(trade.marketBulletins, bestHold.portId, slug);
      const unitBid = bMatch?.bidMinor ?? 0;
      const sellQty = bMatch && bMatch.bidQty > 0 ? Math.min(qty, bMatch.bidQty) : qty;
      if (unitBid <= 0 || sellQty <= 0) continue;
      const refMinor = resolveGoodReferencePriceMinor(slug, trade.stowage, goodsById, unitBid);
      const share = computeSaleNetProceeds({
        unitPriceMinor: unitBid,
        quantity: sellQty,
        referenceMinor: refMinor,
        coopSharePermille: layPermille,
      }).coopShareMinor;
      totalLayCut += share;
    }
    holdNet = Math.max(0, holdGross - totalLayCut);
  }

  const lockerVal = evaluatePortLockerValuation(trade?.locker, trade);
  const lockerMinor = lockerVal.totalEstValueMinor;

  const holdClosesBuyout = holdNet >= shortfallMinor;
  const surplusAfterHoldMinor = holdClosesBuyout ? holdNet - shortfallMinor : 0;
  const remainingAfterHoldMinor = holdClosesBuyout ? 0 : shortfallMinor - holdNet;

  let topRunLabel: string | null = null;
  let netKeeperPerRunMinor = 0;
  let estimatedRunsRemaining = 0;
  if (remainingAfterHoldMinor > 0 && trade?.marketBulletins) {
    const spreads = computeBulletinSpreadMatrix({
      marketBulletins: trade.marketBulletins,
      goodsById,
      stowage: trade.stowage,
      hasActiveHull: Boolean(trade.hullId),
      currentVenue: trade.venueId,
    });
    const top = spreads.find((s) => s.estLoadProfitMinor > 0);
    if (top) {
      const topRefMinor = resolveGoodReferencePriceMinor(top.goodSlug, trade.stowage, goodsById, top.sellBidMinor);
      const runLayCut = computeSaleNetProceeds({
        unitPriceMinor: top.sellBidMinor,
        quantity: top.holdLoadQty,
        referenceMinor: topRefMinor,
        coopSharePermille: layPermille,
      }).coopShareMinor;
      netKeeperPerRunMinor = Math.max(100, top.estLoadProfitMinor - runLayCut);
      estimatedRunsRemaining = Math.max(1, Math.ceil(remainingAfterHoldMinor / netKeeperPerRunMinor));
      topRunLabel = `${top.goodLabel} (${top.buyPortName} → ${top.sellPortName})`;
    }
  }

  if (holdNet <= 0 && lockerMinor <= 0 && estimatedRunsRemaining <= 0) return null;

  let summaryText: string;
  if (holdClosesBuyout) {
    const netCr = Math.round(holdNet / 100);
    const surCr = Math.round(surplusAfterHoldMinor / 100);
    summaryText = `Hold cargo closes buyout! Selling at ${holdBestPortLabel} (~${netCr}cr net after ${layPct}% lay) leaves +${surCr}cr surplus`;
  } else if (holdNet > 0 && estimatedRunsRemaining > 0) {
    const netCr = Math.round(holdNet / 100);
    const remCr = Math.round(remainingAfterHoldMinor / 100);
    const runCr = Math.round(netKeeperPerRunMinor / 100);
    const runWord = estimatedRunsRemaining === 1 ? "run" : "runs";
    summaryText = `After hold (~${netCr}cr net @ ${holdBestPortLabel}): ${remCr}cr left · ~${estimatedRunsRemaining} ${runWord} on ${topRunLabel} (~${runCr}cr/run net)`;
  } else if (estimatedRunsRemaining > 0) {
    const runCr = Math.round(netKeeperPerRunMinor / 100);
    const runWord = estimatedRunsRemaining === 1 ? "run" : "runs";
    summaryText = `~${estimatedRunsRemaining} ${runWord} to buyout on ${topRunLabel} (~${runCr}cr/run net after ${layPct}% lay)`;
  } else if (holdNet > 0) {
    const netCr = Math.round(holdNet / 100);
    const remCr = Math.round(remainingAfterHoldMinor / 100);
    summaryText = `Selling hold at ${holdBestPortLabel} (~${netCr}cr net) leaves ${remCr}cr to buyout`;
  } else {
    const lkCr = Math.round(lockerMinor / 100);
    summaryText = `Port locker holds ~${lkCr}cr toward your buyout`;
  }

  return {
    shortfallMinor,
    layPct,
    keepRatePct,
    holdLiquidationGrossMinor: holdGross,
    effectiveHoldNetMinor: holdNet,
    holdBestPortId,
    holdBestPortLabel,
    holdClosesBuyout,
    surplusAfterHoldMinor,
    remainingAfterHoldMinor,
    lockerLiquidationMinor: lockerMinor,
    topRunLabel,
    netKeeperPerRunMinor,
    estimatedRunsRemaining,
    summaryText,
  };
}

// ── Wave ML: Filed Sailing Plan Multi-Leg P/L Forecast ───────────────────────

export interface SailingPlanPnlSummary {
  remainingLegs: number;
  buyLegs: number;
  sellLegs: number;
  departLegs: number;
  estBuyOutlayMinor: number;
  estSellRevenueMinor: number;
  estNetMarginMinor: number;
  summaryText: string;
}

// Review B-65: Match real server order rows (`crates/tacsim/src/port/orders.rs:910-965`):
//   `buy metal concentrate, 20 t, not over 200 cr/t`
//   `buy yard fittings, crated, 10 t`
//   `sell Metals, all, not under 250 cr/t`
//   `depart for Stickney Yards now`
//   `depart for Aitken Highport at 14:30 UTC tomorrow, via Kirkwood Depot`
// while preserving compatibility with compact shorthand rows (`buy 20 metals`, `depart stickney`).
const ORDER_BUY_SELL_COMMA_RE =
  /^\s*(buy|sell)\s+(.+?),\s*(all|fill|\d+(?:\s+[a-z][a-z0-9_-]*)?)(?:\s*,|\s*\(|$)/i;
const ORDER_BUY_SELL_QTY_FIRST_RE = /^\s*(buy|sell)\s+(\d+|all|fill)\s+([a-z0-9_:]+)/i;
const ORDER_BUY_SELL_GOOD_FIRST_RE = /^\s*(buy|sell)\s+([a-z0-9_:]+)\s+(\d+|all|fill)/i;
const ORDER_DEPART_PORT_RE =
  /^\s*depart\s+(?:for\s+)?(.+?)(?:\s+(?:now|at\s+\d{2}:\d{2}\s+UTC|daily\s+at\s+\d{2}:\d{2}\s+UTC)\b|,|$)/i;

/** How many units `budgetMinor` pays for, from `levels`, cheapest first. */
export function unitsWithinBudget(levels: readonly PricedUnits[], budgetMinor: number): number {
  let leftMinor = budgetMinor;
  let units = 0;
  for (const level of levels) {
    const take = Math.min(Math.max(0, level.qty), Math.max(0, Math.floor(leftMinor / level.unitMinor)));
    units += take;
    leftMinor -= take * level.unitMinor;
  }
  return units;
}

function resolveOrderPortAsk(
  portId: string,
  slug: string,
  trade: Pick<PortTradeSnapshot, "asks" | "marketBulletins"> | null | undefined,
): PricedUnits {
  const canon = resolveCanonicalVenuePortId(portId);
  if (canon) {
    const quotes =
      trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
    for (const q of quotes ?? []) {
      if (!q || q.bestAskMinor === null || q.bestAskMinor <= 0 || q.askQty <= 0) continue;
      const qp = resolveCanonicalVenuePortId(q.portId || q.venue || q.portName || "");
      if (qp === canon) return { unitMinor: q.bestAskMinor, qty: q.askQty };
    }
  }
  return { unitMinor: resolveWorksInputUnitMinor(slug, trade), qty: Number.POSITIVE_INFINITY };
}

function resolveOrderPortBid(
  portId: string,
  slug: string,
  trade: Pick<PortTradeSnapshot, "bids" | "marketBulletins" | "venueId"> | null | undefined,
  qty: number,
): PricedUnits {
  const canon = resolveCanonicalVenuePortId(portId);
  if (canon) {
    const quotes =
      trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
    for (const q of quotes ?? []) {
      if (!q || q.bestBidMinor === null || q.bestBidMinor <= 0 || q.bidQty <= 0) continue;
      const qp = resolveCanonicalVenuePortId(q.portId || q.venue || q.portName || "");
      if (qp === canon) return { unitMinor: q.bestBidMinor, qty: q.bidQty };
    }
  }
  const sell = resolveWorksOutputBestSell(slug, trade, qty);
  return { unitMinor: sell?.minor ?? 0, qty: sell?.qty ?? 0 };
}

/**
 * Review B-64: Returns true when a good can be traded by `+ship/order` standing orders.
 * Server refuses `GoodClass::Part` and `GoodClass::Kit` (`crates/tacsim/src/port/orders.rs:1256-1263`).
 */
export function isOrderableTradeGood(
  goodSlug: string | null | undefined,
  goodDef?: Pick<GoodItemDef, "goodClass"> | null,
): boolean {
  const g = (goodSlug ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
  if (!g) return false;
  const cls = (goodDef?.goodClass ?? "").trim().toLowerCase();
  if (cls === "part" || cls === "kit") return false;
  if (
    g.startsWith("tacsim.part.") ||
    g.startsWith("part.") ||
    g.startsWith("tacsim.hull_kit.") ||
    g.startsWith("hull_kit.")
  ) {
    return false;
  }
  return true;
}

/**
 * Review B-64: Resolves the canonical port where the ship will end up after executing all
 * non-terminal legs in the currently filed `+ship/orders` plan (falling back to current port).
 */
export function resolveSailingPlanTerminalPortId(
  orders: ReadonlyArray<{ summary: string; portLabel?: string | null; isTerminal?: boolean }> | null | undefined,
  currentPort: string | null | undefined,
): string {
  let port = resolveCanonicalVenuePortId(currentPort || "");
  for (const leg of orders ?? []) {
    if (!leg || leg.isTerminal || !leg.summary) continue;
    const dm = ORDER_DEPART_PORT_RE.exec(leg.summary);
    if (dm && dm[1]) {
      const next = resolveCanonicalVenuePortId(dm[1]);
      if (next) port = next;
    }
  }
  return port;
}

/**
 * Wave ML / Review B-65: Simulates remaining non-terminal legs in a filed `+ship/orders` plan
 * across ports (tracking `depart for <Port> now` transitions and real server `buy/sell <label>, <qty> <unit>`
 * rows) and estimates buy outlay, sell revenue, and net automated loop margin.
 */
export function evaluateSailingPlanPnl(
  orders: ReadonlyArray<{ summary: string; portLabel?: string | null; isTerminal?: boolean }> | null | undefined,
  trade: Pick<PortTradeSnapshot, "asks" | "bids" | "marketBulletins" | "venueId" | "hullPort"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
): SailingPlanPnlSummary | null {
  if (!orders || orders.length === 0) return null;

  let simPort = resolveCanonicalVenuePortId(trade?.venueId || trade?.hullPort || "");
  // One hold through the whole plan: a buy adds to it and a sale takes from it (53a B-333).
  const aboard = new Map<string, number>();
  for (const line of stowage?.cargoLines ?? []) {
    if (!line || line.qty <= 0) continue;
    const g = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (g) aboard.set(g, (aboard.get(g) ?? 0) + line.qty);
  }

  let remainingLegs = 0;
  let buyLegs = 0;
  let sellLegs = 0;
  let departLegs = 0;
  let estBuyOutlayMinor = 0;
  let estSellRevenueMinor = 0;

  for (const leg of orders) {
    if (!leg || leg.isTerminal || !leg.summary) continue;
    remainingLegs++;

    if (leg.portLabel && leg.portLabel.trim()) {
      simPort = resolveCanonicalVenuePortId(leg.portLabel);
    }

    const dm = ORDER_DEPART_PORT_RE.exec(leg.summary);
    if (dm && dm[1]) {
      departLegs++;
      simPort = resolveCanonicalVenuePortId(dm[1]);
      continue;
    }

    let action = "";
    let goodTok = "";
    let qtyTok = "";
    const mc = ORDER_BUY_SELL_COMMA_RE.exec(leg.summary);
    if (mc && mc[1] && mc[2] && mc[3]) {
      action = mc[1].toLowerCase();
      goodTok = mc[2].trim();
      const rawAmt = mc[3].trim().toLowerCase();
      const numMatch = /^(\d+)/.exec(rawAmt);
      qtyTok = numMatch ? numMatch[1]! : rawAmt;
    } else {
      const m1 = ORDER_BUY_SELL_QTY_FIRST_RE.exec(leg.summary);
      if (m1 && m1[1] && m1[2] && m1[3]) {
        action = m1[1].toLowerCase();
        qtyTok = m1[2].toLowerCase();
        goodTok = m1[3];
      } else {
        const m2 = ORDER_BUY_SELL_GOOD_FIRST_RE.exec(leg.summary);
        if (m2 && m2[1] && m2[2] && m2[3]) {
          action = m2[1].toLowerCase();
          goodTok = m2[2];
          qtyTok = m2[3].toLowerCase();
        }
      }
    }
    if (!action) continue;

    const slug = canonicalCargoGoodSlug(goodTok);
    if (!slug || slug === "propellant" || slug === "provisions") continue;

    const aboardQty = aboard.get(slug) ?? 0;
    let qty = 0;
    if (/^\d+$/.test(qtyTok)) {
      qty = Number(qtyTok);
    } else if (qtyTok === "all") {
      qty = aboardQty;
    }
    if (!Number.isFinite(qty) || qty <= 0) continue;

    if (action === "buy") {
      const ask = resolveOrderPortAsk(simPort, slug, trade);
      if (ask.unitMinor > 0) {
        buyLegs++;
        const boughtQty = Math.min(qty, ask.qty);
        estBuyOutlayMinor += ask.unitMinor * boughtQty;
        aboard.set(slug, aboardQty + boughtQty);
      }
    } else if (action === "sell") {
      const bid = resolveOrderPortBid(simPort, slug, trade, qty);
      if (bid.unitMinor > 0) {
        sellLegs++;
        const soldQty = Math.min(qty, aboardQty, bid.qty);
        estSellRevenueMinor += bid.unitMinor * soldQty;
        aboard.set(slug, aboardQty - soldQty);
      }
    }
  }

  if (buyLegs === 0 && sellLegs === 0) return null;
  const estNetMarginMinor = estSellRevenueMinor - estBuyOutlayMinor;
  const legWord = remainingLegs === 1 ? "leg" : "legs";
  let summaryText: string;
  if (buyLegs > 0 && sellLegs > 0) {
    const sign = estNetMarginMinor >= 0 ? "+" : "-";
    summaryText = `Plan Forecast: Buy ~${Math.round(estBuyOutlayMinor / 100)}cr → Sell ~${Math.round(estSellRevenueMinor / 100)}cr (Est. ${sign}${Math.round(Math.abs(estNetMarginMinor) / 100)}cr net across ${remainingLegs} ${legWord})`;
  } else if (sellLegs > 0) {
    summaryText = `Plan Forecast: Est. Sell Revenue ~${Math.round(estSellRevenueMinor / 100)}cr (${remainingLegs} ${legWord})`;
  } else {
    summaryText = `Plan Forecast: Est. Buy Outlay ~${Math.round(estBuyOutlayMinor / 100)}cr (${remainingLegs} ${legWord})`;
  }

  return {
    remainingLegs,
    buyLegs,
    sellLegs,
    departLegs,
    estBuyOutlayMinor,
    estSellRevenueMinor,
    estNetMarginMinor,
    summaryText,
  };
}

// ── Wave MO: Exchange Multi-Lot Bulk Hold Liquidation & Hold-Back Alert ──────

export interface ExchangeHoldLiquidationSummary {
  offers: SellableCargoOffer[];
  totalLotCount: number;
  totalSellTonnes: number;
  totalGrossMinor: number;
  hasCostBasis: boolean;
  /** Some of the cargo has an unknown cost, so `estRealizedNetPnlMinor` leaves it out. */
  hasUnknownCost: boolean;
  totalCostBasisMinor: number;
  estRealizedNetPnlMinor: number;
  holdBackCount: number;
  topHoldBackItemLabel: string;
  topHoldBackPortLabel: string;
  topHoldBackExtraMinor: number;
}

/**
 * Wave MO: Evaluates all locally sellable cargo lots together — computing total bulk liquidation
 * revenue, realized net P/L against paid cost basis (treating mined ore as zero cost), and flagging
 * any lot where another port's live Daily Bulletin bid pays at least 15% more (Hold-Back Alert).
 */
export function evaluateExchangeHoldLiquidation(
  offers: readonly SellableCargoOffer[],
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
): ExchangeHoldLiquidationSummary | null {
  if (!offers || offers.length === 0) return null;

  const costBySlug = new Map<string, { costedQty: number; totalCostMinor: number }>();
  for (const line of stowage?.cargoLines ?? []) {
    const qty = Math.floor(line.qty);
    if (!Number.isFinite(qty) || qty <= 0) continue;
    const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (!slug || slug === "propellant" || slug === "provisions") continue;
    const unitCostMinor = cargoLineUnitCostMinor(line);
    if (unitCostMinor === null) continue;
    const lotCost = unitCostMinor === 0 ? 0 : (line.totalCostMinor ?? Math.round(unitCostMinor * qty));
    const prev = costBySlug.get(slug);
    costBySlug.set(slug, {
      costedQty: (prev?.costedQty ?? 0) + qty,
      totalCostMinor: (prev?.totalCostMinor ?? 0) + lotCost,
    });
  }

  let totalGrossMinor = 0;
  let totalSellTonnes = 0;
  let hasCostBasis = false;
  let hasUnknownCost = false;
  let costedGrossMinor = 0;
  let totalCostBasisMinor = 0;
  let holdBackCount = 0;
  let topHoldBackItemLabel = "";
  let topHoldBackPortLabel = "";
  let topHoldBackExtraMinor = 0;

  for (const o of offers) {
    totalGrossMinor += o.grossMinor;
    totalSellTonnes += o.sellQty;
    const slug = canonicalCargoGoodSlug(o.bid.goodId) || canonicalCargoGoodSlug(o.bid.itemName);
    if (!slug) continue;
    const cb = costBySlug.get(slug);
    if ((cb?.costedQty ?? 0) < o.sellQty) hasUnknownCost = true;
    if (cb && cb.costedQty > 0) {
      hasCostBasis = true;
      const matchedQty = Math.min(o.sellQty, cb.costedQty);
      const unitCost = Math.round(cb.totalCostMinor / cb.costedQty);
      costedGrossMinor += matchedQty * o.bid.unitPriceMinor;
      totalCostBasisMinor += matchedQty * unitCost;
    }
    if (o.bid.unitPriceMinor > 0) {
      const otherBid = getBestBulletinBid(trade, slug, true, o.sellQty);
      if (
        otherBid &&
        typeof otherBid.bestBidMinor === "number" &&
        otherBid.bestBidMinor * 100 >= o.bid.unitPriceMinor * 115
      ) {
        holdBackCount++;
        const extraMinor =
          (otherBid.bestBidMinor - o.bid.unitPriceMinor) * Math.min(o.sellQty, otherBid.bidQty);
        if (extraMinor > topHoldBackExtraMinor) {
          topHoldBackExtraMinor = extraMinor;
          topHoldBackItemLabel = o.bid.itemName || o.bid.goodId;
          topHoldBackPortLabel = otherBid.portName || otherBid.portId || otherBid.venue;
        }
      }
    }
  }

  return {
    offers: [...offers],
    totalLotCount: offers.length,
    totalSellTonnes,
    totalGrossMinor,
    hasCostBasis,
    hasUnknownCost,
    totalCostBasisMinor,
    estRealizedNetPnlMinor: hasCostBasis ? costedGrossMinor - totalCostBasisMinor : 0,
    holdBackCount,
    topHoldBackItemLabel,
    topHoldBackPortLabel,
    topHoldBackExtraMinor,
  };
}

// ── Wave MP: Multi-Port Bulletin Two-Leg Round-Trip Trade Loop Finder ────────

export interface BulletinRoundTripLoop {
  portAId: string;
  portAName: string;
  portBId: string;
  portBName: string;
  startsAtCurrentPort: boolean;
  outGoodSlug: string;
  outGoodLabel: string;
  outQty: number;
  outBuyAskMinor: number;
  outSellBidMinor: number;
  outProfitMinor: number;
  backGoodSlug: string;
  backGoodLabel: string;
  backQty: number;
  backBuyAskMinor: number;
  backSellBidMinor: number;
  backProfitMinor: number;
  combinedProfitMinor: number;
}

/**
 * Wave MP: Pairs profitable outbound (`Port A -> Port B`) and return (`Port B -> Port A`)
 * Daily Port Bulletin commodity spreads to find two-leg round-trip trade loops without deadheading.
 * Prioritizes loops starting at the player's current port, then highest combined profit.
 */
export function computeBestRoundTripBulletinLoops(
  spreads: readonly BulletinCommoditySpreadRow[],
  onlyFromCurrentPort = false,
): BulletinRoundTripLoop[] {
  if (!spreads || spreads.length < 2) return [];

  const loops: BulletinRoundTripLoop[] = [];
  const seenPairs = new Set<string>();

  for (let i = 0; i < spreads.length; i++) {
    const outLeg = spreads[i]!;
    if (onlyFromCurrentPort && !outLeg.isBuyAtCurrentPort) continue;
    if (!outLeg.buyPortId || !outLeg.sellPortId) continue;
    if (!isOrderableTradeGood(outLeg.goodSlug)) continue;

    const outQty =
      outLeg.holdLoadQty > 0
        ? outLeg.holdLoadQty
        : Math.min(25, Math.max(1, outLeg.bookDepthQty));
    const outProfitMinor =
      outLeg.holdLoadQty > 0
        ? outLeg.estLoadProfitMinor
        : outLeg.unitSpreadMinor * outQty;
    if (outProfitMinor <= 0) continue;

    let bestBack: BulletinCommoditySpreadRow | null = null;
    let bestBackQty = 0;
    let bestBackProfitMinor = 0;

    for (let j = 0; j < spreads.length; j++) {
      if (i === j) continue;
      const retLeg = spreads[j]!;
      if (!isOrderableTradeGood(retLeg.goodSlug)) continue;
      if (
        retLeg.buyPortId.toLowerCase() !== outLeg.sellPortId.toLowerCase() ||
        retLeg.sellPortId.toLowerCase() !== outLeg.buyPortId.toLowerCase()
      ) {
        continue;
      }
      const bQty =
        retLeg.holdLoadQty > 0
          ? retLeg.holdLoadQty
          : Math.min(25, Math.max(1, retLeg.bookDepthQty));
      const bProfit =
        retLeg.holdLoadQty > 0
          ? retLeg.estLoadProfitMinor
          : retLeg.unitSpreadMinor * bQty;
      if (bProfit <= 0) continue;
      if (!bestBack || bProfit > bestBackProfitMinor) {
        bestBack = retLeg;
        bestBackQty = bQty;
        bestBackProfitMinor = bProfit;
      }
    }

    if (!bestBack) continue;

    const aLow = outLeg.buyPortId.toLowerCase();
    const bLow = outLeg.sellPortId.toLowerCase();
    const pairKey =
      aLow <= bLow
        ? `${aLow}:${bLow}:${outLeg.goodSlug}:${bestBack.goodSlug}`
        : `${bLow}:${aLow}:${bestBack.goodSlug}:${outLeg.goodSlug}`;
    if (!outLeg.isBuyAtCurrentPort && seenPairs.has(pairKey)) continue;
    seenPairs.add(pairKey);

    loops.push({
      portAId: outLeg.buyPortId,
      portAName: outLeg.buyPortName,
      portBId: outLeg.sellPortId,
      portBName: outLeg.sellPortName,
      startsAtCurrentPort: outLeg.isBuyAtCurrentPort,
      outGoodSlug: outLeg.goodSlug,
      outGoodLabel: outLeg.goodLabel,
      outQty,
      outBuyAskMinor: outLeg.buyAskMinor,
      outSellBidMinor: outLeg.sellBidMinor,
      outProfitMinor,
      backGoodSlug: bestBack.goodSlug,
      backGoodLabel: bestBack.goodLabel,
      backQty: bestBackQty,
      backBuyAskMinor: bestBack.buyAskMinor,
      backSellBidMinor: bestBack.sellBidMinor,
      backProfitMinor: bestBackProfitMinor,
      combinedProfitMinor: outProfitMinor + bestBackProfitMinor,
    });
  }

  loops.sort((a, b) => {
    if (a.startsAtCurrentPort !== b.startsAtCurrentPort) {
      return a.startsAtCurrentPort ? -1 : 1;
    }
    if (b.combinedProfitMinor !== a.combinedProfitMinor) {
      return b.combinedProfitMinor - a.combinedProfitMinor;
    }
    return a.portAId.localeCompare(b.portAId);
  });
  return loops;
}

// ── Wave MR: Solar System Chart Orbital Asteroid Mining Clusters ─────────────

export interface DestinationTopBidEntry {
  goodSlug: string;
  goodLabel: string;
  bestBidMinor: number;
  bidQty: number;
}

export interface DestinationBackhaulOpportunity {
  goodSlug: string;
  goodLabel: string;
  buyAskMinor: number;
  sellPortId: string;
  sellPortName: string;
  sellBidMinor: number;
  unitSpreadMinor: number;
  roiPct: number;
  loadableQty: number;
  estProfitMinor: number;
  isReturnToOrigin: boolean;
}

export interface DestinationBackhaulBrief {
  destPortId: string;
  destPortName: string;
  topBids: DestinationTopBidEntry[];
  bestBackhaul: DestinationBackhaulOpportunity | null;
}

/**
 * Wave MV: Evaluates the Daily Port Bulletin for a chosen Sailing Plan destination port,
 * returning its top standing buyer bids and the best profitable backhaul cargo (preferring
 * return to the player's current origin port so the ship doesn't deadhead empty).
 */
export function evaluateDestinationBackhaulBrief(
  destPortId: string | null | undefined,
  originPortId: string | null | undefined,
  trade: PortTradeSnapshot | null | undefined,
  stowage: { cargoMaxKg: number } | null | undefined,
  goodsById?: ReadonlyMap<string, GoodItemDef> | null,
): DestinationBackhaulBrief | null {
  const normDest = (destPortId ?? "").trim().toLowerCase();
  if (!normDest || !trade?.marketBulletins?.byGood) return null;
  const normOrigin = (originPortId ?? trade.venueId ?? trade.hullPort ?? "").trim().toLowerCase();
  const maxHoldT =
    stowage && stowage.cargoMaxKg > 0 ? Math.max(1, Math.round(stowage.cargoMaxKg / 1000)) : 100;

  let destPortName =
    CORRIDOR_DESTINATIONS.find((d) => d.id === normDest)?.label ?? normDest;
  const topBids: DestinationTopBidEntry[] = [];
  let bestBackhaul: DestinationBackhaulOpportunity | null = null;

  for (const [rawGood, quotes] of Object.entries(trade.marketBulletins.byGood)) {
    if (!Array.isArray(quotes) || quotes.length === 0) continue;
    const slug = normalizeArbitrageGoodSlug(rawGood);
    if (!slug || slug === "propellant" || slug === "provisions") continue;
    const goodDef = goodsById?.get(rawGood) ?? goodsById?.get(slug) ?? goodsById?.get(`tacsim:${slug}`);
    const goodLabel = goodDef?.label ?? slug.replace(/_/g, " ");

    const destQuote = quotes.find(
      (q) => resolveCanonicalVenuePortId(q.portId || q.venue || q.portName || "") === resolveCanonicalVenuePortId(normDest),
    );
    if (!destQuote) continue;
    if (destQuote.portName) destPortName = destQuote.portName;

    if (destQuote.bestBidMinor !== null && destQuote.bestBidMinor > 0 && destQuote.bidQty > 0) {
      topBids.push({
        goodSlug: slug,
        goodLabel,
        bestBidMinor: destQuote.bestBidMinor,
        bidQty: destQuote.bidQty,
      });
    }

    if (
      isOrderableTradeGood(rawGood, goodDef) &&
      isOrderableTradeGood(slug, goodDef) &&
      destQuote.bestAskMinor !== null &&
      destQuote.bestAskMinor > 0 &&
      destQuote.askQty > 0
    ) {
      const askMinor = destQuote.bestAskMinor;
      for (const sellQ of quotes) {
        if (sellQ.bestBidMinor === null || sellQ.bestBidMinor <= askMinor || sellQ.bidQty <= 0) {
          continue;
        }
        const sellPort = (sellQ.portId || sellQ.venue || "").trim().toLowerCase();
        if (!sellPort || sellPort === normDest) continue;
        const spread = sellQ.bestBidMinor - askMinor;
        const qty = Math.min(maxHoldT, destQuote.askQty, sellQ.bidQty);
        if (qty <= 0) continue;
        const estProfit = spread * qty;
        const isRet = Boolean(normOrigin && sellPort === normOrigin);
        const better =
          !bestBackhaul ||
          (isRet && !bestBackhaul.isReturnToOrigin) ||
          (isRet === bestBackhaul.isReturnToOrigin && estProfit > bestBackhaul.estProfitMinor);
        if (better) {
          bestBackhaul = {
            goodSlug: slug,
            goodLabel,
            buyAskMinor: askMinor,
            sellPortId: sellPort,
            sellPortName:
              sellQ.portName ||
              CORRIDOR_DESTINATIONS.find((d) => d.id === sellPort)?.label ||
              sellPort,
            sellBidMinor: sellQ.bestBidMinor,
            unitSpreadMinor: spread,
            roiPct: Math.round((spread * 100) / askMinor),
            loadableQty: qty,
            estProfitMinor: estProfit,
            isReturnToOrigin: isRet,
          };
        }
      }
    }
  }

  if (topBids.length === 0 && !bestBackhaul) return null;
  topBids.sort((a, b) => b.bestBidMinor - a.bestBidMinor || a.goodLabel.localeCompare(b.goodLabel));
  return {
    destPortId: normDest,
    destPortName,
    topBids: topBids.slice(0, 3),
    bestBackhaul,
  };
}

export interface CargoRefiningOpportunity {
  inputSlug: string;
  outputSlug: string;
  outputLabel: string;
  ratioIn: number;
  ratioOut: number;
  convertibleInputQty: number;
  refinedOutputQty: number;
  needsMoreForLot: number;
  rawSaleMinor: number;
  rawBestPortName: string;
  refinedSaleMinor: number;
  refinedBestPortName: string;
  valueAddMinor: number;
  hasMarketComparison: boolean;
}

// Review B-81: Exact single-input player milling/refining recipes from `crates/tacsim/content/industry/recipes-v2.json`.
// Players do NOT have a `volatiles -> propellant` recipe; ore lot sizes are 10 (metal_ore), 20 (ice_ore), 5 (carbon_ore -> 4).
const SINGLE_INPUT_MILL_RECIPES: Readonly<
  Record<string, { outputSlug: string; outputLabel: string; ratioIn: number; ratioOut: number }>
> = {
  metal_ore: { outputSlug: "metals", outputLabel: "Metals", ratioIn: 10, ratioOut: 4 },
  ice_ore: { outputSlug: "volatiles", outputLabel: "Volatiles", ratioIn: 20, ratioOut: 8 },
  carbon_ore: { outputSlug: "carbon_feedstock", outputLabel: "Carbon Feedstock", ratioIn: 5, ratioOut: 4 },
  metals: { outputSlug: "structural_alloys", outputLabel: "Structural Alloys", ratioIn: 5, ratioOut: 4 },
};

/**
 * Wave MX: Evaluates canonical single-input Works milling/refining ratios (5:2 ore -> refined,
 * 5:4 volatiles -> propellant) against Daily Port Bulletin bids to advise whether refining beats
 * selling raw ore directly.
 */
export function evaluateCargoRefiningOpportunity(
  goodId: string | null | undefined,
  quantity: number,
  trade: PortTradeSnapshot | null | undefined,
): CargoRefiningOpportunity | null {
  if (!goodId || !Number.isFinite(quantity) || quantity <= 0) return null;
  const slug = normalizeArbitrageGoodSlug(goodId);
  const spec = SINGLE_INPUT_MILL_RECIPES[slug];
  if (!spec) return null;

  const lots = Math.floor(quantity / spec.ratioIn);
  const convertibleInputQty = lots * spec.ratioIn;
  const refinedOutputQty = lots * spec.ratioOut;
  const needsMoreForLot = convertibleInputQty <= 0 ? spec.ratioIn - Math.floor(quantity) : 0;

  const rawQ = trade ? getBestBulletinBid(trade, slug, false, Math.max(1, convertibleInputQty)) : null;
  const refQ = trade ? getBestBulletinBid(trade, spec.outputSlug, false, Math.max(1, refinedOutputQty)) : null;
  const rawBid = rawQ && rawQ.bestBidMinor !== null && rawQ.bestBidMinor > 0 ? rawQ.bestBidMinor : 0;
  const refBid = refQ && refQ.bestBidMinor !== null && refQ.bestBidMinor > 0 ? refQ.bestBidMinor : 0;

  const rawSaleMinor = Math.min(convertibleInputQty, rawQ?.bidQty ?? 0) * rawBid;
  const refinedSaleMinor = Math.min(refinedOutputQty, refQ?.bidQty ?? 0) * refBid;
  const hasMarketComparison = convertibleInputQty > 0 && rawBid > 0 && refBid > 0;
  const valueAddMinor = hasMarketComparison ? refinedSaleMinor - rawSaleMinor : 0;

  return {
    inputSlug: slug,
    outputSlug: spec.outputSlug,
    outputLabel: spec.outputLabel,
    ratioIn: spec.ratioIn,
    ratioOut: spec.ratioOut,
    convertibleInputQty,
    refinedOutputQty,
    needsMoreForLot,
    rawSaleMinor,
    rawBestPortName: rawQ?.portName ?? "",
    refinedSaleMinor,
    refinedBestPortName: refQ?.portName ?? "",
    valueAddMinor,
    hasMarketComparison,
  };
}

// ── Wave NG: 24-Week Price History Live Exchange Context & Jump ──────────────

export interface HistoryLiveBookContext {
  goodSlug: string;
  isSupply: boolean;
  liveAskMinor: number;
  liveAskQty: number;
  liveBidMinor: number;
  liveBidQty: number;
  liveAskVsAvgPct: number | null;
  liveBidVsAvgPct: number | null;
  holdQty: number;
  estHoldLocalProceedsMinor: number;
  affordableBuyUnits: number;
  bestRemoteBidPortName: string;
  bestRemoteBidMinor: number;
  remoteSpreadVsAskMinor: number;
  canBuyHere: boolean;
  canSellHeld: boolean;
}

/**
 * Wave NG: Evaluates the selected 24-week price-history commodity against live docked
 * Exchange asks/bids (falling back to current-port Daily Port Bulletin quotes),
 * current ship hold quantity/valuation, credit affordability, and best remote port bid.
 */
export function evaluateHistoryLiveBookContext(
  goodCode: string | null | undefined,
  askAvgMajor: number | null | undefined,
  bidAvgMajor: number | null | undefined,
  trade:
    | Pick<PortTradeSnapshot, "asks" | "bids" | "marketBulletins" | "venueId" | "creditsMinor">
    | null
    | undefined,
  stowage: StowageSnapshot | null | undefined,
): HistoryLiveBookContext | null {
  if (!goodCode) return null;
  const slug = canonicalCargoGoodSlug(goodCode);
  if (!slug) return null;

  const isSupply = slug === "propellant" || slug === "provisions";

  let liveAskMinor = 0;
  let liveAskQty = 0;
  let liveBidMinor = 0;
  let liveBidQty = 0;
  const askLevels: PricedUnits[] = [];
  const bidLevels: PricedUnits[] = [];

  for (const row of trade?.asks ?? []) {
    if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
    const g = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
    if (g !== slug) continue;
    liveAskQty += row.quantity;
    askLevels.push({ unitMinor: row.unitPriceMinor, qty: row.quantity });
    if (liveAskMinor === 0 || row.unitPriceMinor < liveAskMinor) {
      liveAskMinor = row.unitPriceMinor;
    }
  }
  for (const row of trade?.bids ?? []) {
    if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0 || !row.funded) continue;
    const g = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
    if (g !== slug) continue;
    liveBidQty += row.quantity;
    bidLevels.push({ unitMinor: row.unitPriceMinor, qty: row.quantity });
    if (row.unitPriceMinor > liveBidMinor) {
      liveBidMinor = row.unitPriceMinor;
    }
  }
  askLevels.sort((a, b) => a.unitMinor - b.unitMinor);
  bidLevels.sort((a, b) => b.unitMinor - a.unitMinor);

  if (liveAskMinor === 0 || liveBidMinor === 0) {
    const quotes =
      trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
    const curVen = (trade?.venueId ?? "").trim().toLowerCase();
    for (const q of quotes ?? []) {
      const isHere =
        Boolean(q.isCurrentPort) ||
        (curVen.length > 0 &&
          ((q.portId ?? "").trim().toLowerCase() === curVen ||
            (q.venue ?? "").trim().toLowerCase() === curVen));
      if (!isHere) continue;
      if (liveAskMinor === 0 && q.bestAskMinor !== null && q.bestAskMinor > 0 && q.askQty > 0) {
        liveAskMinor = q.bestAskMinor;
        liveAskQty = Math.max(liveAskQty, q.askQty);
        askLevels.push({ unitMinor: q.bestAskMinor, qty: q.askQty });
      }
      if (liveBidMinor === 0 && q.bestBidMinor !== null && q.bestBidMinor > 0 && q.bidQty > 0) {
        liveBidMinor = q.bestBidMinor;
        liveBidQty = Math.max(liveBidQty, q.bidQty);
        bidLevels.push({ unitMinor: q.bestBidMinor, qty: q.bidQty });
      }
    }
  }

  const holdQty = getOwnedQuantity(stowage, slug, slug);

  const remoteQuote = trade ? getBestBulletinBid(trade as PortTradeSnapshot, slug, true) : null;
  const bestRemoteBidMinor =
    remoteQuote && remoteQuote.bestBidMinor !== null && remoteQuote.bestBidMinor > 0
      ? remoteQuote.bestBidMinor
      : 0;
  const bestRemoteBidPortName =
    bestRemoteBidMinor > 0 ? remoteQuote?.portName || remoteQuote?.portId || "" : "";

  if (liveAskMinor <= 0 && liveBidMinor <= 0 && holdQty <= 0 && bestRemoteBidMinor <= 0) {
    return null;
  }

  const liveAskVsAvgPct =
    liveAskMinor > 0 && typeof askAvgMajor === "number" && Number.isFinite(askAvgMajor) && askAvgMajor > 0.0001
      ? ((liveAskMinor / 100 - askAvgMajor) / askAvgMajor) * 100
      : null;

  const liveBidVsAvgPct =
    liveBidMinor > 0 && typeof bidAvgMajor === "number" && Number.isFinite(bidAvgMajor) && bidAvgMajor > 0.0001
      ? ((liveBidMinor / 100 - bidAvgMajor) / bidAvgMajor) * 100
      : null;

  const affordableBuyUnits = unitsWithinBudget(askLevels, trade?.creditsMinor ?? 0);

  const remoteSpreadVsAskMinor =
    liveAskMinor > 0 && bestRemoteBidMinor > liveAskMinor ? bestRemoteBidMinor - liveAskMinor : 0;

  return {
    goodSlug: slug,
    isSupply,
    liveAskMinor,
    liveAskQty,
    liveBidMinor,
    liveBidQty,
    liveAskVsAvgPct,
    liveBidVsAvgPct,
    holdQty,
    estHoldLocalProceedsMinor: isSupply ? 0 : priceFromBook(bidLevels, holdQty).totalMinor,
    affordableBuyUnits,
    bestRemoteBidPortName,
    bestRemoteBidMinor,
    remoteSpreadVsAskMinor,
    canBuyHere: liveAskMinor > 0,
    canSellHeld: !isSupply && holdQty > 0,
  };
}

// ── Wave NJ: Personal Market Listings Competitive Book Audit ────────────────

export interface PersonalListingBookAudit {
  goodSlug: string;
  listingUnitPriceMinor: number;
  bestCompetitorMinor: number;
  deltaMinor: number;
  statusKind: "top" | "tied" | "undercut" | "outbid";
  badgeText: string;
  isStale: boolean;
  suggestedRepriceCr: number;
}

function parseCreditsMajorToMinor(text: string | null | undefined): number {
  if (!text) return 0;
  const cleaned = text.replace(/,/g, "");
  const m = /(\d+(?:\.\d+)?)/.exec(cleaned);
  if (!m || !m[1]) return 0;
  const val = Number.parseFloat(m[1]);
  if (!Number.isFinite(val) || val <= 0) return 0;
  return Math.round(val * 100);
}

/**
 * Wave NJ: Audits an active player-posted personal listing (`+market/mine`) against competing
 * live book orders (excluding the player's own listing ID) or port Daily Port Bulletins to
 * flag Top of Book, Tied, Undercut, or Outbid status and suggest an exact undercut reprice.
 */
export function evaluatePersonalListingBookAudit(
  listing: {
    listingId: string;
    side: "ask" | "bid";
    itemName: string;
    unitPriceText: string;
    venue: string;
  },
  trade: Pick<PortTradeSnapshot, "asks" | "bids" | "marketBulletins" | "venueId"> | null | undefined,
): PersonalListingBookAudit | null {
  const slug = canonicalCargoGoodSlug(listing.itemName);
  if (!slug) return null;
  const myPriceMinor = parseCreditsMajorToMinor(listing.unitPriceText);
  if (myPriceMinor <= 0) return null;
  const myId = Number.parseInt(listing.listingId.trim().replace(/^#/, ""), 10);
  const hasMyId = Number.isFinite(myId) && myId > 0;
  const isBid = listing.side === "bid";

  const venueNorm = resolveCanonicalVenuePortId(listing.venue ?? "");
  const curVen = resolveCanonicalVenuePortId(trade?.venueId ?? "");
  const isCurrentVenue = !venueNorm || !curVen || venueNorm === curVen;

  let bestComp = 0;
  let sawOwnInLiveBook = false;
  if (isCurrentVenue && trade) {
    const rows = isBid ? trade.bids ?? [] : trade.asks ?? [];
    for (const row of rows) {
      if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
      if (isBid && !row.funded) continue;
      const g = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
      if (g !== slug) continue;
      if (hasMyId && row.listingId === myId) {
        sawOwnInLiveBook = true;
        continue;
      }
      if (!isBid) {
        if (bestComp === 0 || row.unitPriceMinor < bestComp) bestComp = row.unitPriceMinor;
      } else if (row.unitPriceMinor > bestComp) {
        bestComp = row.unitPriceMinor;
      }
    }
  }

  if (bestComp === 0 && (!isCurrentVenue || !sawOwnInLiveBook)) {
    const quotes =
      trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
    for (const q of quotes ?? []) {
      const qVen = resolveCanonicalVenuePortId(q.portId || q.venue || q.portName || "");
      const venueMatches = venueNorm ? qVen === venueNorm : Boolean(q.isCurrentPort);
      if (!venueMatches) continue;
      if (!isBid && q.bestAskMinor !== null && q.bestAskMinor > 0 && q.askQty > 0) {
        // Review B-139: Do not count the player's own listing as a competing ask when sole on bulletin.
        if (q.bestAskMinor === myPriceMinor) continue;
        if (bestComp === 0 || q.bestAskMinor < bestComp) bestComp = q.bestAskMinor;
      } else if (isBid && q.bestBidMinor !== null && q.bestBidMinor > 0 && q.bidQty > 0) {
        if (q.bestBidMinor === myPriceMinor) continue;
        if (q.bestBidMinor > bestComp) bestComp = q.bestBidMinor;
      }
    }
  }

  let statusKind: PersonalListingBookAudit["statusKind"] = "top";
  let badgeText = "";
  let isStale = false;
  let deltaMinor = 0;
  let suggestedRepriceCr = 0;

  if (!isBid) {
    if (bestComp <= 0) {
      statusKind = "top";
      badgeText = "Top of Book (Sole Ask)";
    } else if (myPriceMinor > bestComp) {
      statusKind = "undercut";
      isStale = true;
      deltaMinor = myPriceMinor - bestComp;
      const matchAskCr = Math.max(1, Math.round(bestComp / 100));
      const raw99 = Math.floor((bestComp * 0.99) / 100);
      suggestedRepriceCr = Math.max(1, matchAskCr > 1 ? Math.min(matchAskCr - 1, raw99) : 1);
      badgeText = `Undercut (+${(deltaMinor / 100).toFixed(2)}cr vs ${(bestComp / 100).toFixed(2)}cr)`;
    } else if (myPriceMinor === bestComp) {
      statusKind = "tied";
      badgeText = "Tied Best Ask";
    } else {
      statusKind = "top";
      deltaMinor = bestComp - myPriceMinor;
      badgeText = `Top of Book (-${(deltaMinor / 100).toFixed(2)}cr vs next)`;
    }
  } else {
    if (bestComp <= 0) {
      statusKind = "top";
      badgeText = "Top Bid (Sole Bid)";
    } else if (myPriceMinor < bestComp) {
      statusKind = "outbid";
      isStale = true;
      deltaMinor = bestComp - myPriceMinor;
      badgeText = `Outbid (-${(deltaMinor / 100).toFixed(2)}cr vs ${(bestComp / 100).toFixed(2)}cr)`;
    } else if (myPriceMinor === bestComp) {
      statusKind = "tied";
      badgeText = "Tied Top Bid";
    } else {
      statusKind = "top";
      deltaMinor = myPriceMinor - bestComp;
      badgeText = `Top Bid (+${(deltaMinor / 100).toFixed(2)}cr vs next)`;
    }
  }

  return {
    goodSlug: slug,
    listingUnitPriceMinor: myPriceMinor,
    bestCompetitorMinor: bestComp,
    deltaMinor,
    statusKind,
    badgeText,
    isStale,
    suggestedRepriceCr,
  };
}

// ── Wave NM: Shipper Haulage Contract Pre-Flight Readiness & Bond Economics ──

export interface HaulPostReadiness {
  goodSlug: string;
  originPortId: string;
  destPortId: string;
  destPortName: string;
  quantity: number;
  feeCr: number;
  feeMinor: number;
  feePerTonneCr: number;
  hasLockerTelemetry: boolean;
  lockerOpen: boolean;
  lockerQty: number;
  holdQty: number;
  missingLockerQty: number;
  isReady: boolean;
  blockerKind: "ready" | "same_port" | "no_locker" | "short_locker" | "short_credits";
  statusText: string;
  quickFixCommand: string | null;
  quickFixLabel: string | null;
  unitRefPriceMinor: number;
  estCargoValueMinor: number;
  estHaulerBondMinor: number;
  destBidMinor: number;
  estDestProceedsMinor: number;
  estNetAfterFeeMinor: number;
}

/**
 * Wave NM: Evaluates `+haul/post` pre-flight readiness against authoritative server rules
 * (`crates/tacsim/src/services/haul.rs`): distinct destination port, open origin Port Locker,
 * sufficient locker stock (with 1-click `@inv/move` staging when carried in ship hold),
 * fee escrow affordability, 25% hauler bond estimate (Q-48-42), and destination port bid value.
 */
export function evaluateHaulPostReadiness(
  qty: number,
  goodCode: string | null | undefined,
  destPortId: string | null | undefined,
  feeCr: number,
  trade:
    | Pick<
        PortTradeSnapshot,
        "venueId" | "hullPort" | "creditsMinor" | "asks" | "bids" | "marketBulletins" | "locker"
      >
    | null
    | undefined,
  stowage: StowageSnapshot | null | undefined,
  goodsById?: ReadonlyMap<string, GoodItemDef> | null,
): HaulPostReadiness | null {
  const slug = canonicalCargoGoodSlug(goodCode ?? "");
  const cleanQty = Math.trunc(qty);
  const cleanFee = Math.trunc(feeCr);
  if (!slug || !Number.isFinite(cleanQty) || cleanQty <= 0 || !Number.isFinite(cleanFee) || cleanFee <= 0) {
    return null;
  }

  const normDest = (destPortId ?? "").trim().toLowerCase();
  const originPort = (trade?.venueId || trade?.hullPort || "").trim().toLowerCase();
  const destEntry = CORRIDOR_DESTINATIONS.find((d) => d.id.toLowerCase() === normDest);
  let destName = destEntry?.label ?? (normDest || "destination");

  const locker = trade?.locker ?? null;
  const hasLockerTelemetry = locker !== null;
  const lockerOpen = Boolean(locker?.open);

  let lockerQty = 0;
  let lotRefMinor = 0;
  for (const lot of locker?.items ?? []) {
    if (!lot || lot.qty <= 0) continue;
    const g = canonicalCargoGoodSlug(lot.good || lot.label);
    if (g === slug) {
      lockerQty += deliverableUnits(lot);
      if (lotRefMinor <= 0 && typeof lot.referenceMinor === "number" && lot.referenceMinor > 0) {
        lotRefMinor = lot.referenceMinor;
      }
    }
  }

  let holdQty = 0;
  let holdMovableQty = 0;
  let holdMoveGoodId = "";
  const holdLists = [stowage?.cargoLines ?? [], stowage?.supplyLines ?? []];
  for (const list of holdLists) {
    for (const lot of list) {
      if (!lot || lot.qty <= 0) continue;
      const g = canonicalCargoGoodSlug(lot.good || lot.label);
      if (g === slug) {
        holdQty += lot.qty;
        holdMovableQty += lot.movableQty ?? 0;
        if (!holdMoveGoodId && lot.good) holdMoveGoodId = lot.good;
        if (lotRefMinor <= 0 && typeof lot.referenceMinor === "number" && lot.referenceMinor > 0) {
          lotRefMinor = lot.referenceMinor;
        }
      }
    }
  }

  let unitRefMinor = 0;
  if (goodsById) {
    const def = goodsById.get(slug) ?? goodsById.get(`tacsim:${slug}`);
    if (def && def.referencePriceCr > 0) {
      unitRefMinor = Math.round(def.referencePriceCr * 100);
    }
  }
  if (unitRefMinor <= 0 && lotRefMinor > 0) {
    unitRefMinor = lotRefMinor;
  }

  let destBidMinor = 0;
  let destBidQty = 0;
  let fallbackBulletinMinor = 0;
  const quotes =
    trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
  for (const q of quotes ?? []) {
    if (!q) continue;
    const qPort = (q.portId || q.venue || "").trim().toLowerCase();
    if (normDest && qPort === normDest) {
      if (q.portName) destName = q.portName;
      if (q.bestBidMinor !== null && q.bestBidMinor > destBidMinor && q.bidQty > 0) {
        destBidMinor = q.bestBidMinor;
        destBidQty = q.bidQty;
      }
    }
    if (fallbackBulletinMinor <= 0) {
      if (q.bestAskMinor !== null && q.bestAskMinor > 0) fallbackBulletinMinor = q.bestAskMinor;
      else if (q.bestBidMinor !== null && q.bestBidMinor > 0) fallbackBulletinMinor = q.bestBidMinor;
    }
  }

  if (unitRefMinor <= 0) {
    for (const row of trade?.asks ?? []) {
      if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
      const g = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
      if (g === slug && (unitRefMinor <= 0 || row.unitPriceMinor < unitRefMinor)) {
        unitRefMinor = row.unitPriceMinor;
      }
    }
  }
  if (unitRefMinor <= 0) {
    for (const row of trade?.bids ?? []) {
      if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
      const g = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
      if (g === slug && row.unitPriceMinor > unitRefMinor) {
        unitRefMinor = row.unitPriceMinor;
      }
    }
  }
  if (unitRefMinor <= 0) {
    unitRefMinor = destBidMinor > 0 ? destBidMinor : fallbackBulletinMinor;
  }

  const feeMinor = cleanFee * 100;
  const feePerTonneCr = cleanFee / cleanQty;
  const estCargoValueMinor = unitRefMinor > 0 ? unitRefMinor * cleanQty : 0;
  const estHaulerBondMinor = estCargoValueMinor > 0 ? Math.floor((estCargoValueMinor * 250) / 1000) : 0;
  const estDestProceedsMinor = destBidMinor * Math.min(cleanQty, destBidQty);
  const estNetAfterFeeMinor = estDestProceedsMinor > 0 ? estDestProceedsMinor - feeMinor : 0;
  const missingLockerQty = hasLockerTelemetry ? Math.max(0, cleanQty - lockerQty) : 0;

  let isReady = true;
  let blockerKind: HaulPostReadiness["blockerKind"] = "ready";
  let statusText = "";
  let quickFixCommand: string | null = null;
  let quickFixLabel: string | null = null;

  const creditsMinor =
    typeof trade?.creditsMinor === "number" && Number.isFinite(trade.creditsMinor)
      ? Math.max(0, trade.creditsMinor)
      : null;

  // Review B-82: Enforce server Port Locker capacity (`crates/tacsim/src/port/locker.rs:40-42`: 20,000 kg / 40,000 L).
  const goodDef = goodsById?.get(slug) ?? goodsById?.get(`tacsim:${slug}`);
  const unitMassKg = goodDef && goodDef.massKgPerUnit > 0 ? goodDef.massKgPerUnit : 1000;
  const unitVolL = goodDef && goodDef.volumeLPerUnit > 0 ? goodDef.volumeLPerUnit : 0;
  const lockerMassLimitKg = locker && locker.massLimitKg > 0 ? locker.massLimitKg : PORT_LOCKER_MAX_KG;
  const lockerVolLimitL = locker && locker.volumeLimitL > 0 ? locker.volumeLimitL : PORT_LOCKER_MAX_L;
  const lockerUsedKg = locker && locker.massKg > 0 ? locker.massKg : 0;
  const lockerUsedL = locker && locker.volumeL > 0 ? locker.volumeL : 0;
  const remLockerKg = Math.max(0, lockerMassLimitKg - lockerUsedKg);
  const remLockerL = Math.max(0, lockerVolLimitL - lockerUsedL);
  const neededMoveKg = missingLockerQty * unitMassKg;
  const neededMoveL = missingLockerQty * unitVolL;
  const totalHaulKg = cleanQty * unitMassKg;
  const totalHaulL = cleanQty * unitVolL;
  const exceedsLockerMax = totalHaulKg > lockerMassLimitKg || (unitVolL > 0 && totalHaulL > lockerVolLimitL);
  const exceedsLockerRoom = neededMoveKg > remLockerKg || (unitVolL > 0 && neededMoveL > remLockerL);

  if (originPort && normDest && originPort === normDest) {
    isReady = false;
    blockerKind = "same_port";
    statusText = "A haul goes to another port — pick a different destination.";
  } else if (hasLockerTelemetry && !lockerOpen) {
    isReady = false;
    blockerKind = "no_locker";
    statusText = "No Port Locker open here (+haul ships from your locker).";
    quickFixCommand = "+locker/open";
    quickFixLabel = "Open Locker";
  } else if (hasLockerTelemetry && lockerOpen && lockerQty < cleanQty) {
    isReady = false;
    blockerKind = "short_locker";
    const holdVault = stowage?.vaultId ?? null;
    const lockerVault = locker?.vaultId ?? null;
    const charterLocked = Boolean(stowage?.charterLocked);
    if (exceedsLockerMax) {
      statusText = `Haul (${Math.ceil(totalHaulKg / 1000)}t) exceeds the ${Math.round(lockerMassLimitKg / 1000)}t Port Locker cap — cannot be staged in locker.`;
    } else if (exceedsLockerRoom) {
      const fitMassUnits = Math.floor(remLockerKg / unitMassKg);
      const fitVolUnits = unitVolL > 0 ? Math.floor(remLockerL / unitVolL) : fitMassUnits;
      const fitUnits = Math.max(0, Math.min(fitMassUnits, fitVolUnits));
      statusText = `Locker has only ${Math.floor(remLockerKg / 1000)}t free (${fitUnits} fit of ${missingLockerQty} needed) — clear locker space first.`;
    } else if (holdMovableQty >= missingLockerQty && !charterLocked && holdVault && lockerVault) {
      const moveCmd = formatVaultMoveCommand(holdVault, lockerVault, holdMoveGoodId || slug, missingLockerQty);
      if (moveCmd) {
        quickFixCommand = moveCmd;
        quickFixLabel = `Stow ${missingLockerQty}t to Locker`;
      }
      statusText = `Locker has ${lockerQty}/${cleanQty}t ${slug} (${holdQty}t in hold — stow ${missingLockerQty}t first).`;
    } else if (holdQty >= missingLockerQty && charterLocked) {
      statusText = `Locker has ${lockerQty}/${cleanQty}t ${slug} (hold cargo is charter-locked).`;
    } else {
      statusText = `Locker has ${lockerQty}/${cleanQty}t ${slug} (need ${missingLockerQty}t more in locker).`;
    }
  } else if (creditsMinor !== null && feeMinor > creditsMinor) {
    isReady = false;
    blockerKind = "short_credits";
    statusText = `Fee ${cleanFee}cr exceeds balance (${(creditsMinor / 100).toFixed(2)}cr available).`;
  } else {
    statusText = hasLockerTelemetry
      ? `Locker ready (${lockerQty}/${cleanQty}t ${slug} → ${destName})`
      : `Haul draft (${cleanQty}t ${slug} → ${destName})`;
  }

  return {
    goodSlug: slug,
    originPortId: originPort,
    destPortId: normDest,
    destPortName: destName,
    quantity: cleanQty,
    feeCr: cleanFee,
    feeMinor,
    feePerTonneCr,
    hasLockerTelemetry,
    lockerOpen,
    lockerQty,
    holdQty,
    missingLockerQty,
    isReady,
    blockerKind,
    statusText,
    quickFixCommand,
    quickFixLabel,
    unitRefPriceMinor: unitRefMinor,
    estCargoValueMinor,
    estHaulerBondMinor,
    destBidMinor,
    estDestProceedsMinor,
    estNetAfterFeeMinor,
  };
}

// ── Wave NO: Sailing Order Leg Builder Hold Fit, Budget & Margin Preview ────

export interface SailingOrderLegPreview {
  isBuy: boolean;
  isConsumable: boolean;
  goodSlug: string;
  goodLabel: string;
  qtyMode: "count" | "fill" | "all";
  requestedQty: number;
  effectiveQty: number;
  maxFitQty: number;
  affordableQty: number;
  heldQty: number;
  recommendedClampQty: number;
  requiredMassKg: number;
  requiredVolumeL: number;
  unitPriceMinor: number;
  estTotalMinor: number;
  destBidMinor: number;
  destPortName: string;
  unitMarginMinor: number;
  estTripProfitMinor: number;
  avgCostMinor: number;
  estSellNetPnlMinor: number;
  exceedsCapacity: boolean;
  shortCredits: boolean;
  notHeld: boolean;
  exceedsHold: boolean;
  capMismatch: boolean;
  capMismatchNote: string;
  hasWarning: boolean;
  summaryText: string;
}

/**
 * Wave NO: Evaluates a `+ship/order buy|sell` leg draft against live hold mass/volume room,
 * tankage/stores capacity, credit balance, local live book, and destination Daily Port Bulletin
 * bids so captains see fit, cost, clamp recommendation, and projected trip margin before queuing.
 */
export function evaluateSailingOrderLegPreview(
  action: "buy" | "sell",
  goodCode: string | null | undefined,
  qtyMode: "count" | "fill" | "all",
  requestedQty: number,
  priceLimitMajor: number | null | undefined,
  destPortId: string | null | undefined,
  trade:
    | Pick<PortTradeSnapshot, "venueId" | "creditsMinor" | "asks" | "bids" | "marketBulletins">
    | null
    | undefined,
  stowage: StowageSnapshot | null | undefined,
  goodsById?: ReadonlyMap<string, GoodItemDef> | null,
): SailingOrderLegPreview | null {
  const slug = canonicalCargoGoodSlug(goodCode ?? "");
  if (!slug) return null;

  const isBuy = action === "buy";
  const isPropellant = slug === "propellant";
  const isProvisions = slug === "provisions";
  const isConsumable = isPropellant || isProvisions;

  const def = goodsById ? goodsById.get(slug) ?? goodsById.get(`tacsim:${slug}`) : undefined;
  const goodLabel =
    def?.label ||
    slug
      .split("_")
      .map((w) => (w ? w.charAt(0).toUpperCase() + w.slice(1) : ""))
      .join(" ");
  const unitMassKg = def && def.massKgPerUnit > 0 ? def.massKgPerUnit : 1000;
  const unitVolL = def && def.volumeLPerUnit > 0 ? def.volumeLPerUnit : 1200;

  const normDest = (destPortId ?? "").trim().toLowerCase();
  const destEntry = CORRIDOR_DESTINATIONS.find((d) => d.id.toLowerCase() === normDest);
  let destName = destEntry?.label ?? (normDest || "destination");

  let heldQty = 0;
  for (const list of [stowage?.cargoLines ?? [], stowage?.supplyLines ?? []]) {
    for (const lot of list) {
      if (!lot || lot.qty <= 0) continue;
      const g = canonicalCargoGoodSlug(lot.good || lot.label);
      if (g === slug) heldQty += lot.qty;
    }
  }
  const basis = getOwnedHoldCostBasis(stowage, slug);
  if (isPropellant && heldQty <= 0 && stowage) {
    heldQty = Math.max(0, Math.floor((stowage.propellantKg ?? 0) / 1000));
  }
  if (isProvisions && heldQty <= 0 && stowage) {
    heldQty = Math.max(0, Math.floor(stowage.provisionsCrewDays ?? 0));
  }

  const askLevels: PricedUnits[] = [];
  const bidLevels: PricedUnits[] = [];
  for (const row of [...(trade?.asks ?? []), ...(trade?.bids ?? [])]) {
    if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
    if (row.side === "bid" && !row.funded) continue;
    const g = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
    if (g !== slug) continue;
    (row.side === "bid" ? bidLevels : askLevels).push({ unitMinor: row.unitPriceMinor, qty: row.quantity });
  }
  askLevels.sort((a, b) => a.unitMinor - b.unitMinor);
  bidLevels.sort((a, b) => b.unitMinor - a.unitMinor);

  let destBidMinor = 0;
  let destBidQty = 0;
  const quotes =
    trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
  for (const q of quotes ?? []) {
    if (!q) continue;
    const qPort = (q.portId || q.venue || "").trim().toLowerCase();
    if (q.isCurrentPort) {
      if (askLevels.length === 0 && q.bestAskMinor !== null && q.bestAskMinor > 0 && q.askQty > 0) {
        askLevels.push({ unitMinor: q.bestAskMinor, qty: q.askQty });
      }
      if (bidLevels.length === 0 && q.bestBidMinor !== null && q.bestBidMinor > 0 && q.bidQty > 0) {
        bidLevels.push({ unitMinor: q.bestBidMinor, qty: q.bidQty });
      }
    }
    if (normDest && qPort === normDest) {
      if (q.portName) destName = q.portName;
      if (q.bestBidMinor !== null && q.bestBidMinor > destBidMinor && q.bidQty > 0) {
        destBidMinor = q.bestBidMinor;
        destBidQty = q.bidQty;
      }
    }
  }
  const localAskMinor = askLevels[0]?.unitMinor ?? 0;
  const localBidMinor = bidLevels[0]?.unitMinor ?? 0;

  const refMinor = def && def.referencePriceCr > 0 ? Math.round(def.referencePriceCr * 100) : 0;
  const cleanLimit =
    typeof priceLimitMajor === "number" && Number.isFinite(priceLimitMajor) && Math.trunc(priceLimitMajor) > 0
      ? Math.trunc(priceLimitMajor)
      : 0;
  const limitMinor = cleanLimit * 100;
  const creditsMinor = trade?.creditsMinor ?? 0;
  const cleanReq = Number.isFinite(requestedQty) && requestedQty > 0 ? Math.trunc(requestedQty) : 0;

  if (isBuy) {
    let maxFit = 0;
    if (isPropellant) {
      const freeKg = Math.max(0, (stowage?.propellantMaxKg ?? 80_000) - (stowage?.propellantKg ?? 0));
      maxFit = Math.floor(freeKg / 1000);
    } else if (isProvisions) {
      maxFit = Math.max(0, Math.floor((stowage?.provisionsMaxCrewDays ?? 120) - (stowage?.provisionsCrewDays ?? 0)));
    } else {
      const freeKg = Math.max(0, (stowage?.cargoMaxKg ?? 100_000) - (stowage?.cargoKg ?? 0));
      const freeL = Math.max(0, (stowage?.cargoMaxL ?? 120_000) - (stowage?.cargoL ?? 0));
      maxFit = Math.min(Math.floor(freeKg / unitMassKg), Math.floor(freeL / unitVolL));
    }

    const effQty = qtyMode === "fill" && isConsumable ? maxFit : cleanReq;
    const unitBuyMinor = localAskMinor > 0 ? localAskMinor : limitMinor > 0 ? limitMinor : refMinor;
    // Past the end of the book, a unit is reckoned at the dearest price on it.
    const book: readonly PricedUnits[] = [
      ...askLevels,
      { unitMinor: askLevels.at(-1)?.unitMinor ?? unitBuyMinor, qty: Number.MAX_SAFE_INTEGER },
    ];
    const costMinor = (qty: number): number => priceFromBook(book, qty).totalMinor;
    const estSpendMinor = effQty > 0 ? costMinor(effQty) : 0;
    const hasKnownBalance = Number.isFinite(creditsMinor) && creditsMinor >= 0;
    const affordable = unitBuyMinor > 0 && hasKnownBalance ? unitsWithinBudget(book, creditsMinor) : 0;
    const exceedsCapacity = qtyMode !== "fill" && effQty > maxFit;
    // Review B-199: 0 credits is broke (cannot afford non-zero spend), NOT unknown.
    const shortCredits = hasKnownBalance && estSpendMinor > creditsMinor;
    let clampTarget = maxFit;
    if (hasKnownBalance && unitBuyMinor > 0) clampTarget = Math.min(clampTarget, affordable);
    const recommendedClampQty =
      (exceedsCapacity || shortCredits) && qtyMode !== "fill" && clampTarget > 0 && clampTarget < effQty
        ? clampTarget
        : 0;

    const capMismatch = limitMinor > 0 && localAskMinor > 0 && limitMinor < localAskMinor;
    const capMismatchNote = capMismatch
      ? `Max ${cleanLimit}cr < ask ${(localAskMinor / 100).toFixed(2)}cr`
      : "";

    const unitMarginMinor = !isConsumable && unitBuyMinor > 0 && destBidMinor > 0 ? destBidMinor - unitBuyMinor : 0;
    const resaleQty = Math.min(effQty, destBidQty);
    const estTripProfitMinor =
      !isConsumable && resaleQty > 0 && unitBuyMinor > 0 ? destBidMinor * resaleQty - costMinor(resaleQty) : 0;
    const reqKg = isConsumable ? 0 : effQty * unitMassKg;
    const reqL = isConsumable ? 0 : effQty * unitVolL;

    const parts: string[] = [];
    const unit = isProvisions ? "d" : "t";
    if (isConsumable) {
      parts.push(exceedsCapacity ? `Over Cap (${effQty}/${maxFit}${unit} free)` : `Fits (${effQty}/${maxFit}${unit} free)`);
    } else {
      parts.push(
        exceedsCapacity
          ? `Over Hold (${Math.round(reqKg / 1000)}t / ${(reqL / 1000).toFixed(1)}m³; max ${maxFit}t)`
          : `Hold +${Math.round(reqKg / 1000)}t / ${(reqL / 1000).toFixed(1)}m³ (max ${maxFit}t)`,
      );
    }
    if (estSpendMinor > 0) {
      let spend = `Est ${formatMinorCredits(estSpendMinor)}`;
      if (shortCredits) spend += ` (Short ${formatMinorCredits(estSpendMinor - creditsMinor)})`;
      parts.push(spend);
    }
    if (capMismatch) parts.push(capMismatchNote);
    if (!isConsumable && destBidMinor > 0 && unitBuyMinor > 0 && effQty > 0) {
      const uSign = unitMarginMinor >= 0 ? "+" : "";
      const pSign = estTripProfitMinor >= 0 ? "+" : "";
      parts.push(
        `${destName} Bid ${formatMinorCredits(destBidMinor)} (${uSign}${formatMinorCredits(unitMarginMinor)}/t · Est ${pSign}${formatMinorCredits(estTripProfitMinor)})`,
      );
    }

    const hasWarning =
      exceedsCapacity || shortCredits || capMismatch || (destBidMinor > 0 && unitMarginMinor < 0);

    return {
      isBuy: true,
      isConsumable,
      goodSlug: slug,
      goodLabel,
      qtyMode,
      requestedQty: cleanReq,
      effectiveQty: effQty,
      maxFitQty: maxFit,
      affordableQty: affordable,
      heldQty,
      recommendedClampQty,
      requiredMassKg: reqKg,
      requiredVolumeL: reqL,
      unitPriceMinor: unitBuyMinor,
      estTotalMinor: estSpendMinor,
      destBidMinor,
      destPortName: destName,
      unitMarginMinor,
      estTripProfitMinor,
      avgCostMinor: 0,
      estSellNetPnlMinor: 0,
      exceedsCapacity,
      shortCredits,
      notHeld: false,
      exceedsHold: false,
      capMismatch,
      capMismatchNote,
      hasWarning,
      summaryText: parts.join(" · "),
    };
  }

  const effQty = qtyMode === "all" ? heldQty : cleanReq;
  const notHeld = heldQty <= 0;
  const exceedsHold = qtyMode !== "all" && heldQty > 0 && cleanReq > heldQty;
  const recommendedClampQty = exceedsHold ? heldQty : 0;
  const unitSellMinor = destBidMinor > 0 ? destBidMinor : localBidMinor > 0 ? localBidMinor : refMinor;
  const sellPortLabel =
    destBidMinor > 0
      ? destName
      : CORRIDOR_DESTINATIONS.find((d) => d.id.toLowerCase() === (trade?.venueId ?? "").toLowerCase())?.label ??
        (trade?.venueId || "Port");
  const sellLevels: readonly PricedUnits[] =
    destBidMinor > 0
      ? [{ unitMinor: destBidMinor, qty: destBidQty }]
      : bidLevels.length > 0
        ? bidLevels
        : [{ unitMinor: refMinor, qty: effQty }];
  const { filledQty: soldQty, totalMinor: estProceeds } = priceFromBook(sellLevels, effQty);
  const estNetPnl = basis && estProceeds > 0 ? estProceeds - basis.avgCostMinor * soldQty : 0;
  const capMismatch = limitMinor > 0 && unitSellMinor > 0 && limitMinor > unitSellMinor;
  const capMismatchNote = capMismatch
    ? `Min ${cleanLimit}cr > bid ${(unitSellMinor / 100).toFixed(2)}cr`
    : "";

  const unit = isProvisions ? "d" : "t";
  const parts: string[] = [];
  if (notHeld) parts.push(`Not Held (0${unit} ${goodLabel})`);
  else if (exceedsHold) parts.push(`Exceeds Hold (${cleanReq}/${heldQty}${unit} held)`);
  else parts.push(`Hold ${heldQty}${unit} (selling ${effQty}${unit})`);

  if (estProceeds > 0) {
    let proc = `Est ${formatMinorCredits(estProceeds)} @ ${sellPortLabel}`;
    if (soldQty < effQty) proc += ` for ${soldQty}${unit}`;
    if (basis) {
      const nSign = estNetPnl >= 0 ? "+" : "";
      proc += ` (Net ${nSign}${formatMinorCredits(estNetPnl)})`;
    } else if (!notHeld) {
      proc += " (Cost unknown)";
    }
    parts.push(proc);
  }
  if (capMismatch) parts.push(capMismatchNote);

  return {
    isBuy: false,
    isConsumable,
    goodSlug: slug,
    goodLabel,
    qtyMode,
    requestedQty: cleanReq,
    effectiveQty: effQty,
    maxFitQty: 0,
    affordableQty: 0,
    heldQty,
    recommendedClampQty,
    requiredMassKg: 0,
    requiredVolumeL: 0,
    unitPriceMinor: unitSellMinor,
    estTotalMinor: estProceeds,
    destBidMinor,
    destPortName: sellPortLabel,
    unitMarginMinor: 0,
    estTripProfitMinor: 0,
    avgCostMinor: basis?.avgCostMinor ?? 0,
    estSellNetPnlMinor: estNetPnl,
    exceedsCapacity: false,
    shortCredits: false,
    notHeld,
    exceedsHold,
    capMismatch,
    capMismatchNote,
    hasWarning: notHeld || exceedsHold || capMismatch,
    summaryText: parts.join(" · "),
  };
}
