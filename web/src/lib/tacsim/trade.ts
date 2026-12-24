// Structured Corridor Port Trade (`port.trade`), One-Click Quote-to-Accept state
// machine, Sailing Plan route presets, and NPC dialogue prompt builders.
// Mirrors Unity's `TacSimTradeAndShipState.cs` and `TacSimGameCoordinator.cs`.

import {
  decodeShipSimDebrief,
  parseStowageItem,
  parseStowageNode,
  type CargoLine,
  type DockedHullSummary,
  type SimulatorDebriefSummary,
  type SimulatorSlotInfo,
  type StowageSnapshot,
} from "./spatial";

export type { CargoLine, SimulatorDebriefSummary };

export const PORT_TRADE_FEED = "port.trade";
export const TACSIM_CONTENT_FEED = "tacsim.content";

export interface GoodItemDef {
  id: string;
  label: string;
  goodClass: string;
  ledgerUnit: string;
  massKgPerUnit: number;
  volumeLPerUnit: number;
  stowage: string;
  isConsumable: boolean;
  referencePriceCr: number;
}

export interface PortListingRow {
  listingId: number;
  side: "ask" | "bid";
  goodId: string;
  itemName: string;
  vendorName: string;
  venue: string;
  /** What a sale can move now: of a bid, what its buyer can pay for. */
  quantity: number;
  /** All that a bid's buyer asks for. */
  wantedQuantity?: number;
  unit: string;
  unitPriceMinor: number;
  unitPriceText: string;
  funded: boolean;
  isPersonal?: boolean;
  /** The server sells this lot only whole (`is_exact_lot`). */
  soldWhole?: boolean;
}

export interface OpenBuyerQuote {
  quoteId: number;
  listingId: number;
  quantity: number;
  unitPriceMinor: number;
  totalMinor: number;
}

export interface BerthGallerySnapshot {
  portEntry: string | null;
  dockedCount: number;
  dockedHulls: DockedHullSummary[];
  ownHull: string | null;
  ownHullName: string | null;
  ownHullDockedHere: boolean;
}

export interface PortVoyageSnapshot {
  status: "under_way" | "departing";
  origin?: string | null;
  destination: string;
  leg: number;
  legs: number;
  etaIcDays: string;
  etaUtc: string | null;
  etaRealSeconds?: number | null;
  progressPermille?: number;
  capturedAtMs?: number;
  summary: string;
}

export function formatVoyageRealCountdown(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds < 0) return "";
  const clamped = Math.max(0, Math.floor(seconds));
  const h = Math.floor(clamped / 3600);
  const m = Math.floor((clamped % 3600) / 60);
  const s = clamped % 60;
  const pad = (n: number) => String(n).padStart(2, "0");
  return h > 0 ? `${pad(h)}:${pad(m)}:${pad(s)}` : `${pad(m)}:${pad(s)}`;
}

export interface SimulatorTournamentRow {
  rank: number;
  pilotName: string;
  hullName: string;
  shipClass: string;
  score: number;
  medal?: string | null;
  elapsedMs: number;
  outcome: string;
  digest: string;
  relayDelayS: number;
}

export interface SimulatorTournamentDrill {
  id: string;
  title: string;
  summary: string;
  mode: string;
  playerUnit: string;
  enemyCount: number;
  targetS: number;
  myBestScore: number | null;
  myBestRank: number | null;
  myBestMedal?: string | null;
  leaderboard: SimulatorTournamentRow[];
}

export type ShipSimMedalTier = "Ace" | "Gold" | "Silver" | "Bronze" | "None";

export interface ShipSimCareerSummary {
  totalDrills: number;
  clearedDrills: number;
  aceCount: number;
  goldCount: number;
  silverCount: number;
  bronzeCount: number;
  careerScore: number;
  allAce: boolean;
  recommendedDrillId: string;
  recommendedDrillTitle: string;
  recommendedReason: string;
  recommendedNextMedal: ShipSimMedalTier;
  recommendedActionLabel: string;
  medalTallyText: string;
  plainSummaryText: string;
}

export function classifyShipSimMedal(
  score: number | null | undefined,
  explicitMedal?: string | null,
): ShipSimMedalTier {
  if (explicitMedal) {
    const low = explicitMedal.trim().toLowerCase();
    if (low === "ace") return "Ace";
    if (low === "gold") return "Gold";
    if (low === "silver") return "Silver";
    if (low === "bronze") return "Bronze";
  }
  const s = typeof score === "number" && Number.isFinite(score) ? score : 0;
  if (s >= 10_500) return "Ace";
  if (s >= 9_000) return "Gold";
  if (s >= 7_500) return "Silver";
  if (s > 0) return "Bronze";
  return "None";
}

function simMedalRank(medal: ShipSimMedalTier): number {
  if (medal === "Ace") return 4;
  if (medal === "Gold") return 3;
  if (medal === "Silver") return 2;
  if (medal === "Bronze") return 1;
  return 0;
}

function nextSimMedalTier(medal: ShipSimMedalTier): ShipSimMedalTier {
  if (medal === "Bronze") return "Silver";
  if (medal === "Silver") return "Gold";
  return "Ace";
}

/**
 * Wave 205: Summarizes the pilot's onboard simulator medal cabinet and selects
 * the deterministic next recommended drill (first uncleared -> lowest medal tier
 * upgrade -> lowest-score Ace defense).
 */
export function summarizeShipSimCareer(
  drills: readonly SimulatorTournamentDrill[] | null | undefined,
): ShipSimCareerSummary | null {
  if (!drills || drills.length === 0) return null;

  let clearedDrills = 0;
  let aceCount = 0;
  let goldCount = 0;
  let silverCount = 0;
  let bronzeCount = 0;
  let careerScore = 0;

  let firstUncleared: SimulatorTournamentDrill | null = null;
  let upgradeTarget: SimulatorTournamentDrill | null = null;
  let upgradeRank = Number.POSITIVE_INFINITY;
  let upgradeScore = Number.POSITIVE_INFINITY;
  let upgradeMedal: ShipSimMedalTier = "None";
  let defendTarget: SimulatorTournamentDrill | null = null;
  let defendScore = Number.POSITIVE_INFINITY;

  for (const d of drills) {
    if (!d || !d.id) continue;
    const score = typeof d.myBestScore === "number" && Number.isFinite(d.myBestScore) ? Math.max(0, Math.trunc(d.myBestScore)) : 0;
    const medal = classifyShipSimMedal(score, d.myBestMedal);
    const rank = simMedalRank(medal);

    if (score > 0 || rank > 0) {
      clearedDrills++;
      careerScore += score;
      if (rank === 4) aceCount++;
      else if (rank === 3) goldCount++;
      else if (rank === 2) silverCount++;
      else if (rank === 1) bronzeCount++;

      if (rank < 4) {
        if (!upgradeTarget || rank < upgradeRank || (rank === upgradeRank && score < upgradeScore)) {
          upgradeTarget = d;
          upgradeRank = rank;
          upgradeScore = score;
          upgradeMedal = medal;
        }
      } else if (!defendTarget || score < defendScore) {
        defendTarget = d;
        defendScore = score;
      }
    } else if (!firstUncleared) {
      firstUncleared = d;
    }
  }

  const totalDrills = drills.length;
  const allAce = totalDrills > 0 && aceCount === totalDrills;
  const tallyParts: string[] = [];
  if (aceCount > 0) tallyParts.push(`${aceCount} Ace`);
  if (goldCount > 0) tallyParts.push(`${goldCount} Gold`);
  if (silverCount > 0) tallyParts.push(`${silverCount} Silver`);
  if (bronzeCount > 0) tallyParts.push(`${bronzeCount} Bronze`);
  const medalTallyText = tallyParts.length > 0 ? tallyParts.join(" · ") : "No medals yet";

  let recommendedDrillId = "";
  let recommendedDrillTitle = "";
  let recommendedReason = "";
  let recommendedNextMedal: ShipSimMedalTier = "Bronze";
  let recommendedActionLabel = "";

  if (firstUncleared) {
    const title = firstUncleared.title || firstUncleared.id;
    recommendedDrillId = firstUncleared.id;
    recommendedDrillTitle = title;
    recommendedReason = "Next Uncleared";
    recommendedNextMedal = "Bronze";
    recommendedActionLabel = `Launch Next: ${title}`;
  } else if (upgradeTarget) {
    const title = upgradeTarget.title || upgradeTarget.id;
    const nextMedal = nextSimMedalTier(upgradeMedal);
    recommendedDrillId = upgradeTarget.id;
    recommendedDrillTitle = title;
    recommendedReason = `Upgrade ${upgradeMedal} -> ${nextMedal}`;
    recommendedNextMedal = nextMedal;
    recommendedActionLabel = `Chase ${nextMedal}: ${title}`;
  } else if (defendTarget) {
    const title = defendTarget.title || defendTarget.id;
    recommendedDrillId = defendTarget.id;
    recommendedDrillTitle = title;
    recommendedReason = "All Ace · Defend";
    recommendedNextMedal = "Ace";
    recommendedActionLabel = `Defend Ace: ${title}`;
  }

  const plainSummaryText =
    clearedDrills > 0
      ? `${clearedDrills}/${totalDrills} Cleared · ${medalTallyText} · ${careerScore} pts`
      : `0/${totalDrills} Cleared · Run your first transit drill`;

  return {
    totalDrills,
    clearedDrills,
    aceCount,
    goldCount,
    silverCount,
    bronzeCount,
    careerScore,
    allAce,
    recommendedDrillId,
    recommendedDrillTitle,
    recommendedReason,
    recommendedNextMedal,
    recommendedActionLabel,
    medalTallyText,
    plainSummaryText,
  };
}

export interface PortBulletinQuote {
  venue: string;
  portId: string;
  portName: string;
  bestBidMinor: number | null;
  bestBidText: string | null;
  /** Units wanted at `bestBidMinor` (`best_bid_qty`), not at every price. */
  bidQty: number;
  bestAskMinor: number | null;
  bestAskText: string | null;
  /** Units on offer at `bestAskMinor` (`best_ask_qty`), not at every price. */
  askQty: number;
  isCurrentPort: boolean;
}

export interface MarketBulletinSnapshot {
  publishedIcDay: number;
  publishedIcSecs: number;
  ageIcHours: number;
  cadence: string;
  byGood: Record<string, PortBulletinQuote[]>;
}

export interface PortLockerSnapshot {
  open: boolean;
  venue: string;
  vaultId: number | null;
  massKg: number;
  massLimitKg: number;
  volumeL: number;
  volumeLimitL: number;
  rateMinor: number;
  rateText: string;
  arrearsMinor: number;
  arrearsText: string;
  items: CargoLine[];
}

export interface PortTradeSnapshot {
  venueId: string;
  venueLabel: string;
  portName: string;
  creditsMinor: number;
  creditsText: string;
  /** Review B-157/B-180: True once credits have been hydrated by server payload (distinguishes real 0.00cr from unhydrated). */
  hasCreditBalance?: boolean;
  asks: PortListingRow[];
  bids: PortListingRow[];
  hasMore: boolean;
  nextAfterId: number | null;
  quotes: OpenBuyerQuote[];
  stowage: StowageSnapshot;
  /** Review B-174: True only when stowage came from an authoritative ship/stowage payload (never phantom 100t when ship is null). */
  hasAuthoritativeStowage?: boolean;
  /** The helm hull's dbref as the server writes it (`#123`); `null` with no hull. */
  hullId: string | null;
  hullName: string | null;
  hullClass?: string | null;
  hullUnit?: string | null;
  hullDocked: boolean;
  hullPort: string | null;
  /** The venue words this port clears a ship for, from the sky chart. None while the chart is of another port. */
  clearedVenues?: readonly string[] | null;
  voyage: PortVoyageSnapshot | null;
  berth: BerthGallerySnapshot | null;
  marketBulletins?: MarketBulletinSnapshot | null;
  locker?: PortLockerSnapshot | null;
  simulator: {
    isShipSim: boolean;
    rigName: string | null;
    hullName: string | null;
    maxPods: number;
    maxAiPerSide: number;
    relayDelayS: number;
    relaySummary: string | null;
    activeDrill: string | null;
    matchState: string;
    aiFill: number;
    myTeam: string;
    myUnit: string;
    slots: SimulatorSlotInfo[];
    tournaments: SimulatorTournamentDrill[];
    lastDebrief?: SimulatorDebriefSummary | null;
  } | null;
}

export interface PendingQuoteLatch {
  listingId: number;
  quantity: number;
  maxUnitPriceMinor: number;
  maxTotalMinor: number;
  preExistingQuoteIds: ReadonlySet<number>;
  requestedAtMs: number;
}

/**
 * The lane's venue words (48e L8, clients:G7): every `port` entry's `venue` in
 * `crates/tacsim/content/lane/ceres_phobos.json`, with its location's label.
 * `+ship/undock`, `+haul/post to=` and `+escort/post to=` take exactly these;
 * `kirkwood`, `vesta` and `aitken` name no venue and were refused.
 */
export const CORRIDOR_DESTINATIONS: ReadonlyArray<{ id: string; label: string; body: string }> = [
  { id: "ceres", label: "Ceres Freeport", body: "Ceres · port" },
  { id: "stickney", label: "Stickney Yards", body: "Phobos · port" },
  { id: "luna", label: "Aitken Highport", body: "Luna · port" },
  { id: "deimos", label: "Voltaire Anchorage", body: "Deimos · port" },
  { id: "titan", label: "Ligeia Terminal", body: "Titan · port" },
  { id: "commons", label: "Freeport Commons", body: "Ceres · extraction" },
  { id: "kerwan", label: "Kerwan Floor", body: "Ceres · extraction" },
  { id: "ahuna", label: "Ahuna Flank", body: "Ceres · extraction" },
  { id: "juling", label: "Juling Shadow", body: "Ceres · extraction" },
  { id: "occator", label: "Occator Rim", body: "Ceres · extraction" },
  { id: "rheasilvia", label: "Rheasilvia Commons", body: "Vesta · extraction" },
  { id: "urvara", label: "Urvara Reach", body: "Ceres · extraction" },
  // Doc 50 cut OP.1: the Isidis Concession, a ground port of the lane.
  { id: "isidis", label: "Isidis Concession", body: "Mars · port" },
];

/**
 * The port or site that `raw` names in full: by its venue word (`luna`), its name (`Aitken Highport`), its place
 * in the pack (`aitken_highport`) or its port entry (`luna_port`). Two sites are called Commons and two names hold
 * "Freeport", so a part of a name is no match (53a B-082).
 */
export function venueNamed(raw: string | null | undefined): (typeof CORRIDOR_DESTINATIONS)[number] | null {
  const snake = (name: string): string => name.trim().toLowerCase().replace(/[\s-]+/g, "_");
  const key = snake(raw ?? "").replace(/_port$/, "");
  return CORRIDOR_DESTINATIONS.find((venue) => venue.id === key || snake(venue.label) === key) ?? null;
}

function asObj(v: unknown): Record<string, unknown> | null {
  return typeof v === "object" && v !== null && !Array.isArray(v)
    ? (v as Record<string, unknown>)
    : null;
}

function asStr(v: unknown, fallback = ""): string {
  return typeof v === "string" ? v : fallback;
}

function asNum(v: unknown, fallback = 0): number {
  return typeof v === "number" && Number.isFinite(v) ? v : fallback;
}

function asBool(v: unknown, fallback = false): boolean {
  return typeof v === "boolean" ? v : fallback;
}

function asArr(v: unknown): unknown[] | null {
  return Array.isArray(v) ? v : null;
}

export function buildFallbackGoodsTable(): Map<string, GoodItemDef> {
  const list: GoodItemDef[] = [
    { id: "metals", label: "metal concentrate", goodClass: "trade", ledgerUnit: "t", massKgPerUnit: 1000, volumeLPerUnit: 400, stowage: "stow.bulk", isConsumable: false, referencePriceCr: 200 },
    { id: "volatiles", label: "water ice", goodClass: "trade", ledgerUnit: "t", massKgPerUnit: 1000, volumeLPerUnit: 1400, stowage: "stow.bulk", isConsumable: false, referencePriceCr: 100 },
    { id: "structural_alloys", label: "structural alloy stock", goodClass: "trade", ledgerUnit: "t", massKgPerUnit: 1000, volumeLPerUnit: 300, stowage: "stow.bulk", isConsumable: false, referencePriceCr: 400 },
    { id: "industrial_parts", label: "yard fittings, crated", goodClass: "trade", ledgerUnit: "t", massKgPerUnit: 1000, volumeLPerUnit: 2300, stowage: "stow.bulk", isConsumable: false, referencePriceCr: 400 },
    { id: "propellant", label: "reaction mass", goodClass: "trade", ledgerUnit: "t", massKgPerUnit: 1000, volumeLPerUnit: 1000, stowage: "stow.propellant", isConsumable: true, referencePriceCr: 40 },
    { id: "provisions", label: "voyage provisions", goodClass: "ship_supply", ledgerUnit: "crew_day", massKgPerUnit: 4, volumeLPerUnit: 10, stowage: "stow.provisions", isConsumable: true, referencePriceCr: 10 },
  ];
  return new Map(list.map((g) => [g.id, g]));
}

export function parseGoodsJson(rawJson: string): Map<string, GoodItemDef> {
  let parsed: unknown;
  try {
    parsed = JSON.parse(rawJson);
  } catch {
    return buildFallbackGoodsTable();
  }
  const root = asObj(parsed);
  const goods = root ? asArr(root["goods"]) : null;
  if (!goods || goods.length === 0) return buildFallbackGoodsTable();

  const out = new Map<string, GoodItemDef>();
  for (const gVal of goods) {
    const g = asObj(gVal);
    if (!g) continue;
    const id = asStr(g["id"]);
    if (!id) continue;
    const measures = asObj(g["measures"]);
    const consumable = asStr(g["consumable"]);
    out.set(id, {
      id,
      label: asStr(g["label"], id),
      goodClass: asStr(g["class"], "trade"),
      ledgerUnit: asStr(g["ledger_unit"], "t"),
      massKgPerUnit: measures ? asNum(measures["si.mass_kg"], 0) : 0,
      volumeLPerUnit: measures ? asNum(measures["si.volume_l"], 0) : 0,
      stowage: asStr(g["stowage"], "stow.bulk"),
      isConsumable: Boolean(consumable && consumable !== "null"),
      referencePriceCr: asNum(g["reference_major"], 100),
    });
  }
  return out.size > 0 ? out : buildFallbackGoodsTable();
}

/**
 * The code of the good that the server prints as `name`, or null when no good is known by it. The server prints a
 * good's name from the goods table ("metal concentrate"), and no shipped name is its code (53a B-083).
 */
export function goodCodeNamed(
  name: string | null | undefined,
  goodsById: ReadonlyMap<string, GoodItemDef> | null | undefined,
): string | null {
  const key = (name ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
  if (!key) return null;
  for (const good of goodsById?.values() ?? []) {
    const code = good.id.replace(/^tacsim:/i, "");
    if (code.toLowerCase() === key || good.label.trim().toLowerCase() === key) return code;
  }
  // Until the pack with the whole table arrives, the bulk goods are known by the names above.
  const bulk = canonicalCargoGoodSlug(name);
  return bulk !== key.replace(/,.*$/, "").replace(/[\s-]+/g, "_") ? bulk : null;
}

export function emptyStowageSnapshot(): StowageSnapshot {
  return {
    cargoKg: 0,
    cargoMaxKg: 100_000,
    cargoL: 0,
    cargoMaxL: 120_000,
    propellantKg: 0,
    propellantMaxKg: 80_000,
    provisionsCrewDays: 0,
    provisionsMaxCrewDays: 120,
    cargoLines: [],
    supplyLines: [],
  };
}

export function emptyPortTradeSnapshot(): PortTradeSnapshot {
  return {
    venueId: "",
    venueLabel: "Port Commodity Exchange",
    portName: "",
    creditsMinor: 0,
    creditsText: "0.00 Cr",
    hasCreditBalance: false,
    asks: [],
    bids: [],
    hasMore: false,
    nextAfterId: null,
    quotes: [],
    stowage: emptyStowageSnapshot(),
    hasAuthoritativeStowage: false,
    hullId: null,
    hullName: null,
    hullClass: null,
    hullUnit: null,
    hullDocked: true,
    hullPort: null,
    voyage: null,
    berth: null,
    marketBulletins: null,
    locker: null,
    simulator: null,
  };
}

export function formatMinorCredits(minor: number): string {
  const cr = minor / 100;
  return `${cr.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 })} Cr`;
}

function parseListingRow(
  rowVal: unknown,
  goodsById: ReadonlyMap<string, GoodItemDef>,
  fallbackVenue: string,
  defaultSide: "ask" | "bid" = "ask",
): PortListingRow | null {
  const r = asObj(rowVal);
  if (!r) return null;
  const listingId = Math.trunc(asNum(r["id"], asNum(r["listing_id"], 0)));
  if (listingId <= 0) return null;

  const sideRaw = asStr(r["side"], defaultSide).toLowerCase();
  const side: "ask" | "bid" = sideRaw === "bid" ? "bid" : "ask";
  const goodId = asStr(r["good"], asStr(r["item_id"], asStr(r["sku"])));
  const goodDef =
    goodsById.get(goodId) ?? goodsById.get(goodId.replace(/^tacsim:/i, ""));
  const itemName =
    asStr(r["good_label"]) ||
    asStr(r["label"]) ||
    asStr(r["item_name"]) ||
    (goodDef ? goodDef.label : goodId || `Lot #${listingId}`);
  const unitPriceMinor = Math.round(
    asNum(
      r["unit_price_minor"],
      asNum(r["execution_price_minor"], asNum(r["price_minor"], 0)),
    ),
  );
  const unitPriceText =
    asStr(r["price_text"]) ||
    asStr(r["execution_price_text"]) ||
    formatMinorCredits(unitPriceMinor);

  return {
    listingId,
    side,
    goodId,
    itemName,
    vendorName:
      asStr(r["vendor_name"]) ||
      asStr(r["vendor"]) ||
      asStr(r["party"]) ||
      fallbackVenue,
    venue: asStr(r["venue"], fallbackVenue),
    quantity: Math.max(
      0,
      Math.trunc(asNum(r["available_qty"], asNum(r["qty"], asNum(r["quantity"], 0)))),
    ),
    ...(typeof r["wanted_qty"] === "number" ? { wantedQuantity: r["wanted_qty"] } : {}),
    unit: asStr(r["unit"], goodDef ? goodDef.ledgerUnit : "t"),
    unitPriceMinor,
    unitPriceText,
    funded: asBool(r["funded"], true),
    isPersonal: asBool(r["is_personal"], false),
    soldWhole: asBool(r["is_exact_lot"], false),
  };
}

/**
 * Decodes a `port.trade` keyframe as the server builds it
 * (`tacsim::client_sync::build_port_trade_frame`; the shared fixture
 * `fixtures/port/port_trade.json` is a real frame, held to the live shape by
 * tacsim's `port_trade_frame_matches_the_clients_shared_fixture`). 48e L8
 * (clients:G2): reads the server's exact keys — `balance_minor`, `port_name`,
 * `listings[].available_qty`, `next_after`, `open_quotes`, `ship.hull_name`,
 * `ship.hull_id`, `ship.stowage`, `berth.docked_hulls` — cleanly.
 */
export function decodePortTradeFeed(
  data: unknown,
  goodsById: ReadonlyMap<string, GoodItemDef>,
  previous: PortTradeSnapshot,
  appendPage = false,
): PortTradeSnapshot {
  const root = asObj(data);
  if (!root) return previous;

  const venueObj = asObj(root["venue"]);
  const venueId = venueObj
    ? asStr(venueObj["id"], asStr(root["venue_id"], previous.venueId))
    : typeof root["venue"] === "string"
      ? root["venue"]
      : "venue" in root && root["venue"] === null
        ? ""
        : previous.venueId;
  const hasPortField =
    "port_name" in root || "aboard_docked_port" in root || "port" in root;
  const portName =
    asStr(root["port_name"]) ||
    asStr(root["aboard_docked_port"]) ||
    asStr(root["port"]) ||
    (venueObj ? asStr(venueObj["port"]) : "") ||
    (hasPortField ? "" : previous.portName);
  const venueLabel =
    (venueObj ? asStr(venueObj["label"], asStr(venueObj["name"])) : "") ||
    asStr(root["venue_label"]) ||
    portName ||
    venueId ||
    previous.venueLabel;

  const creditObj = asObj(root["credit"]) ?? asObj(root["account"]);
  const hasExplicitCreditsField =
    (typeof root["balance_minor"] === "number" && Number.isFinite(root["balance_minor"])) ||
    (typeof root["credits_minor"] === "number" && Number.isFinite(root["credits_minor"])) ||
    Boolean(
      creditObj &&
        ((typeof creditObj["minor"] === "number" && Number.isFinite(creditObj["minor"])) ||
          (typeof creditObj["balance_minor"] === "number" && Number.isFinite(creditObj["balance_minor"]))),
    ) ||
    Boolean(asStr(root["balance_text"]) || (creditObj ? asStr(creditObj["text"]) : "") || asStr(root["credits_text"]));
  const hasCreditBalance = hasExplicitCreditsField || Boolean(previous.hasCreditBalance);
  const creditsMinor =
    typeof root["balance_minor"] === "number" && Number.isFinite(root["balance_minor"])
      ? Math.round(root["balance_minor"])
      : creditObj
        ? Math.round(asNum(creditObj["minor"], asNum(creditObj["balance_minor"], previous.creditsMinor)))
        : Math.round(asNum(root["credits_minor"], previous.creditsMinor));
  const creditsText =
    asStr(root["balance_text"]) ||
    (creditObj ? asStr(creditObj["text"]) : "") ||
    asStr(root["credits_text"]) ||
    formatMinorCredits(creditsMinor);

  const hasListingsField =
    Array.isArray(root["listings"]) ||
    Array.isArray(root["asks"]) ||
    Array.isArray(root["bids"]);
  const asks: PortListingRow[] = appendPage || !hasListingsField ? [...previous.asks] : [];
  const bids: PortListingRow[] = appendPage || !hasListingsField ? [...previous.bids] : [];
  const seenIds = new Set<number>([...asks.map((a) => a.listingId), ...bids.map((b) => b.listingId)]);

  for (const item of asArr(root["listings"]) ?? []) {
    const parsed = parseListingRow(item, goodsById, venueLabel, "ask");
    if (!parsed || seenIds.has(parsed.listingId)) continue;
    seenIds.add(parsed.listingId);
    if (parsed.side === "bid") bids.push(parsed);
    else asks.push(parsed);
  }
  for (const item of asArr(root["asks"]) ?? []) {
    const parsed = parseListingRow(item, goodsById, venueLabel, "ask");
    if (parsed && !seenIds.has(parsed.listingId)) {
      seenIds.add(parsed.listingId);
      asks.push(parsed);
    }
  }
  for (const item of asArr(root["bids"]) ?? []) {
    const parsed = parseListingRow(item, goodsById, venueLabel, "bid");
    if (parsed && !seenIds.has(parsed.listingId)) {
      seenIds.add(parsed.listingId);
      bids.push(parsed);
    }
  }

  const quotes: OpenBuyerQuote[] = [];
  const quotesArr = asArr(root["open_quotes"]) ?? asArr(root["quotes"]);
  if (quotesArr) {
    for (const qVal of quotesArr) {
      const q = asObj(qVal);
      if (!q) continue;
      const quoteId = Math.trunc(asNum(q["quote_id"], asNum(q["id"], 0)));
      const listingId = Math.trunc(asNum(q["listing_id"], asNum(q["listing"], 0)));
      const quantity = Math.trunc(asNum(q["quantity"], asNum(q["qty"], 0)));
      if (quoteId <= 0 || listingId <= 0 || quantity <= 0) continue;
      const unitPriceMinor = Math.round(
        asNum(q["unit_price_minor"], asNum(q["execution_price_minor"], 0)),
      );
      const totalMinor = Math.round(asNum(q["total_minor"], unitPriceMinor * quantity));
      quotes.push({ quoteId, listingId, quantity, unitPriceMinor, totalMinor });
    }
  }

  const hullObj = asObj(root["ship"]) ?? asObj(root["hull"]);
  const shipCleared = "ship" in root && root["ship"] === null && !hullObj;
  const parsedStowage =
    parseStowageNode(root["stowage"], goodsById) ??
    (hullObj ? parseStowageNode(hullObj["stowage"], goodsById) : null);
  const stowageCleared =
    shipCleared ||
    ("stowage" in root && root["stowage"] === null) ||
    Boolean(hullObj && "stowage" in hullObj && hullObj["stowage"] === null);
  // Review B-174: Never synthesize phantom 100t hold capacity when `ship: null` or stowage is unhydrated.
  const stowage: StowageSnapshot = parsedStowage
    ? parsedStowage
    : stowageCleared
      ? {
          cargoKg: 0,
          cargoMaxKg: 0,
          cargoL: 0,
          cargoMaxL: 0,
          propellantKg: 0,
          propellantMaxKg: 0,
          provisionsCrewDays: 0,
          provisionsMaxCrewDays: 0,
          cargoLines: [],
          supplyLines: [],
        }
      : previous.stowage;
  const hasAuthoritativeStowage = parsedStowage
    ? true
    : stowageCleared
      ? false
      : Boolean(previous.hasAuthoritativeStowage);

  let berth: BerthGallerySnapshot | null = previous.berth;
  const berthObj = asObj(root["berth"]);
  if (berthObj) {
    const dockedHulls: DockedHullSummary[] = [];
    const dhArr = asArr(berthObj["docked_hulls"]);
    const ownHull = asStr(berthObj["own_hull"]) || null;
    if (dhArr) {
      for (const hVal of dhArr) {
        const h = asObj(hVal);
        if (!h) continue;
        const id = asStr(h["id"]);
        dockedHulls.push({
          id,
          name: asStr(h["name"]),
          mark: asStr(h["mark"]),
          unit: asStr(h["unit"], "dray"),
          captain: asStr(h["captain"]),
          yours: asBool(h["yours"], Boolean(ownHull && id === ownHull)),
        });
      }
    }
    berth = {
      portEntry: asStr(berthObj["port_entry"]) || null,
      dockedCount: Math.trunc(asNum(berthObj["docked_count"], dockedHulls.length)),
      dockedHulls,
      ownHull,
      ownHullName: asStr(berthObj["own_hull_name"]) || null,
      ownHullDockedHere: asBool(berthObj["own_hull_docked_here"], false),
    };
  } else if ("berth" in root && root["berth"] === null) {
    berth = null;
  }

  let simulator: PortTradeSnapshot["simulator"] = previous.simulator;
  const simObj = asObj(root["simulator"]);
  if (simObj) {
    const slots: SimulatorSlotInfo[] = [];
    const sArr = asArr(simObj["slots"]);
    if (sArr) {
      for (const sVal of sArr) {
        const s = asObj(sVal);
        if (!s) continue;
        slots.push({
          index: Math.trunc(asNum(s["index"], 1)),
          team: asStr(s["team"], "red"),
          pilotName: asStr(s["pilot_name"], asStr(s["name"])),
          unit: asStr(s["unit"], "line_tank"),
          seated: asBool(s["seated"], false),
        });
      }
    }
    const tournaments: SimulatorTournamentDrill[] = [];
    const tArr = asArr(simObj["tournaments"]);
    if (tArr) {
      for (const tVal of tArr) {
        const t = asObj(tVal);
        if (!t) continue;
        const leaderboard: SimulatorTournamentRow[] = [];
        const lbArr = asArr(t["leaderboard"]);
        if (lbArr) {
          for (const rVal of lbArr) {
            const r = asObj(rVal);
            if (!r) continue;
            leaderboard.push({
              rank: Math.trunc(asNum(r["rank"], leaderboard.length + 1)),
              pilotName: asStr(r["pilot_name"]),
              hullName: asStr(r["hull_name"]),
              shipClass: asStr(r["ship_class"]),
              score: Math.trunc(asNum(r["score"], 0)),
              ...(asStr(r["medal"]) ? { medal: asStr(r["medal"]) } : {}),
              elapsedMs: Math.trunc(asNum(r["elapsed_ms"], 0)),
              outcome: asStr(r["outcome"]),
              digest: asStr(r["digest"]),
              relayDelayS: Math.trunc(asNum(r["relay_delay_s"], 0)),
            });
          }
        }
        const rawBestScore = t["my_best_score"];
        const rawBestRank = t["my_best_rank"];
        tournaments.push({
          id: asStr(t["id"]),
          title: asStr(t["title"]),
          summary: asStr(t["summary"]),
          mode: asStr(t["mode"], "skirmish"),
          playerUnit: asStr(t["player_unit"], "line_tank"),
          enemyCount: Math.trunc(asNum(t["enemy_count"], 1)),
          targetS: Math.trunc(asNum(t["target_s"], 180)),
          myBestScore: typeof rawBestScore === "number" ? Math.trunc(rawBestScore) : null,
          myBestRank: typeof rawBestRank === "number" ? Math.trunc(rawBestRank) : null,
          ...(asStr(t["my_best_medal"]) ? { myBestMedal: asStr(t["my_best_medal"]) } : {}),
          leaderboard,
        });
      }
    }
    simulator = {
      isShipSim: asBool(simObj["is_ship_sim"], false),
      rigName: asStr(simObj["rig_name"]) || null,
      hullName: asStr(simObj["hull_name"]) || null,
      maxPods: Math.trunc(asNum(simObj["max_pods"], 2)),
      maxAiPerSide: Math.trunc(asNum(simObj["max_ai_per_side"], 6)),
      relayDelayS: Math.trunc(asNum(simObj["relay_delay_s"], 0)),
      relaySummary: asStr(simObj["relay_summary"]) || null,
      activeDrill: asStr(simObj["active_drill"]) || null,
      matchState: asStr(simObj["match_state"], "staging"),
      aiFill: Math.trunc(asNum(simObj["ai_fill"], 0)),
      myTeam: asStr(simObj["my_team"]),
      myUnit: asStr(simObj["my_unit"]).replace("tacsim.unit.", ""),
      slots,
      tournaments,
      lastDebrief: decodeShipSimDebrief(simObj["last_debrief"]),
    };
  } else if ("simulator" in root && root["simulator"] === null) {
    simulator = null;
  }

  let hasMore: boolean;
  let nextAfterId: number | null;
  if ("next_after" in root) {
    const na = root["next_after"];
    if (typeof na === "number" && Number.isFinite(na) && na > 0) {
      hasMore = true;
      nextAfterId = Math.trunc(na);
    } else {
      hasMore = false;
      nextAfterId = null;
    }
  } else {
    const allLoaded = [...asks, ...bids];
    const maxId = allLoaded.reduce((acc, r) => (r.listingId > acc ? r.listingId : acc), 0);
    hasMore = asBool(root["has_more"], false);
    nextAfterId = hasMore && maxId > 0 ? maxId : null;
  }

  let voyage: PortVoyageSnapshot | null = previous.voyage;
  if (hullObj) {
    const vObj = asObj(hullObj["voyage"]);
    if (vObj) {
      const rawStatus = asStr(vObj["status"]);
      const status = rawStatus === "departing" ? "departing" : "under_way";
      const origin = asStr(vObj["origin"]) || null;
      const destination = asStr(vObj["destination"]);
      const leg = Math.trunc(asNum(vObj["leg"], 0));
      const legs = Math.trunc(asNum(vObj["legs"], 0));
      const etaIcDays = asStr(vObj["eta_ic_days"]);
      const etaUtc = asStr(vObj["eta_utc"]) || null;
      const rawReal = vObj["eta_real_seconds"];
      const etaRealSeconds =
        typeof rawReal === "number" && Number.isFinite(rawReal) && rawReal >= 0
          ? Math.trunc(rawReal)
          : null;
      const progressPermille = Math.max(
        0,
        Math.min(1000, Math.trunc(asNum(vObj["progress_permille"], 0))),
      );
      const summary =
        asStr(vObj["summary"]) ||
        (status === "departing"
          ? `Cleared for ${destination}`
          : `→ ${destination}${legs > 0 ? ` (${leg}/${legs})` : ""}${etaIcDays ? ` · ETA ${etaIcDays}d` : ""}${etaUtc ? ` (~${etaUtc})` : ""}`);
      voyage = {
        status,
        origin,
        destination,
        leg,
        legs,
        etaIcDays,
        etaUtc,
        etaRealSeconds,
        progressPermille,
        capturedAtMs: Date.now(),
        summary,
      };
    } else if (asBool(hullObj["docked"], false) || ("voyage" in hullObj && hullObj["voyage"] === null)) {
      voyage = null;
    }
  } else if (shipCleared) {
    voyage = null;
  }

  let marketBulletins: MarketBulletinSnapshot | null = previous.marketBulletins ?? null;
  const mbObj = asObj(root["market_bulletins"]);
  if (mbObj) {
    const byGood: Record<string, PortBulletinQuote[]> = {};
    const rawByGood = asObj(mbObj["by_good"]);
    if (rawByGood) {
      for (const [goodKey, listVal] of Object.entries(rawByGood)) {
        const arr = asArr(listVal);
        if (!arr) continue;
        const quotesForGood: PortBulletinQuote[] = [];
        for (const qVal of arr) {
          const q = asObj(qVal);
          if (!q) continue;
          const venue = asStr(q["venue"]);
          const portId = asStr(q["port_id"], venue);
          const portName = asStr(q["port_name"], portId || venue);
          if (!portName) continue;
          const rawBid = q["best_bid_minor"];
          const bestBidMinor =
            typeof rawBid === "number" && Number.isFinite(rawBid) ? Math.round(rawBid) : null;
          const rawAsk = q["best_ask_minor"];
          const bestAskMinor =
            typeof rawAsk === "number" && Number.isFinite(rawAsk) ? Math.round(rawAsk) : null;
          quotesForGood.push({
            venue: venue || portId,
            portId: portId || venue,
            portName,
            bestBidMinor,
            bestBidText:
              asStr(q["best_bid_text"]) ||
              (bestBidMinor !== null ? formatMinorCredits(bestBidMinor) : null),
            bidQty: Math.max(0, Math.trunc(asNum(q["best_bid_qty"], 0))),
            bestAskMinor,
            bestAskText:
              asStr(q["best_ask_text"]) ||
              (bestAskMinor !== null ? formatMinorCredits(bestAskMinor) : null),
            askQty: Math.max(0, Math.trunc(asNum(q["best_ask_qty"], 0))),
            isCurrentPort: asBool(q["is_current_port"], false),
          });
        }
        if (quotesForGood.length > 0) {
          byGood[goodKey] = quotesForGood;
        }
      }
    }
    marketBulletins = {
      publishedIcDay: Math.max(0, Math.trunc(asNum(mbObj["published_ic_day"], 0))),
      publishedIcSecs: Math.max(0, Math.trunc(asNum(mbObj["published_ic_secs"], 0))),
      ageIcHours: Math.max(0, Math.trunc(asNum(mbObj["age_ic_hours"], 0))),
      cadence: asStr(mbObj["cadence"], "daily"),
      byGood,
    };
  } else if ("market_bulletins" in root && root["market_bulletins"] === null) {
    marketBulletins = null;
  }

  let locker: PortLockerSnapshot | null = previous.locker ?? null;
  const lkObj = asObj(root["locker"]);
  if (lkObj) {
    const lkItems: CargoLine[] = [];
    const lkArr = asArr(lkObj["items"]);
    if (lkArr) {
      for (const lnVal of lkArr) {
        const parsed = parseStowageItem(lnVal, goodsById, false);
        if (parsed) lkItems.push(parsed);
      }
    }
    const rawLkVault = lkObj["vault_id"];
    const lkVaultId =
      typeof rawLkVault === "number" && Number.isFinite(rawLkVault) && rawLkVault > 0
        ? Math.trunc(rawLkVault)
        : null;
    locker = {
      open: asBool(lkObj["open"], false),
      venue: asStr(lkObj["venue"], venueId),
      vaultId: lkVaultId,
      massKg: Math.max(0, asNum(lkObj["mass_kg"], 0)),
      massLimitKg: Math.max(1, asNum(lkObj["mass_limit_kg"], 20_000)),
      volumeL: Math.max(0, asNum(lkObj["volume_l"], 0)),
      volumeLimitL: Math.max(1, asNum(lkObj["volume_limit_l"], 40_000)),
      rateMinor: Math.max(0, Math.trunc(asNum(lkObj["rate_minor"], 0))),
      rateText: asStr(lkObj["rate_text"], "0.00cr"),
      arrearsMinor: Math.max(0, Math.trunc(asNum(lkObj["arrears_minor"], 0))),
      arrearsText: asStr(lkObj["arrears_text"], "0.00cr"),
      items: lkItems,
    };
  } else if ("locker" in root && root["locker"] === null) {
    locker = null;
  }

  return {
    venueId,
    venueLabel,
    portName,
    creditsMinor,
    creditsText,
    hasCreditBalance,
    asks,
    bids,
    hasMore,
    nextAfterId,
    quotes,
    stowage,
    hasAuthoritativeStowage,
    hullId: hullObj
      ? asStr(hullObj["hull_id"]) || previous.hullId
      : shipCleared
        ? null
        : previous.hullId,
    hullName: hullObj
      ? asStr(hullObj["hull_name"], asStr(hullObj["name"])) || previous.hullName
      : shipCleared
        ? null
        : previous.hullName,
    hullClass: hullObj
      ? asStr(hullObj["class"], asStr(hullObj["hull_class"])) || (previous.hullClass ?? null)
      : shipCleared
        ? null
        : (previous.hullClass ?? null),
    hullUnit: hullObj
      ? asStr(hullObj["unit"]) || (previous.hullUnit ?? null)
      : shipCleared
        ? null
        : (previous.hullUnit ?? null),
    hullDocked: hullObj ? asBool(hullObj["docked"], previous.hullDocked) : shipCleared ? false : previous.hullDocked,
    hullPort: hullObj
      ? asStr(hullObj["port"]) || null
      : shipCleared
        ? null
        : previous.hullPort,
    voyage,
    berth,
    marketBulletins,
    locker,
    simulator,
  };
}

/**
 * Computes exact remaining hold/tank/locker capacity in units for a listing (may be 0 when full).
 */
export function computeRemainingFitUnits(
  row: PortListingRow,
  goodsById: ReadonlyMap<string, GoodItemDef>,
  stowage: StowageSnapshot,
): number | null {
  const good =
    goodsById.get(row.goodId) ?? goodsById.get(row.goodId.replace(/^tacsim:/i, ""));
  if (!good) return null;
  if (good.stowage === "stow.propellant") {
    const remKg = Math.max(0, stowage.propellantMaxKg - stowage.propellantKg);
    return good.massKgPerUnit > 0 ? Math.floor(remKg / good.massKgPerUnit) : 0;
  }
  if (good.stowage === "stow.provisions") {
    return Math.max(0, Math.floor(stowage.provisionsMaxCrewDays - stowage.provisionsCrewDays));
  }
  const remKg = Math.max(0, stowage.cargoMaxKg - stowage.cargoKg);
  const remL = Math.max(0, stowage.cargoMaxL - stowage.cargoL);
  const byMass = good.massKgPerUnit > 0 ? Math.floor(remKg / good.massKgPerUnit) : Number.MAX_SAFE_INTEGER;
  const byVol = good.volumeLPerUnit > 0 ? Math.floor(remL / good.volumeLPerUnit) : Number.MAX_SAFE_INTEGER;
  const cap = Math.min(byMass, byVol);
  return Number.isFinite(cap) && cap < Number.MAX_SAFE_INTEGER ? Math.max(0, cap) : null;
}

/** A part is held as its own lot and never loose (the server's `PART_PREFIX`). */
export function isPartGood(good: string): boolean {
  return canonicalCargoGoodSlug(good).startsWith("tacsim.part.");
}

/**
 * Returns daily published public port quotes for a commodity, sorted highest bid first
 * then lowest ask, then port name.
 */
export function getBulletinQuotesForGood(
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  goodId: string | null | undefined,
): PortBulletinQuote[] {
  const byGood = trade?.marketBulletins?.byGood;
  if (!byGood || !goodId) return [];
  const trimmed = goodId.trim();
  const stripped = trimmed.replace(/^tacsim:/i, "");
  const raw =
    byGood[trimmed] ??
    byGood[stripped] ??
    byGood[canonicalCargoGoodSlug(trimmed)] ??
    null;
  if (!raw || raw.length === 0) return [];
  return [...raw].sort((a, b) => {
    const bidA = a.bestBidMinor ?? -1;
    const bidB = b.bestBidMinor ?? -1;
    if (bidA !== bidB) return bidB - bidA;
    const askA = a.bestAskMinor ?? Number.MAX_SAFE_INTEGER;
    const askB = b.bestAskMinor ?? Number.MAX_SAFE_INTEGER;
    if (askA !== askB) return askA - askB;
    return a.portName.localeCompare(b.portName);
  });
}

/** The port whose bid pays the most for `qty` units: for one unit, the highest bid. */
export function getBestBulletinBid(
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  goodId: string | null | undefined,
  excludeCurrentPort = true,
  qty = 1,
): PortBulletinQuote | null {
  const quotes = getBulletinQuotesForGood(trade, goodId);
  return bestPaying(excludeCurrentPort ? quotes.filter((q) => !q.isCurrentPort) : quotes, qty, quotedBid);
}

/** What `qty` units fetch at the port that pays the most for them, no more of them than it wants. */
export function bulletinSaleValueMinor(
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  goodId: string,
  qty: number,
): number {
  const best = getBestBulletinBid(trade, goodId, false, qty);
  return best ? priceFromBook([quotedBid(best)], qty).totalMinor : 0;
}

export interface SmartVendorQuickBuyResult {
  qty: number;
  isTopUp: boolean;
  capacityFull: boolean;
  affordableLimited: boolean;
}

/**
 * Computes a safe 1-click vendor buy quantity clamped against live remaining tankage,
 * provisions locker, cargo hold mass/volume, listing stock, and liquid credits.
 */
export function computeSmartVendorQuickBuy(
  row: PortListingRow,
  goodSlug: string,
  desiredQty: number,
  isQuestTarget: boolean,
  goodsById: ReadonlyMap<string, GoodItemDef>,
  stowage: StowageSnapshot,
  creditsMinor: number,
): SmartVendorQuickBuyResult {
  if (row.quantity <= 0 || desiredQty <= 0) {
    return { qty: 0, isTopUp: false, capacityFull: false, affordableLimited: false };
  }
  const slug = goodSlug.replace(/^tacsim:/i, "").trim().toLowerCase();
  const good =
    goodsById.get(row.goodId) ??
    goodsById.get(row.goodId.replace(/^tacsim:/i, "")) ??
    goodsById.get(slug);

  let remaining = row.quantity;
  let isTopUp = false;
  let targetAdd = desiredQty;

  if (slug === "propellant" || good?.stowage === "stow.propellant") {
    const haveT = Math.floor(Math.max(0, stowage.propellantKg) / 1000);
    const maxT = Math.floor(Math.max(0, stowage.propellantMaxKg) / 1000);
    remaining = maxT > 0 ? Math.max(0, maxT - haveT) : row.quantity;
    if (remaining <= 0) {
      return { qty: 0, isTopUp: false, capacityFull: true, affordableLimited: false };
    }
    if (!isQuestTarget && haveT > 0) {
      isTopUp = true;
      targetAdd = haveT < desiredQty ? desiredQty - haveT : remaining;
    }
  } else if (slug === "provisions" || good?.stowage === "stow.provisions") {
    const haveD = Math.max(0, Math.floor(stowage.provisionsCrewDays));
    const maxD = Math.max(0, Math.floor(stowage.provisionsMaxCrewDays));
    remaining = maxD > 0 ? Math.max(0, maxD - haveD) : row.quantity;
    if (remaining <= 0) {
      return { qty: 0, isTopUp: false, capacityFull: true, affordableLimited: false };
    }
    if (!isQuestTarget && haveD > 0) {
      isTopUp = true;
      targetAdd = haveD < desiredQty ? desiredQty - haveD : remaining;
    }
  } else {
    const remKg = Math.max(0, stowage.cargoMaxKg - stowage.cargoKg);
    const remL = Math.max(0, stowage.cargoMaxL - stowage.cargoL);
    const massPerUnit = good && good.massKgPerUnit > 0 ? good.massKgPerUnit : 1000;
    const byMass = stowage.cargoMaxKg > 0 ? Math.floor(remKg / massPerUnit) : row.quantity;
    const byVol =
      good && good.volumeLPerUnit > 0 && stowage.cargoMaxL > 0
        ? Math.floor(remL / good.volumeLPerUnit)
        : byMass;
    remaining = Math.max(0, Math.min(byMass, byVol));
    if (remaining <= 0) {
      return { qty: 0, isTopUp: false, capacityFull: true, affordableLimited: false };
    }
  }

  let qty = Math.min(targetAdd, remaining, row.quantity);
  let affordableLimited = false;
  if (row.unitPriceMinor > 0 && Number.isFinite(creditsMinor) && creditsMinor >= 0) {
    const maxAfford = Math.floor(creditsMinor / row.unitPriceMinor);
    if (maxAfford < qty) {
      qty = Math.max(0, maxAfford);
      affordableLimited = true;
    }
  }
  return { qty, isTopUp, capacityFull: false, affordableLimited };
}

export function formatOneClickAtomicBuyCommand(row: PortListingRow, quantity: number): string | null {
  if (row.listingId <= 0 || row.unitPriceMinor <= 0) return null;
  const qty = Math.max(1, Math.min(row.quantity || quantity, Math.trunc(quantity)));
  const maxTotal = row.unitPriceMinor * qty;
  return `+market/buy #${row.listingId}=${qty} go max=${maxTotal}`;
}

export function beginOneClickBuy(
  row: PortListingRow,
  quantity: number,
  nowMs: number,
  existingQuotes: ReadonlyArray<Pick<OpenBuyerQuote, "quoteId">> = [],
): { quoteCommand: string; latch: PendingQuoteLatch } | null {
  if (row.listingId <= 0 || row.unitPriceMinor <= 0) return null;
  const qty = Math.max(1, Math.min(row.quantity || quantity, Math.trunc(quantity)));
  return {
    quoteCommand: `+market/quote ${row.listingId}=${qty}`,
    latch: {
      listingId: row.listingId,
      quantity: qty,
      maxUnitPriceMinor: row.unitPriceMinor,
      maxTotalMinor: row.unitPriceMinor * qty,
      preExistingQuoteIds: new Set(existingQuotes.map((q) => q.quoteId)),
      requestedAtMs: nowMs,
    },
  };
}

export function resolvePendingQuoteFromFeed(
  snapshot: PortTradeSnapshot,
  latch: PendingQuoteLatch | null,
  nowMs: number,
): { acceptCommand: string | null; priceWarning: string | null; clearLatch: boolean } {
  if (!latch) return { acceptCommand: null, priceWarning: null, clearLatch: false };
  if (nowMs - latch.requestedAtMs > 12_000) {
    return { acceptCommand: null, priceWarning: null, clearLatch: true };
  }

  const freshMatches = snapshot.quotes.filter(
    (q) =>
      !latch.preExistingQuoteIds.has(q.quoteId) &&
      q.listingId === latch.listingId &&
      q.quantity === latch.quantity,
  );
  if (freshMatches.length === 0) {
    return { acceptCommand: null, priceWarning: null, clearLatch: false };
  }

  const matched = freshMatches.reduce((best, q) => (q.quoteId > best.quoteId ? q : best));
  const authorizedMaxTotal =
    typeof latch.maxTotalMinor === "number" && Number.isFinite(latch.maxTotalMinor)
      ? latch.maxTotalMinor
      : latch.maxUnitPriceMinor * latch.quantity;

  if (
    matched.unitPriceMinor <= 0 ||
    matched.totalMinor <= 0 ||
    matched.unitPriceMinor > latch.maxUnitPriceMinor ||
    matched.totalMinor > authorizedMaxTotal
  ) {
    return {
      acceptCommand: null,
      priceWarning: `Quote #${matched.quoteId} moved to ${formatMinorCredits(matched.unitPriceMinor)} (total ${formatMinorCredits(matched.totalMinor)}, above authorized ${formatMinorCredits(authorizedMaxTotal)}) — review before accepting.`,
      clearLatch: true,
    };
  }

  return {
    acceptCommand: `+market/accept ${matched.quoteId}`,
    priceWarning: null,
    clearLatch: true,
  };
}

export function formatOneClickSellCommand(
  listingId: number,
  quantity: number,
  sellAll = false,
  fromVaultId?: number | null,
): string {
  const base = sellAll
    ? `+market/sell ${listingId}=all`
    : `+market/sell ${listingId}=${Math.max(1, Math.trunc(quantity))}`;
  if (typeof fromVaultId === "number" && Number.isFinite(fromVaultId) && Math.trunc(fromVaultId) > 0) {
    return `${base} from=${Math.trunc(fromVaultId)}`;
  }
  return base;
}

export type OrbitalFlipBurnPhase = "departing" | "accel" | "flip" | "brake" | "approach";

export interface OrbitalFlipBurnTelemetry {
  phase: OrbitalFlipBurnPhase;
  label: string;
  shortTag: string;
  /** Ship exterior yaw in degrees (0 = nose prograde, 180 = nose retrograde for braking burn). */
  yawDeg: number;
  /** Fusion drive plume intensity multiplier (throttled down through the 50% turnover flip). */
  plumeScale: number;
}

/**
 * Classifies a corridor voyage's brachistochrone flip-and-burn flight phase from normalized
 * progress `[0, 1]` (Wave 169):
 *   - `departing`: clearing station berth
 *   - `accel` (`[0.00, 0.47)`): acceleration torch burn prograde (`0 deg` yaw)
 *   - `flip` (`[0.47, 0.53)`): midpoint 180 deg turnover, torch throttled down
 *   - `brake` (`[0.53, 0.90)`): deceleration torch burn retrograde (`180 deg` yaw)
 *   - `approach` (`[0.90, 1.00]`): final braking approach to destination station (`180 deg` yaw)
 */
export function classifyFlipBurnPhase(
  isDeparting: boolean,
  progress01: number,
): OrbitalFlipBurnTelemetry {
  const p = Number.isFinite(progress01) ? Math.max(0, Math.min(1, progress01)) : 0;
  if (isDeparting) {
    return {
      phase: "departing",
      label: "Clearing station",
      shortTag: "Clearing berth".toUpperCase(),
      yawDeg: 0,
      plumeScale: 1.28,
    };
  }
  if (p < 0.47) {
    return {
      phase: "accel",
      label: "Accel burn",
      shortTag: "Accel burn".toUpperCase(),
      yawDeg: 0,
      plumeScale: 0.96,
    };
  }
  if (p < 0.53) {
    const t = (p - 0.47) / 0.06;
    const smooth = t * t * (3 - 2 * t);
    // Dip fusion plume cleanly at exact 50% midpoint turnover (t = 0.5).
    const distFromMid = Math.abs(t - 0.5) * 2;
    return {
      phase: "flip",
      label: "Flip turnover",
      shortTag: "Flip turnover".toUpperCase(),
      yawDeg: Math.round(smooth * 180 * 10) / 10,
      plumeScale: 0.2 + distFromMid * 0.65,
    };
  }
  if (p < 0.9) {
    return {
      phase: "brake",
      label: "Braking burn",
      shortTag: "Braking burn".toUpperCase(),
      yawDeg: 180,
      plumeScale: 1.04,
    };
  }
  return {
    phase: "approach",
    label: "Final approach",
    shortTag: "Final approach".toUpperCase(),
    yawDeg: 180,
    plumeScale: 0.58,
  };
}

export interface FlipBurnCountdown {
  label: string;
  secondsToFlip: number | null;
  stage: "before_flip" | "flip" | "after_flip";
}

/**
 * Wave 210: Computes the remaining real-time countdown to the 50% brachistochrone
 * midpoint flip turnover during an underway interplanetary transit.
 */
export function computeFlipBurnCountdown(
  progress01: number,
  remainingRealSeconds: number | null | undefined,
): FlipBurnCountdown {
  const p = Number.isFinite(progress01) ? Math.max(0, Math.min(1, progress01)) : 0;
  if (p < 0.47) {
    if (
      typeof remainingRealSeconds === "number" &&
      Number.isFinite(remainingRealSeconds) &&
      remainingRealSeconds > 0
    ) {
      const fracToFlip = Math.max(0, 0.5 - p);
      const fracRem = Math.max(0.01, 1 - p);
      const secs = Math.max(0, Math.round(remainingRealSeconds * (fracToFlip / fracRem)));
      if (secs > 0) {
        return {
          label: `Flip in ${formatVoyageRealCountdown(secs)}`,
          secondsToFlip: secs,
          stage: "before_flip",
        };
      }
    }
    const pctToFlip = Math.max(1, Math.round((0.5 - p) * 100));
    return {
      label: `Flip in ${pctToFlip}%`,
      secondsToFlip: null,
      stage: "before_flip",
    };
  }
  if (p <= 0.53) {
    return { label: "Flip Now", secondsToFlip: 0, stage: "flip" };
  }
  if (p < 0.9) {
    return { label: "Decel Burn", secondsToFlip: null, stage: "after_flip" };
  }
  return { label: "Final Approach", secondsToFlip: null, stage: "after_flip" };
}

export function canonicalCargoGoodSlug(raw: string | null | undefined): string {
  if (!raw) return "";
  const cleaned = raw
    .trim()
    .toLowerCase()
    .replace(/^tacsim:/, "")
    .replace(/,.*$/, "")
    .replace(/[\s-]+/g, "_");
  if (cleaned === "metal_concentrate" || cleaned === "refined_metals") return "metals";
  if (cleaned === "water_ice") return "volatiles";
  if (cleaned === "yard_fittings") return "industrial_parts";
  if (cleaned === "structural_alloy_stock") return "structural_alloys";
  if (cleaned === "reaction_mass") return "propellant";
  if (cleaned === "voyage_provisions") return "provisions";
  if (cleaned === "carbon_billet") return "carbon_feedstock";
  if (cleaned === "space_torpedoes") return "torpedo";
  if (cleaned === "spinal_gun_rounds") return "spinal_round";
  if (cleaned === "point_defense_rounds") return "pd_box";
  if (cleaned === "relay_blanks") return "relay_blank";
  if (cleaned === "30_mm_ap_rounds") return "ammo_ap_30";
  if (cleaned === "7.62_mm_ball") return "ammo_ball_762";
  if (cleaned === "105_mm_he_rounds") return "ammo_he_105";
  if (cleaned === "anti_armor_missiles") return "ammo_missile";
  return cleaned;
}

export interface DestinationCargoPayout {
  destLabel: string;
  totalTonnes: number;
  estGrossMinor: number;
  itemSummary: string;
}

export function findBulletinBidForPort(
  marketBulletins: MarketBulletinSnapshot | null | undefined,
  destPort: string,
  goodSlug: string,
): { bidMinor: number; bidQty: number; portName: string } | null {
  if (!marketBulletins?.byGood) return null;
  const want = canonicalCargoGoodSlug(goodSlug);
  const rows =
    marketBulletins.byGood[want] ??
    marketBulletins.byGood[goodSlug.trim().toLowerCase()] ??
    null;
  if (!rows || rows.length === 0) return null;
  const needle = destPort.trim().toLowerCase();
  const canonDest = resolveCanonicalVenuePortId(needle);
  let best: { bidMinor: number; bidQty: number; portName: string } | null = null;
  for (const q of rows) {
    if (q.bestBidMinor === null || q.bestBidMinor <= 0 || q.bidQty <= 0) continue;
    const pid = (q.portId || "").trim().toLowerCase();
    const ven = (q.venue || "").trim().toLowerCase();
    const pnm = (q.portName || "").trim().toLowerCase();
    const match =
      pid === needle ||
      ven === needle ||
      pnm === needle ||
      (canonDest.length > 0 && (pid === canonDest || ven === canonDest)) ||
      (pid.length > 0 && needle.includes(pid)) ||
      (pnm.length > 0 && pnm.includes(needle)) ||
      (needle === "phobos" && (pid === "stickney" || pnm.includes("stickney")));
    if (match && (!best || q.bestBidMinor > best.bidMinor)) {
      best = { bidMinor: q.bestBidMinor, bidQty: q.bidQty, portName: q.portName || destPort };
    }
  }
  return best;
}

/**
 * Wave 173 + Wave C: Estimates destination payout for commercial corridor cargo currently
 * stowed in the hold, preferring live Daily Port Bulletin bids for the destination port
 * when available and falling back to Corridor reference bids for Stickney / Ceres.
 */
export function estimateDestinationCargoPayout(
  destPort: string | null | undefined,
  stowage: StowageSnapshot,
  marketBulletins?: MarketBulletinSnapshot | null,
): DestinationCargoPayout | null {
  if (!destPort) return null;
  const d = destPort.trim().toLowerCase();
  const isStickney = d === "stickney" || d.includes("stickney") || d === "phobos";
  const isCeres = d === "ceres" || d.includes("ceres") || d.includes("freeport");
  const hasBulletins = Boolean(marketBulletins?.byGood && Object.keys(marketBulletins.byGood).length > 0);
  if (!isStickney && !isCeres && !hasBulletins) return null;

  let destLabel = isStickney ? "Stickney Yards" : isCeres ? "Ceres Freeport" : destPort.trim();
  const cargoLines = stowage.cargoLines ?? [];
  if (cargoLines.length === 0) return null;

  const heldBySlug = new Map<string, { qty: number; name: string }>();
  for (const line of cargoLines) {
    const qty = Math.floor(line.qty);
    if (!Number.isFinite(qty) || qty <= 0) continue;
    const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (!slug || slug === "propellant" || slug === "provisions") continue;
    const prev = heldBySlug.get(slug);
    const displayName =
      slug === "metals"
        ? "Metals"
        : slug === "volatiles"
          ? "Water Ice"
          : slug === "industrial_parts"
            ? "Yard Fittings"
            : slug === "structural_alloys"
              ? "Alloys"
              : slug === "carbon_ore"
                ? "Carbon Ore"
                : slug === "metal_ore"
                  ? "Metal Ore"
                  : slug === "ice_ore"
                    ? "Ice Ore"
                    : slug === "strategic_ore"
                      ? "Strategic Ore"
                      : line.label || slug;
    heldBySlug.set(slug, { qty: (prev?.qty ?? 0) + qty, name: prev?.name || displayName });
  }

  let totalTonnes = 0;
  let estGrossMinor = 0;
  const parts: Array<{ gross: number; text: string }> = [];
  for (const [slug, info] of heldBySlug.entries()) {
    let refBidMinor = 0;
    let sellableQty = info.qty;
    const bMatch = findBulletinBidForPort(marketBulletins, destPort, slug);
    if (bMatch) {
      refBidMinor = bMatch.bidMinor;
      // Review B-80: Cap valued quantity by destination bulletin `bid_qty`.
      if (bMatch.bidQty > 0) {
        sellableQty = Math.min(info.qty, bMatch.bidQty);
      }
      if (bMatch.portName) destLabel = bMatch.portName;
    } else if (!hasBulletins && isStickney) {
      if (slug === "metals") refBidMinor = 28000;
      else if (slug === "volatiles") refBidMinor = 15000;
      else if (slug === "strategic_ore") refBidMinor = 70000;
      else if (slug === "carbon_ore") refBidMinor = 6000;
    } else if (!hasBulletins && isCeres) {
      if (slug === "industrial_parts") refBidMinor = 60000;
      else if (slug === "structural_alloys") refBidMinor = 45000;
      else if (slug === "strategic_ore") refBidMinor = 60000;
      else if (slug === "metal_ore") refBidMinor = 7000;
      else if (slug === "carbon_ore") refBidMinor = 5000;
      else if (slug === "ice_ore") refBidMinor = 3500;
    }
    if (refBidMinor <= 0 || sellableQty <= 0) continue;
    const gross = sellableQty * refBidMinor;
    totalTonnes += sellableQty;
    estGrossMinor += gross;
    parts.push({ gross, text: `${sellableQty}t ${info.name}` });
  }
  if (totalTonnes <= 0 || estGrossMinor <= 0) return null;

  parts.sort((a, b) => b.gross - a.gross);
  return {
    destLabel,
    totalTonnes,
    estGrossMinor,
    itemSummary: parts.map((p) => p.text).join(" + "),
  };
}

const MAJOR_PAYOUT_PORTS = ["ceres", "stickney", "luna", "deimos", "isidis", "titan"] as const;

export interface BestDestinationCargoPayout {
  portId: string;
  payout: DestinationCargoPayout;
}

/**
 * Wave LV: Evaluates stowed commercial & mined cargo across all 5 major corridor ports
 * (preferring live Daily Port Bulletin bids) and returns the highest-grossing port.
 */
export function estimateBestDestinationCargoPayout(
  stowage: StowageSnapshot | null | undefined,
  marketBulletins?: MarketBulletinSnapshot | null,
): BestDestinationCargoPayout | null {
  if (!stowage) return null;
  let best: BestDestinationCargoPayout | null = null;
  for (const portId of MAJOR_PAYOUT_PORTS) {
    const payout = estimateDestinationCargoPayout(portId, stowage, marketBulletins);
    if (!payout) continue;
    if (!best || payout.estGrossMinor > best.payout.estGrossMinor) {
      best = { portId, payout };
    }
  }
  return best;
}

export interface DockedTurnaroundItem {
  slug: "propellant" | "provisions";
  haveQty: number;
  targetQty: number;
  missingQty: number;
  buyQty: number;
  unit: "t" | "d";
  ask: PortListingRow | null;
  costMinor: number;
  costText: string;
  buyCommand: string | null;
}

export interface DockedTurnaroundPlan {
  fuel: DockedTurnaroundItem;
  stores: DockedTurnaroundItem;
  bothReady: boolean;
  canBuyAll: boolean;
  totalCostMinor: number;
  totalCostText: string;
}

/**
 * Wave C (P2/P3): Computes an actionable 1-click docked turnaround plan for topping up
 * Reaction Tank propellant and Crew Provisions against either a specific route target
 * or standard full-tank / 30d turnaround targets, producing atomic `+market/buy` commands.
 */
export function computeDockedTurnaroundPlan(params: {
  asks: readonly PortListingRow[];
  goodsById: ReadonlyMap<string, GoodItemDef>;
  stowage: StowageSnapshot;
  creditsMinor: number;
  targetFuelTonnes?: number | null;
  targetStoresDays?: number | null;
}): DockedTurnaroundPlan {
  const { asks, goodsById, stowage, creditsMinor, targetFuelTonnes, targetStoresDays } = params;
  const maxTankT = Math.max(1, Math.floor(Math.max(0, stowage.propellantMaxKg ?? 80_000) / 1000));
  const maxStoresD = Math.max(1, Math.floor(Math.max(0, stowage.provisionsMaxCrewDays ?? 120)));
  const haveFuelT = Math.floor(Math.max(0, stowage.propellantKg ?? 0) / 1000);
  const haveStoresD = Math.max(0, Math.floor(stowage.provisionsCrewDays ?? 0));

  const wantFuelT =
    typeof targetFuelTonnes === "number" && targetFuelTonnes > 0
      ? Math.min(maxTankT, Math.ceil(targetFuelTonnes))
      : maxTankT;
  const wantStoresD =
    typeof targetStoresDays === "number" && targetStoresDays > 0
      ? Math.min(maxStoresD, Math.ceil(targetStoresDays))
      : Math.min(maxStoresD, 30);

  const missingFuelT = Math.max(0, wantFuelT - haveFuelT);
  const missingStoresD = Math.max(0, wantStoresD - haveStoresD);

  const buildItem = (
    slug: "propellant" | "provisions",
    unit: "t" | "d",
    haveQty: number,
    targetQty: number,
    missingQty: number,
  ): DockedTurnaroundItem => {
    const base: DockedTurnaroundItem = {
      slug,
      haveQty,
      targetQty,
      missingQty,
      buyQty: 0,
      unit,
      ask: null,
      costMinor: 0,
      costText: "0.00cr",
      buyCommand: null,
    };
    if (missingQty <= 0) return base;
    const ask = pickCheapestVendorAsk(asks, slug);
    if (!ask) return base;
    const res = computeSmartVendorQuickBuy(ask, slug, targetQty, false, goodsById, stowage, creditsMinor);
    if (res.qty <= 0) return { ...base, ask };
    const costMinor = ask.unitPriceMinor * res.qty;
    return {
      ...base,
      ask,
      buyQty: res.qty,
      costMinor,
      costText: `${(costMinor / 100).toFixed(2)}cr`,
      buyCommand: `+market/buy #${ask.listingId}=${res.qty} go max=${costMinor}`,
    };
  };

  const fuel = buildItem("propellant", "t", haveFuelT, wantFuelT, missingFuelT);
  const stores = buildItem("provisions", "d", haveStoresD, wantStoresD, missingStoresD);
  const totalCostMinor = fuel.costMinor + stores.costMinor;
  const canBuyAll =
    Boolean(fuel.buyCommand) &&
    Boolean(stores.buyCommand) &&
    (!Number.isFinite(creditsMinor) || creditsMinor < 0 || totalCostMinor <= creditsMinor);

  return {
    fuel,
    stores,
    bothReady: missingFuelT <= 0 && missingStoresD <= 0,
    canBuyAll,
    totalCostMinor,
    totalCostText: `${(totalCostMinor / 100).toFixed(2)}cr`,
  };
}

export type TradeStateDeltaKind = "credits" | "cargo" | "propellant" | "provisions";

export interface TradeStateDelta {
  id: string;
  kind: TradeStateDeltaKind;
  text: string;
  positive: boolean;
  expiresAtMs: number;
}

/**
 * Wave D (P5): Computes human-readable in-world floating delta chips when `port.trade` updates
 * after initial hydration (credits spent/earned, cargo lots added/sold, fuel/provisions topped up).
 */
export function computeTradeStateDeltas(
  prev: PortTradeSnapshot,
  next: PortTradeSnapshot,
  nowMs = Date.now(),
  ttlMs = 4200,
): TradeStateDelta[] {
  const out: TradeStateDelta[] = [];
  const expiresAtMs = nowMs + ttlMs;
  let seq = 0;

  if (prev.creditsMinor !== next.creditsMinor) {
    const diff = next.creditsMinor - prev.creditsMinor;
    const sign = diff > 0 ? "+" : "-";
    const cr = (Math.abs(diff) / 100).toLocaleString("en-US", {
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    });
    out.push({
      id: `delta-${nowMs}-${++seq}`,
      kind: "credits",
      text: `${sign}${cr}cr`,
      positive: diff > 0,
      expiresAtMs,
    });
  }

  const prevTankT = Math.floor(Math.max(0, prev.stowage?.propellantKg ?? 0) / 1000);
  const nextTankT = Math.floor(Math.max(0, next.stowage?.propellantKg ?? 0) / 1000);
  if (prevTankT !== nextTankT) {
    const diff = nextTankT - prevTankT;
    out.push({
      id: `delta-${nowMs}-${++seq}`,
      kind: "propellant",
      text: `${diff > 0 ? "+" : "-"}${Math.abs(diff)}t Propellant`,
      positive: diff > 0,
      expiresAtMs,
    });
  }

  const prevStoresD = Math.max(0, Math.floor(prev.stowage?.provisionsCrewDays ?? 0));
  const nextStoresD = Math.max(0, Math.floor(next.stowage?.provisionsCrewDays ?? 0));
  if (prevStoresD !== nextStoresD) {
    const diff = nextStoresD - prevStoresD;
    out.push({
      id: `delta-${nowMs}-${++seq}`,
      kind: "provisions",
      text: `${diff > 0 ? "+" : "-"}${Math.abs(diff)}d Provisions`,
      positive: diff > 0,
      expiresAtMs,
    });
  }

  const mapCargo = (lines: readonly CargoLine[] | undefined) => {
    const m = new Map<string, { qty: number; label: string; unit: string }>();
    for (const line of lines ?? []) {
      if (!line || line.qty <= 0) continue;
      const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
      if (!slug || slug === "propellant" || slug === "provisions") continue;
      const existing = m.get(slug);
      m.set(slug, {
        qty: (existing?.qty ?? 0) + Math.floor(line.qty),
        label: existing?.label || line.label || line.good,
        unit: existing?.unit || line.unit || "t",
      });
    }
    return m;
  };

  const prevMap = mapCargo(prev.stowage?.cargoLines);
  const nextMap = mapCargo(next.stowage?.cargoLines);
  for (const [slug, info] of nextMap.entries()) {
    const prevQty = prevMap.get(slug)?.qty ?? 0;
    const diff = info.qty - prevQty;
    if (diff !== 0) {
      out.push({
        id: `delta-${nowMs}-${++seq}`,
        kind: "cargo",
        text: `${diff > 0 ? "+" : "-"}${Math.abs(diff)}${info.unit} ${info.label}`,
        positive: diff > 0,
        expiresAtMs,
      });
    }
  }
  for (const [slug, info] of prevMap.entries()) {
    if (nextMap.has(slug) || info.qty <= 0) continue;
    out.push({
      id: `delta-${nowMs}-${++seq}`,
      kind: "cargo",
      text: `-${info.qty}${info.unit} ${info.label}`,
      positive: false,
      expiresAtMs,
    });
  }

  return out;
}

/**
 * Wave 175: Picks the cheapest in-stock port ask for a canonical commodity slug. The caller sets the
 * amount, so a lot that is sold only whole is passed over.
 */
export function pickCheapestVendorAsk(
  asks: readonly PortListingRow[],
  wantSlug: string,
): PortListingRow | null {
  const target = canonicalCargoGoodSlug(wantSlug);
  if (!target || asks.length === 0) return null;
  let best: PortListingRow | null = null;
  for (const ask of asks) {
    if (ask.side !== "ask" || ask.soldWhole || ask.quantity <= 0 || ask.unitPriceMinor <= 0) continue;
    const slug = canonicalCargoGoodSlug(ask.goodId) || canonicalCargoGoodSlug(ask.itemName);
    if (slug !== target) continue;
    if (
      !best ||
      ask.unitPriceMinor < best.unitPriceMinor ||
      (ask.unitPriceMinor === best.unitPriceMinor && ask.listingId < best.listingId)
    ) {
      best = ask;
    }
  }
  return best;
}

export function formatRealTransitDuration(icSeconds: number, icRate = 24): string {
  if (!Number.isFinite(icSeconds) || icSeconds <= 0) return "";
  const rate = icRate > 0 ? icRate : 24;
  const realSec = Math.max(60, Math.round(icSeconds / rate));
  const totalMin = Math.round(realSec / 60);
  const hours = Math.floor(totalMin / 60);
  const mins = totalMin % 60;
  if (hours <= 0) return `~${Math.max(1, mins)}m real`;
  if (mins === 0) return `~${hours}h real`;
  return `~${hours}h ${String(mins).padStart(2, "0")}m real`;
}

export function suggestUniqueHullName(seed = Date.now()): string {
  const prefixes = ["Drift", "Quiet", "Cinder", "Pale", "Copper", "Vesta", "Tether", "Iron"];
  const nouns = ["Lantern", "Kestrel", "Barge", "Moth", "Spindle", "Compass", "Anchor", "Cairn"];
  const n = Math.abs(Math.trunc(seed));
  const p = prefixes[n % prefixes.length] ?? "Drift";
  const noun = nouns[Math.floor(n / 13) % nouns.length] ?? "Lantern";
  const num = (n % 89) + 10;
  return `${p} ${noun} ${num}`;
}

const NPC_ADDRESS_STOPWORDS = new Set([
  "the",
  "a",
  "an",
  "of",
  "and",
  "dr",
  "mr",
  "ms",
  "mrs",
  "miss",
  "sir",
  "lady",
  "lord",
  "capt",
  "captain",
  "chief",
  "officer",
  "clerk",
  "steward",
  "pilot",
  "doctor",
  "master",
  "old",
  "young",
  "other",
]);

function primaryActorName(raw: string): string {
  const semi = raw.indexOf(";");
  return (semi >= 0 ? raw.slice(0, semi) : raw).trim();
}

function extractQuotedNickname(primary: string): string {
  for (let i = 0; i < primary.length; i++) {
    const ch = primary[i];
    if (ch !== '"' && ch !== "'") continue;
    const close = primary.indexOf(ch, i + 1);
    if (close > i + 1) {
      const nick = primary.slice(i + 1, close).trim();
      if (nick.length >= 2 && !/\s/.test(nick) && !NPC_ADDRESS_STOPWORDS.has(nick.toLowerCase())) {
        return nick;
      }
    }
  }
  return "";
}

function distinctiveActorTokens(primary: string): string[] {
  const out: string[] = [];
  const nick = extractQuotedNickname(primary);
  if (nick) out.push(nick.toLowerCase());
  for (const part of primary.split(/\s+/)) {
    const clean = part.replace(/^["',.:;()]+|["',.:;()]+$/g, "");
    if (clean.length >= 2 && !NPC_ADDRESS_STOPWORDS.has(clean.toLowerCase())) {
      out.push(clean.toLowerCase());
      if (clean.includes("-")) {
        for (const seg of clean.split("-")) {
          if (seg.length >= 3 && !NPC_ADDRESS_STOPWORDS.has(seg.toLowerCase())) {
            out.push(seg.toLowerCase());
          }
        }
      }
    }
  }
  return out;
}

/**
 * Wave 213: Resolves the shortest unambiguous address token for a room NPC
 * (quoted nickname > unique first name > full primary name), mirroring server direct-address rules.
 */
export function resolveUnambiguousNpcAddressName(
  targetName: string,
  roomActorNames: readonly string[],
): string {
  const primary = primaryActorName(targetName);
  if (!primary) return "";
  const primaryLow = primary.toLowerCase();
  const otherTokens = new Set<string>();
  for (const other of roomActorNames) {
    const otherPrimary = primaryActorName(other);
    if (!otherPrimary || otherPrimary.toLowerCase() === primaryLow) continue;
    otherTokens.add(otherPrimary.toLowerCase());
    for (const tok of distinctiveActorTokens(otherPrimary)) {
      otherTokens.add(tok);
    }
  }
  const nick = extractQuotedNickname(primary);
  if (nick && !otherTokens.has(nick.toLowerCase())) {
    return nick;
  }
  const words = primary.split(/\s+/).filter(Boolean);
  if (words.length >= 2) {
    const first = words[0]!.replace(/^["',.:;()]+|["',.:;()]+$/g, "");
    if (
      first.length >= 2 &&
      !NPC_ADDRESS_STOPWORDS.has(first.toLowerCase()) &&
      !otherTokens.has(first.toLowerCase())
    ) {
      return first;
    }
  }
  return primary;
}

/**
 * Wave 213: Prefills or swaps a `say <Npc>, ...` line cleanly without losing already-typed speech.
 */
export function applyNpcAddressPrefill(
  currentInput: string,
  targetName: string,
  roomActorNames: readonly string[],
): string {
  const addr = resolveUnambiguousNpcAddressName(targetName, roomActorNames);
  if (!addr) return "say ";
  const prefix = `say ${addr}, `;
  const trimmed = (currentInput ?? "").trimStart();
  if (!trimmed) return prefix;

  if (trimmed.toLowerCase().startsWith("say ")) {
    const afterSay = trimmed.slice(4).trimStart();
    if (!afterSay) return prefix;
    const sepMatch = /^[^",:]{1,64}[,:]\s*(.*)$/.exec(afterSay);
    if (sepMatch) {
      const remainder = sepMatch[1]?.trimStart() ?? "";
      return remainder ? `${prefix}${remainder}` : prefix;
    }
    return `${prefix}${afterSay}`;
  }

  if (
    trimmed.startsWith("+") ||
    trimmed.startsWith("@") ||
    trimmed.startsWith("/") ||
    trimmed.startsWith(":") ||
    trimmed.toLowerCase().startsWith("page ")
  ) {
    return prefix;
  }
  return `${prefix}${trimmed}`;
}

export interface RoomNpcAddressChip {
  fullName: string;
  shortName: string;
}

/**
 * Wave 213: Extracts active (non-dormant) room NPC quick-address targets from a `RoomView`
 * and decoded ambient manifest.
 */
export function extractActiveRoomNpcChips(
  contents: readonly { id: string; name: string }[] | undefined | null,
  npcIds: ReadonlySet<string> | undefined | null,
  dormantNpcIds: ReadonlySet<string> | undefined | null,
  playerIds: ReadonlySet<string> | undefined | null,
  maxChips = 4,
): { chips: RoomNpcAddressChip[]; allActorNames: string[] } {
  if (!contents || contents.length === 0 || !npcIds || npcIds.size === 0) {
    return { chips: [], allActorNames: [] };
  }
  const allActorNames: string[] = [];
  const activeNpcNames: string[] = [];
  const seenNpc = new Set<string>();
  for (const obj of contents) {
    if (!obj?.name) continue;
    const isNpc = npcIds.has(obj.id);
    const isDormant = dormantNpcIds?.has(obj.id) ?? false;
    const isPlayer = playerIds?.has(obj.id) ?? false;
    if (isNpc || isPlayer) {
      allActorNames.push(obj.name);
    }
    if (isNpc && !isDormant) {
      const primary = primaryActorName(obj.name);
      const key = primary.toLowerCase();
      if (primary && !seenNpc.has(key)) {
        seenNpc.add(key);
        activeNpcNames.push(primary);
      }
    }
  }
  const chips = activeNpcNames.slice(0, Math.max(0, maxChips)).map((fullName) => ({
    fullName,
    shortName: resolveUnambiguousNpcAddressName(fullName, allActorNames),
  }));
  return { chips, allActorNames };
}

// ── Wave L: In-Transit Living Bridge Light-Delay Relay Lag Telemetry ──────────

const CORRIDOR_ORBITAL_AU: Record<string, number> = {
  luna: 1.0,
  aitken: 1.0,
  mars: 1.52,
  phobos: 1.52,
  stickney: 1.52,
  deimos: 1.52,
  voltaire: 1.52,
  isidis: 1.52,
  ceres: 2.77,
  freeport: 2.77,
  titan: 9.54,
  ligeia: 9.54,
};

function resolvePortOrbitalAu(raw: string | null | undefined): number {
  const s = (raw ?? "").trim().toLowerCase();
  if (!s) return 2.77;
  for (const [key, au] of Object.entries(CORRIDOR_ORBITAL_AU)) {
    if (s === key || s.includes(key)) return au;
  }
  return 2.77;
}

/**
 * Wave L: Computes realistic one-way light-delay relay lag (seconds) along a corridor leg
 * to the nearest major port hub (~499s per AU, clamped to at least 1s in transit).
 */
export function computeCorridorLightLagSeconds(
  originPort: string | null | undefined,
  destPort: string | null | undefined,
  progress01: number,
): number {
  const p = Math.max(0, Math.min(1, Number.isFinite(progress01) ? progress01 : 0));
  const r0 = resolvePortOrbitalAu(originPort);
  const r1 = resolvePortOrbitalAu(destPort);
  const spanAu = Math.abs(r1 - r0);
  // Distance from nearest endpoint relay hub peaks at midpoint (0.5 * span)
  const distToNearestHubAu = spanAu > 0.01 ? Math.min(p, 1 - p) * spanAu : 0.02 * Math.sin(p * Math.PI);
  return Math.max(1, Math.round(distToNearestHubAu * 499));
}

/**
 * Wave L: Formats light-delay relay lag concisely (`+42s lag` or `+5m 12s lag`).
 */
export function formatLightLagText(lagSeconds: number): string {
  const sec = Math.max(1, Math.round(lagSeconds));
  if (sec < 60) return `+${sec}s lag`;
  const m = Math.floor(sec / 60);
  const s = sec % 60;
  return s > 0 ? `+${m}m ${s}s lag` : `+${m}m lag`;
}

// ── Wave LU: Exchange Live P/L, Affordability & Search/Quick-Filter Helpers ──

export interface OwnedHoldCostBasis {
  qty: number;
  avgCostMinor: number;
  costSource: string;
}

export function getOwnedHoldCostBasis(
  stowage: StowageSnapshot | null | undefined,
  goodId: string | null | undefined,
  itemName?: string | null,
): OwnedHoldCostBasis | null {
  if (!stowage) return null;
  const want = canonicalCargoGoodSlug(goodId) || canonicalCargoGoodSlug(itemName);
  if (!want) return null;

  let weightedMinor = 0;
  let basisQty = 0;
  let sawMined = false;
  let boughtSource = "";

  const scan = (lines: readonly CargoLine[] | undefined) => {
    for (const line of lines ?? []) {
      if (!line || line.qty <= 0) continue;
      const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
      if (slug !== want) continue;
      const unitCostMinor = cargoLineUnitCostMinor(line);
      if (unitCostMinor === null) continue;
      basisQty += Math.floor(line.qty);
      if (line.costSource === "mined") {
        sawMined = true;
      } else {
        weightedMinor += unitCostMinor * Math.floor(line.qty);
        boughtSource = line.costSource || "purchased";
      }
    }
  };

  scan(stowage.cargoLines);
  scan(stowage.supplyLines);

  if (basisQty <= 0) return null;
  if (weightedMinor === 0 && sawMined) {
    return { qty: basisQty, avgCostMinor: 0, costSource: "mined" };
  }
  return {
    qty: basisQty,
    avgCostMinor: Math.round(weightedMinor / basisQty),
    costSource: sawMined ? "mixed" : boughtSource,
  };
}

/**
 * What one unit of a cargo line cost its owner, as the server says it: 0 when they mined it, and
 * `null` when the cost is unknown. No profit can be worked out from an unknown cost (B-040).
 */
export function cargoLineUnitCostMinor(
  line: Pick<CargoLine, "costSource" | "avgCostMinor"> | null | undefined,
): number | null {
  if (!line || line.costSource === "unknown") return null;
  if (line.costSource === "mined") return 0;
  return typeof line.avgCostMinor === "number" && Number.isFinite(line.avgCostMinor) && line.avgCostMinor >= 0
    ? line.avgCostMinor
    : null;
}

// ── Review B-78 / B-83: Authoritative Server Sale Proceeds & Fee Deductions ──
// Mirrors `crates/tacsim/src/port/proceeds.rs:92-109` (Co-op share above reference),
// `crates/mush-market/src/fees.rs:29-33` (1% listing fee, 3% operator cut, 1% sink levy),
// and `crates/tacsim/src/port/import_duty.rs:9-10` (import duty on catalog reference value).

export const COOP_DEFAULT_SHARE_PERMILLE = 250;

export const PERSONAL_SALE_CUT_PERMILLE = 30;
export const PERSONAL_SALE_LEVY_PERMILLE = 10;

// Review B-198: Co-op fixed programme reference prices (`crates/tacsim/content/lane/ceres_phobos.json:2845`)
// take precedence over `goods.json` `reference_major` per `crates/tacsim/src/port/proceeds.rs:166-179`.
const COOP_FIXED_REFERENCE_MINOR: Readonly<Record<string, number>> = {
  metal_ore: 3_500,
  ice_ore: 1_750,
};

// Review B-198: Corridor reference vendor asks (`crates/tacsim/content/lane/ceres_phobos.json:2835-2844`)
// used by `proceeds.rs:199-222` before falling back to `goods.json` `reference_major`.
export const DEFAULT_GOOD_REFERENCE_MINOR: Readonly<Record<string, number>> = {
  metals: 20_000,
  volatiles: 10_000,
  structural_alloys: 45_000,
  industrial_parts: 52_000,
  propellant: 4_000,
  provisions: 1_000,
  instrument_boards: 90_000,
  carbon_feedstock: 25_000,
  metal_ore: 3_500,
  ice_ore: 1_750,
  carbon_ore: 6_000,
  strategic_ore: 80_000,
};

export function resolveGoodReferencePriceMinor(
  goodSlug: string | null | undefined,
  stowage?: { cargoLines?: readonly { good: string; label?: string | null; referenceMinor?: number }[] } | null,
  goodsById?: ReadonlyMap<string, GoodItemDef> | null,
  fallbackBidMinor = 0,
): number {
  const slug = canonicalCargoGoodSlug(goodSlug);
  if (!slug) return 0;
  // 1. Fixed programme reference_minor (`proceeds.rs:166-172`: metal_ore 35cr, ice_ore 17.50cr).
  const fixed = COOP_FIXED_REFERENCE_MINOR[slug];
  if (typeof fixed === "number" && fixed > 0) return fixed;
  // 2. Explicit reference carried on live stowage line.
  for (const line of stowage?.cargoLines ?? []) {
    const g = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (g === slug && typeof line.referenceMinor === "number" && line.referenceMinor > 0) {
      return Math.round(line.referenceMinor);
    }
  }
  // 3. Corridor reference vendor ask (`proceeds.rs:199-222`).
  const builtIn = DEFAULT_GOOD_REFERENCE_MINOR[slug];
  if (typeof builtIn === "number" && builtIn > 0) return builtIn;
  // 4. `goods.json` `reference_major` baseline (`proceeds.rs:224-240`).
  if (goodsById) {
    const def = goodsById.get(slug) ?? goodsById.get(`tacsim:${slug}`);
    if (def && def.referencePriceCr > 0) {
      return Math.round(def.referencePriceCr * 100);
    }
  }
  if (slug.endsWith("_ore") && fallbackBidMinor > 0) {
    return Math.floor(fallbackBidMinor / 2);
  }
  return 0;
}

export interface SaleProceedsBreakdown {
  grossMinor: number;
  coopShareMinor: number;
  venueCutMinor: number;
  venueLevyMinor: number;
  importDutyMinor: number;
  totalDeductionsMinor: number;
  netProceedsMinor: number;
}

export function computeSaleNetProceeds(params: {
  unitPriceMinor: number;
  quantity: number;
  referenceMinor?: number;
  dutyReferenceMinor?: number;
  charterLocked?: boolean;
  coopSharePermille?: number;
  isPersonal?: boolean;
  importDutyPermille?: number;
}): SaleProceedsBreakdown {
  const qty = Math.max(0, Math.trunc(params.quantity || 0));
  const unitPrice = Math.max(0, Math.round(params.unitPriceMinor || 0));
  const grossMinor = unitPrice * qty;
  if (grossMinor <= 0) {
    return {
      grossMinor: 0,
      coopShareMinor: 0,
      venueCutMinor: 0,
      venueLevyMinor: 0,
      importDutyMinor: 0,
      totalDeductionsMinor: 0,
      netProceedsMinor: 0,
    };
  }
  const refMinor = Math.max(0, Math.round(params.referenceMinor ?? 0));
  const dutyRefMinor = Math.max(0, Math.round(params.dutyReferenceMinor ?? refMinor));
  const permille =
    typeof params.coopSharePermille === "number" && Number.isFinite(params.coopSharePermille) && params.coopSharePermille >= 0
      ? Math.min(900, Math.trunc(params.coopSharePermille))
      : params.charterLocked
        ? COOP_DEFAULT_SHARE_PERMILLE
        : 0;
  const coopShareMinor =
    permille > 0 && refMinor > 0
      ? Math.floor((Math.max(0, unitPrice - refMinor) * qty * permille) / 1000)
      : 0;
  const venueCutMinor = params.isPersonal
    ? Math.floor((grossMinor * PERSONAL_SALE_CUT_PERMILLE) / 1000)
    : 0;
  const venueLevyMinor = params.isPersonal
    ? Math.floor((grossMinor * PERSONAL_SALE_LEVY_PERMILLE) / 1000)
    : 0;
  const dutyPermille =
    typeof params.importDutyPermille === "number" && Number.isFinite(params.importDutyPermille) && params.importDutyPermille > 0
      ? Math.trunc(params.importDutyPermille)
      : 0;
  const importDutyMinor =
    dutyPermille > 0 && dutyRefMinor > 0
      ? Math.min(grossMinor, Math.floor((dutyRefMinor * qty * dutyPermille) / 1000))
      : 0;
  const totalDeductionsMinor = Math.min(
    grossMinor,
    coopShareMinor + venueCutMinor + venueLevyMinor + importDutyMinor,
  );
  return {
    grossMinor,
    coopShareMinor,
    venueCutMinor,
    venueLevyMinor,
    importDutyMinor,
    totalDeductionsMinor,
    netProceedsMinor: Math.max(0, grossMinor - totalDeductionsMinor),
  };
}

// ── Wave LY: Ground Chart Wash Family Ore Market Valuation ───────────────────

export interface WashFamilyOreMarketQuote {
  oreSlug: string;
  oreLabel: string;
  bestBidMinor: number;
  bestBidQty: number;
  bestPortLabel: string;
  isLiveBulletin: boolean;
  freeHoldTonnes: number;
  estFullHoldMinor: number;
}

/** What `tonnes` of the ore bring at the quote's bid: no more of it than the bid takes. A reference price has no limit (53a B-041). */
export function oreSaleMinor(
  quote: Pick<WashFamilyOreMarketQuote, "bestBidMinor" | "bestBidQty" | "isLiveBulletin">,
  tonnes: number,
): number {
  return quote.bestBidMinor * (quote.isLiveBulletin ? Math.min(tonnes, quote.bestBidQty) : tonnes);
}

/**
 * Wave LY: Resolves the highest public port bid (preferring live Daily Port Bulletins,
 * falling back to corridor reference bids) and estimated full-hold payout for a Ground Chart
 * mineral wash family (`carbon`, `metals`, `volatiles`, `strategic`). The port is the one that pays
 * the most for `loadTonnes`: the free hold, or 100 t without one.
 */
export function resolveWashFamilyOreMarket(
  family: string | null | undefined,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
  loadTonnes?: number,
): WashFamilyOreMarketQuote | null {
  const fam = (family ?? "").trim().toLowerCase();
  if (!fam) return null;

  let oreSlug: string;
  let oreLabel: string;
  let fallbackBidMinor: number;
  let fallbackPort: string;

  if (fam === "carbon" || fam === "carbon_ore" || fam === "carbon_feedstock" || fam === "carbon feedstock") {
    oreSlug = "carbon_ore";
    oreLabel = "Carbon Ore";
    fallbackBidMinor = 6000;
    fallbackPort = "Stickney Yards";
  } else if (fam === "metals" || fam === "metal" || fam === "metal_ore" || fam === "metal ore") {
    oreSlug = "metal_ore";
    oreLabel = "Metal Ore";
    fallbackBidMinor = 7000;
    fallbackPort = "Ceres Freeport";
  } else if (fam === "volatiles" || fam === "ice" || fam === "ice_ore" || fam === "ice ore") {
    oreSlug = "ice_ore";
    oreLabel = "Ice Ore";
    fallbackBidMinor = 3500;
    fallbackPort = "Ceres Freeport";
  } else if (fam === "strategic" || fam === "strategic_ore" || fam === "strategic_elements" || fam === "strategic elements") {
    oreSlug = "strategic_ore";
    oreLabel = "Strategic Ore";
    fallbackBidMinor = 70000;
    fallbackPort = "Stickney Yards";
  } else {
    return null;
  }

  let bestBidMinor = fallbackBidMinor;
  let bestBidQty = 0;
  let bestPortLabel = fallbackPort;
  let isLiveBulletin = false;
  const maxT = stowage && stowage.cargoMaxKg > 0 ? Math.round(stowage.cargoMaxKg / 1000) : 0;
  const usedT = stowage ? Math.floor(Math.max(0, stowage.cargoKg) / 1000) : 0;
  const freeHoldTonnes = Math.max(0, maxT - usedT);
  const load = loadTonnes ?? (maxT > 0 ? Math.max(1, freeHoldTonnes) : 100);
  const bestQuote = getBestBulletinBid(trade, oreSlug, false, load);
  if (bestQuote && bestQuote.bestBidMinor !== null && bestQuote.bestBidMinor > 0) {
    bestBidMinor = bestQuote.bestBidMinor;
    bestBidQty = bestQuote.bidQty !== null && bestQuote.bidQty > 0 ? bestQuote.bidQty : 0;
    bestPortLabel = bestQuote.portName || fallbackPort;
    isLiveBulletin = true;
  }

  const sellableTonnes = bestBidQty > 0 ? Math.min(freeHoldTonnes, bestBidQty) : freeHoldTonnes;
  const estFullHoldMinor = sellableTonnes > 0 ? bestBidMinor * sellableTonnes : 0;

  return {
    oreSlug,
    oreLabel,
    bestBidMinor,
    bestBidQty,
    bestPortLabel,
    isLiveBulletin,
    freeHoldTonnes,
    estFullHoldMinor,
  };
}

// ── Wave MZ: Ground Chart Multi-Family Wash Price Matrix & Best-Wash Recommender ─

export interface GroundWashFamilyOption {
  family: string;
  label: string;
  quote: WashFamilyOreMarketQuote;
  isActive: boolean;
  isBest: boolean;
}

export interface GroundWashFamilyComparison {
  options: GroundWashFamilyOption[];
  active: GroundWashFamilyOption | null;
  best: GroundWashFamilyOption | null;
  bestBeatsActive: boolean;
  deltaOverActiveMinor: number;
}

const DEFAULT_GROUND_WASH_FAMILIES = ["volatiles", "metals", "carbon", "strategic"] as const;

export function compareGroundWashFamilies(
  families: readonly string[] | null | undefined,
  activeFamily: string | null | undefined,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
): GroundWashFamilyComparison | null {
  const source = families && families.length > 0 ? families : DEFAULT_GROUND_WASH_FAMILIES;
  const activeKey = (activeFamily ?? "").trim().toLowerCase();
  const seen = new Set<string>();
  const rawOptions: GroundWashFamilyOption[] = [];

  for (const rawFam of source) {
    const fam = (rawFam ?? "").trim().toLowerCase();
    if (!fam || seen.has(fam)) continue;
    const quote = resolveWashFamilyOreMarket(fam, trade, stowage);
    if (!quote || quote.bestBidMinor <= 0) continue;
    seen.add(fam);
    rawOptions.push({
      family: fam,
      label: fam.charAt(0).toUpperCase() + fam.slice(1),
      quote,
      isActive: fam === activeKey,
      isBest: false,
    });
  }

  if (rawOptions.length === 0) return null;

  let best: GroundWashFamilyOption | null = null;
  let active: GroundWashFamilyOption | null = null;
  for (const opt of rawOptions) {
    if (opt.isActive) active = opt;
    if (!best || opt.quote.bestBidMinor > best.quote.bestBidMinor) {
      best = opt;
    }
  }
  if (best && rawOptions.length > 1) {
    best.isBest = true;
  }

  const activeBid = active ? active.quote.bestBidMinor : 0;
  const deltaOverActiveMinor =
    best && (!active || (best.family !== active.family && best.quote.bestBidMinor > activeBid))
      ? Math.max(0, best.quote.bestBidMinor - activeBid)
      : 0;
  const bestBeatsActive = Boolean(best && deltaOverActiveMinor > 0 && best.family !== active?.family);

  return {
    options: rawOptions,
    active,
    best,
    bestBeatsActive,
    deltaOverActiveMinor,
  };
}

// ── Wave LZ: Solar Map Destination Net Cargo P/L & Outbound Bulletin Arbitrage ─

/**
 * Review B-63 / B-44 / B-139: Only trust live Daily Port Bulletin bids with positive `bidQty`;
 * never invent hardcoded reference bids when no live bulletin bid exists.
 */
function resolveDestinationRefBidMinor(
  destPort: string,
  goodSlug: string,
  marketBulletins?: MarketBulletinSnapshot | null,
): { bidMinor: number; bidQty: number; destLabel: string } | null {
  const bMatch = findBulletinBidForPort(marketBulletins, destPort, goodSlug);
  if (bMatch && bMatch.bidMinor > 0 && bMatch.bidQty > 0) {
    return {
      bidMinor: bMatch.bidMinor,
      bidQty: bMatch.bidQty,
      destLabel: bMatch.portName || destPort.trim(),
    };
  }
  return null;
}

export interface DestinationCargoNetPnl {
  payout: DestinationCargoPayout;
  hasBasis: boolean;
  /** Some of what this port would buy has an unknown cost, so `netPnlMinor` leaves it out. */
  hasUnknownCost: boolean;
  matchedCostBasisMinor: number;
  netPnlMinor: number;
}

/** The profit in words. Cargo with an unknown cost has none, and says so. */
export function formatCargoNetPnl(net: DestinationCargoNetPnl): string {
  if (!net.hasBasis) return "cost unknown";
  const whole = Math.floor(Math.abs(net.netPnlMinor) / 100);
  const profit =
    net.netPnlMinor > 0 ? `+${whole}cr net` : net.netPnlMinor < 0 ? `-${whole}cr net` : "break-even";
  return net.hasUnknownCost ? `${profit}, some cost unknown` : profit;
}

/**
 * The profit that the destination would pay on the stowed cargo with a known cost: what was paid,
 * or nothing for ore the player mined.
 */
export function estimateDestinationCargoNetPnl(
  destPort: string | null | undefined,
  stowage: StowageSnapshot | null | undefined,
  marketBulletins?: MarketBulletinSnapshot | null,
): DestinationCargoNetPnl | null {
  if (!destPort || !stowage) return null;
  const payout = estimateDestinationCargoPayout(destPort, stowage, marketBulletins);
  if (!payout) return null;

  const qtyBySlug = new Map<string, number>();
  for (const line of stowage.cargoLines ?? []) {
    const qty = Math.floor(line.qty);
    if (!Number.isFinite(qty) || qty <= 0) continue;
    const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (!slug || slug === "propellant" || slug === "provisions") continue;
    qtyBySlug.set(slug, (qtyBySlug.get(slug) ?? 0) + qty);
  }

  let hasBasis = false;
  let costedNetProceedsMinor = 0;
  let totalBasisMinor = 0;
  let hasUnknownCost = false;
  for (const [slug, heldQty] of qtyBySlug.entries()) {
    const bidInfo = resolveDestinationRefBidMinor(destPort, slug, marketBulletins);
    if (!bidInfo || bidInfo.bidMinor <= 0 || bidInfo.bidQty <= 0) continue;
    // Review B-80: Cap valued quantity by destination `bidQty`.
    const sellableQty = Math.min(heldQty, bidInfo.bidQty);
    if (sellableQty <= 0) continue;
    const refMinor = resolveGoodReferencePriceMinor(slug, stowage, null, bidInfo.bidMinor);
    const basis = getOwnedHoldCostBasis(stowage, slug);
    const matchedQty = basis && basis.qty > 0 ? Math.min(sellableQty, basis.qty) : 0;
    if (matchedQty < sellableQty) hasUnknownCost = true;
    if (matchedQty > 0 && basis) {
      hasBasis = true;
      const netMatch = computeSaleNetProceeds({
        unitPriceMinor: bidInfo.bidMinor,
        quantity: matchedQty,
        referenceMinor: refMinor,
        charterLocked: Boolean(stowage.charterLocked),
      }).netProceedsMinor;
      costedNetProceedsMinor += netMatch;
      if (basis.costSource !== "mined") {
        totalBasisMinor += matchedQty * basis.avgCostMinor;
      }
    }
  }

  return {
    payout,
    hasBasis,
    hasUnknownCost,
    matchedCostBasisMinor: totalBasisMinor,
    netPnlMinor: hasBasis ? costedNetProceedsMinor - totalBasisMinor : 0,
  };
}

export interface OutboundRouteArbitrage {
  listingId: number;
  goodSlug: string;
  itemLabel: string;
  destLabel: string;
  askUnitMinor: number;
  destBidMinor: number;
  destBidQty: number;
  unitSpreadMinor: number;
  loadableQty: number;
  totalCostMinor: number;
  estTotalProfitMinor: number;
  buyCommand: string | null;
}

/**
 * Wave LZ / Review B-63: Finds the best profitable local ask to load before departing for
 * `destPort`, using ONLY live Daily Port Bulletin bids and capping loadable units to the
 * destination bid's remaining `bidQty`, listing stock, hold capacity, and liquid credits.
 */
export function findBestOutboundArbitrageForPort(params: {
  destPort: string | null | undefined;
  asks: readonly PortListingRow[] | null | undefined;
  marketBulletins?: MarketBulletinSnapshot | null;
  goodsById?: ReadonlyMap<string, GoodItemDef>;
  stowage?: StowageSnapshot | null;
  creditsMinor?: number | null;
  hasActiveHull?: boolean;
}): OutboundRouteArbitrage | null {
  const { destPort, asks, marketBulletins, goodsById, stowage, creditsMinor, hasActiveHull } = params;
  if (!destPort || !asks || asks.length === 0) return null;

  let best: OutboundRouteArbitrage | null = null;
  const gMap = goodsById ?? new Map<string, GoodItemDef>();

  for (const row of asks) {
    if (!row || row.side !== "ask" || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
    const slug = canonicalCargoGoodSlug(row.goodId) || canonicalCargoGoodSlug(row.itemName);
    if (!slug || slug === "propellant" || slug === "provisions") continue;

    const bidInfo = resolveDestinationRefBidMinor(destPort, slug, marketBulletins);
    if (!bidInfo || bidInfo.bidMinor <= row.unitPriceMinor || bidInfo.bidQty <= 0) continue;

    const unitSpreadMinor = bidInfo.bidMinor - row.unitPriceMinor;
    // Review B-63: Cap quantity at destination bulletin `bidQty` so we never overbuy beyond bid intake.
    let loadableQty = Math.min(row.quantity, bidInfo.bidQty);
    if (stowage && hasActiveHull !== false) {
      const fits = computeRemainingFitUnits(row, gMap, stowage);
      if (fits !== null) {
        loadableQty = Math.min(loadableQty, Math.max(0, fits));
      } else if (typeof stowage.cargoMaxKg === "number" && stowage.cargoMaxKg > 0) {
        const freeTonnes = Math.floor(Math.max(0, stowage.cargoMaxKg - (stowage.cargoKg ?? 0)) / 1000);
        loadableQty = Math.min(loadableQty, freeTonnes);
      }
    }
    if (typeof creditsMinor === "number" && Number.isFinite(creditsMinor) && creditsMinor >= 0) {
      const affordable = Math.floor(creditsMinor / row.unitPriceMinor);
      loadableQty = Math.min(loadableQty, Math.max(0, affordable));
    }
    if (row.soldWhole && loadableQty < row.quantity) continue;
    const totalCostMinor = loadableQty > 0 ? row.unitPriceMinor * loadableQty : 0;
    const estTotalProfitMinor = loadableQty > 0 ? unitSpreadMinor * loadableQty : 0;
    const better =
      !best ||
      estTotalProfitMinor > best.estTotalProfitMinor ||
      (estTotalProfitMinor === best.estTotalProfitMinor && unitSpreadMinor > best.unitSpreadMinor) ||
      (estTotalProfitMinor === best.estTotalProfitMinor &&
        unitSpreadMinor === best.unitSpreadMinor &&
        row.listingId < best.listingId);

    if (better) {
      best = {
        listingId: row.listingId,
        goodSlug: slug,
        itemLabel: row.itemName || slug,
        destLabel: bidInfo.destLabel,
        askUnitMinor: row.unitPriceMinor,
        destBidMinor: bidInfo.bidMinor,
        destBidQty: bidInfo.bidQty,
        unitSpreadMinor,
        loadableQty,
        totalCostMinor,
        estTotalProfitMinor,
        buyCommand:
          loadableQty > 0
            ? `+market/buy #${row.listingId}=${loadableQty} go max=${totalCostMinor}`
            : null,
      };
    }
  }

  return best;
}

// ── Wave MA: System-Wide Multi-Port Daily Bulletin Spread Matrix ─────────────

export function titleCaseGoodSlug(slug: string): string {
  return slug
    .split("_")
    .filter(Boolean)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join(" ");
}

// ── Wave MD: Asteroid Spectral Class Ore Composition & Market Valuation ──────

export interface SpectralOreValuation {
  spectralCode: string;
  compositionSummary: string;
  topOreSlug: string;
  topOreLabel: string;
  bestBidMinor: number;
  bestBidQty: number;
  bestPortLabel: string;
  isLiveBulletin: boolean;
}

/**
 * Wave MD: Maps an asteroid spectral class (`C-TYPE`, `S-TYPE`, `M-TYPE`) to its conserved ore
 * composition and highest public port bid (preferring live Daily Port Bulletins, falling back to
 * corridor reference bids).
 */
export function resolveSpectralOreMarket(
  spectralCode: string | null | undefined,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage?: StowageSnapshot | null,
): SpectralOreValuation | null {
  if (!spectralCode) return null;
  const s = spectralCode.trim().toUpperCase();
  let normalized: string;
  let compositionSummary: string;
  let families: string[];
  if (s === "C" || s.startsWith("C-TYPE") || s.includes("CARBON")) {
    normalized = "C-TYPE";
    compositionSummary = "Ice + Carbon";
    families = ["volatiles", "carbon"];
  } else if (s === "S" || s.startsWith("S-TYPE") || s.includes("SILICA")) {
    normalized = "S-TYPE";
    compositionSummary = "Metal Ore";
    families = ["metals"];
  } else if (s === "M" || s.startsWith("M-TYPE") || s.includes("METAL")) {
    normalized = "M-TYPE";
    compositionSummary = "Metal + Strategic";
    families = ["metals", "strategic"];
  } else {
    return null;
  }

  let best: WashFamilyOreMarketQuote | null = null;
  for (const fam of families) {
    const q = resolveWashFamilyOreMarket(fam, trade, stowage ?? null);
    if (!q) continue;
    if (!best || q.bestBidMinor > best.bestBidMinor) {
      best = q;
    }
  }
  if (!best) return null;

  return {
    spectralCode: normalized,
    compositionSummary,
    topOreSlug: best.oreSlug,
    topOreLabel: best.oreLabel,
    bestBidMinor: best.bestBidMinor,
    bestBidQty: best.bestBidQty,
    bestPortLabel: best.bestPortLabel,
    isLiveBulletin: best.isLiveBulletin,
  };
}

// ── Wave ME: Port Works Refining Value-Add & Hold Input Readiness ────────────

/**
 * What an estimate from market prices leaves out. Only the server has a works's fee and a hull's whole bill:
 * `+works/quote` and `+yard/quote` give them.
 */
export const BEFORE_WORKS_FEE = "before works fee";

// ── Wave MF: Space Asteroid Mining Ore Hold Return-Port Valuation ────────────

export interface OrbitalOreHoldReturnSummary {
  oreTonnes: number;
  holdUsedTonnes: number;
  holdMaxTonnes: number;
  holdFillPercent: number;
  isHoldNearlyFull: boolean;
  isHoldFull: boolean;
  oreSummary: string;
  bestPortId: string;
  bestPortLabel: string;
  estGrossMinor: number;
  isLiveBulletin: boolean;
  planCommand: string;
  splitBonusMinor: number;
  splitPortSummary: string | null;
  /** Wave OC: Est. value if full batches of held refineable ore are milled at Works vs sold raw. */
  refinedEstGrossMinor: number;
  refinedUpliftMinor: number;
  recommendedWorksRecipeId: string | null;
  recommendedWorksBatches: number;
  recommendedWorksSummary: string | null;
  recommendedWorksCommand: string | null;
}

const CANONICAL_ORE_SLUGS = new Set(["strategic_ore", "metal_ore", "carbon_ore", "ice_ore"]);
// Review B-139: Only shipped commercial port venues (`crates/tacsim/content/lane/ceres_phobos.json`).
const DEFAULT_RETURN_PORTS = ["ceres", "stickney", "luna", "deimos", "isidis", "titan"] as const;
const ORE_REF_BID_BY_PORT: Record<string, Record<string, { minor: number; portLabel: string }>> = {
  stickney: {
    strategic_ore: { minor: 70_000, portLabel: "Stickney Yards" },
    carbon_ore: { minor: 6_000, portLabel: "Stickney Yards" },
  },
  ceres: {
    strategic_ore: { minor: 60_000, portLabel: "Ceres Freeport" },
    metal_ore: { minor: 7_000, portLabel: "Ceres Freeport" },
    carbon_ore: { minor: 5_000, portLabel: "Ceres Freeport" },
    ice_ore: { minor: 3_500, portLabel: "Ceres Freeport" },
  },
};

const ORE_DISPLAY_NAMES: Record<string, { label: string; refMinor: number }> = {
  strategic_ore: { label: "Strategic Ore", refMinor: 70_000 },
  metal_ore: { label: "Metal Ore", refMinor: 7_000 },
  carbon_ore: { label: "Carbon Ore", refMinor: 6_000 },
  ice_ore: { label: "Ice Ore", refMinor: 3_500 },
};

/**
 * Wave MF: Evaluates mined ore lots currently stowed in the ship's cargo hold across all
 * corridor ports (preferring live Daily Port Bulletins over corridor reference bids) to show
 * hold fill progress, best return port payout, and a 1-click `+ship/plan <port>` command.
 */
export function evaluateOrbitalOreHoldReturn(
  stowage: StowageSnapshot | null | undefined,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
): OrbitalOreHoldReturnSummary | null {
  if (!stowage || !Array.isArray(stowage.cargoLines) || stowage.cargoLines.length === 0) {
    return null;
  }

  const oreQty = new Map<string, number>();
  let totalOreT = 0;
  for (const line of stowage.cargoLines) {
    if (!line || line.qty <= 0) continue;
    const slug = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (!CANONICAL_ORE_SLUGS.has(slug)) continue;
    oreQty.set(slug, (oreQty.get(slug) ?? 0) + line.qty);
    totalOreT += line.qty;
  }
  if (totalOreT <= 0) return null;

  const candidatePorts = new Set<string>(DEFAULT_RETURN_PORTS);
  for (const slug of oreQty.keys()) {
    const quotes =
      trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
    for (const q of quotes ?? []) {
      const pid = (q.portId || q.venue || "").trim().toLowerCase();
      if (pid && /^[a-z0-9_-]+$/.test(pid)) candidatePorts.add(pid);
    }
  }

  let bestPortId = "";
  let bestPortLabel = "";
  let bestGross = 0;
  let bestIsLive = false;

  for (const pid of candidatePorts) {
    let gross = 0;
    let anyLive = false;
    let portLabel =
      pid === "stickney"
        ? "Stickney Yards"
        : pid === "ceres"
          ? "Ceres Freeport"
          : titleCaseGoodSlug(pid);

    for (const [slug, qty] of oreQty.entries()) {
      const quotes =
        trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
      let bid = 0;
      let bidQtyCap = 0;
      for (const q of quotes ?? []) {
        const qPid = resolveCanonicalVenuePortId(q.portId || q.venue || q.portName || "");
        if (qPid === pid && q.bestBidMinor !== null && q.bestBidMinor > 0 && q.bidQty > 0) {
          if (q.bestBidMinor > bid) {
            bid = q.bestBidMinor;
            bidQtyCap = q.bidQty;
            if (q.portName) portLabel = q.portName;
            anyLive = true;
          }
        }
      }
      if (bid <= 0 && !trade?.marketBulletins?.byGood) {
        const ref = ORE_REF_BID_BY_PORT[pid]?.[slug];
        if (ref) {
          bid = ref.minor;
          if (!anyLive) portLabel = ref.portLabel;
        }
      }
      const sellQty = bidQtyCap > 0 ? Math.min(qty, bidQtyCap) : qty;
      if (bid > 0 && sellQty > 0) gross += bid * sellQty;
    }

    if (gross > bestGross || (gross === bestGross && gross > 0 && anyLive && !bestIsLive)) {
      bestGross = gross;
      bestPortId = pid;
      bestPortLabel = portLabel;
      bestIsLive = anyLive;
    }
  }
  if (bestGross <= 0 || !bestPortId) return null;

  const breakdown = [...oreQty.entries()]
    .map(([slug, qty]) => {
      const info = ORE_DISPLAY_NAMES[slug] ?? { label: titleCaseGoodSlug(slug), refMinor: 5_000 };
      return { text: `${qty}t ${info.label}`, weight: qty * info.refMinor };
    })
    .sort((a, b) => b.weight - a.weight);
  const oreSummary =
    breakdown.length === 1 ? breakdown[0]!.text : `${breakdown[0]!.text}, ${breakdown[1]!.text}`;

  const holdMaxTonnes =
    typeof stowage.cargoMaxKg === "number" && stowage.cargoMaxKg > 0
      ? Math.round(stowage.cargoMaxKg / 1000)
      : 0;
  const holdUsedTonnes = Math.max(
    totalOreT,
    Math.floor(Math.max(0, stowage.cargoKg ?? 0) / 1000),
  );
  const holdFillPercent =
    holdMaxTonnes > 0 ? Math.min(100, Math.round((holdUsedTonnes * 100) / holdMaxTonnes)) : 0;

  // Wave MY: Check if splitting 2+ distinct ores across their individual best ports earns extra credits
  let splitBonusMinor = 0;
  let splitPortSummary: string | null = null;
  if (oreQty.size >= 2) {
    let splitGross = 0;
    const splitPortLabels: string[] = [];
    for (const [slug, qty] of oreQty.entries()) {
      let slugBestGross = 0;
      let slugBestLabel = "";
      for (const pid of candidatePorts) {
        const quotes =
          trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
        let bid = 0;
        let bidQtyCap = 0;
        let portLabel =
          pid === "stickney"
            ? "Stickney Yards"
            : pid === "ceres"
              ? "Ceres Freeport"
              : titleCaseGoodSlug(pid);
        for (const q of quotes ?? []) {
          const qPid = resolveCanonicalVenuePortId(q.portId || q.venue || q.portName || "");
          if (qPid === pid && q.bestBidMinor !== null && q.bestBidMinor > 0 && q.bidQty > 0) {
            if (q.bestBidMinor > bid) {
              bid = q.bestBidMinor;
              bidQtyCap = q.bidQty;
              if (q.portName) portLabel = q.portName;
            }
          }
        }
        if (bid <= 0 && !trade?.marketBulletins?.byGood) {
          const ref = ORE_REF_BID_BY_PORT[pid]?.[slug];
          if (ref) {
            bid = ref.minor;
            portLabel = ref.portLabel;
          }
        }
        const sellQty = bidQtyCap > 0 ? Math.min(qty, bidQtyCap) : qty;
        const candGross = bid > 0 && sellQty > 0 ? bid * sellQty : 0;
        if (candGross > slugBestGross) {
          slugBestGross = candGross;
          slugBestLabel = portLabel;
        }
      }
      if (slugBestGross > 0) {
        splitGross += slugBestGross;
        if (slugBestLabel && !splitPortLabels.includes(slugBestLabel)) {
          splitPortLabels.push(slugBestLabel);
        }
      }
    }
    if (splitPortLabels.length >= 2 && splitGross > bestGross) {
      splitBonusMinor = splitGross - bestGross;
      splitPortSummary = `Split Bonus: +${Math.round(splitBonusMinor / 100)}cr (${splitPortLabels[0]} + ${splitPortLabels[1]})`;
    }
  }

  // Wave OC: Compare live raw-ore sale value against milling full batches at Works
  // (`10 metal_ore -> 4 metals`, `20 ice_ore -> 8 volatiles`, `5 carbon_ore -> 4 carbon_feedstock`).
  const MILLING_RULES: Readonly<
    Record<string, { batchOreT: number; recipeId: string; outputSlug: string; yieldT: number; refMinor: number }>
  > = {
    metal_ore: { batchOreT: 10, recipeId: "metals", outputSlug: "metals", yieldT: 4, refMinor: 22_000 },
    ice_ore: { batchOreT: 20, recipeId: "volatiles", outputSlug: "volatiles", yieldT: 8, refMinor: 12_000 },
    carbon_ore: { batchOreT: 5, recipeId: "carbon_feedstock", outputSlug: "carbon_feedstock", yieldT: 4, refMinor: 11_000 },
  };
  let hasCraftableMillBatch = false;
  let topRecipeId: string | null = null;
  let topRecipeBatches = 0;
  let topRecipeUpliftMinor = 0;

  /** What `qty` units fetch at the port that pays the most for that many. */
  const bestSaleValueMinor = (slug: string, qty: number, fallbackRefMinor: number): number => {
    const quotes =
      trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
    if (!trade?.marketBulletins?.byGood) return fallbackRefMinor * qty;
    const best = bestPaying(quotes ?? [], qty, quotedBid);
    return best ? priceFromBook([quotedBid(best)], qty).totalMinor : 0;
  };

  for (const [slug, qty] of oreQty.entries()) {
    const rawInfo = ORE_DISPLAY_NAMES[slug] ?? { label: titleCaseGoodSlug(slug), refMinor: 5_000 };
    const rawAllValue = bestSaleValueMinor(slug, qty, rawInfo.refMinor);
    const rule = MILLING_RULES[slug];
    if (!rule) continue;
    const batches = Math.min(99, Math.floor(qty / rule.batchOreT));
    if (batches < 1) continue;
    hasCraftableMillBatch = true;
    const remainderOre = qty - batches * rule.batchOreT;
    const milledValue =
      bestSaleValueMinor(rule.outputSlug, batches * rule.yieldT, rule.refMinor) +
      bestSaleValueMinor(slug, remainderOre, rawInfo.refMinor);
    const uplift = milledValue - rawAllValue;
    if (uplift > topRecipeUpliftMinor) {
      topRecipeUpliftMinor = uplift;
      topRecipeId = rule.recipeId;
      topRecipeBatches = batches;
    }
  }

  // What the named recipe adds, and not what the other ores bring at another port (53a B-334).
  const refinedUpliftMinor = topRecipeUpliftMinor;
  const refinedEstGrossMinor = bestGross + refinedUpliftMinor;
  const recommendedWorksRecipeId = topRecipeId;
  const recommendedWorksBatches = topRecipeBatches;
  const recommendedWorksSummary =
    refinedUpliftMinor > 0 && recommendedWorksRecipeId
      ? `Mill +${Math.round(refinedUpliftMinor / 100)}cr ${BEFORE_WORKS_FEE} @ Works (${recommendedWorksBatches}x ${recommendedWorksRecipeId})`
      : hasCraftableMillBatch
        ? "Sell Raw (Beats Works)"
        : null;
  const recommendedWorksCommand =
    recommendedWorksRecipeId && recommendedWorksBatches > 0
      ? `+works/quote ${recommendedWorksRecipeId} ${recommendedWorksBatches}`
      : null;

  return {
    oreTonnes: totalOreT,
    holdUsedTonnes,
    holdMaxTonnes,
    holdFillPercent,
    isHoldNearlyFull: holdMaxTonnes > 0 && holdFillPercent >= 85,
    isHoldFull: holdMaxTonnes > 0 && holdUsedTonnes >= holdMaxTonnes,
    oreSummary,
    bestPortId,
    bestPortLabel,
    estGrossMinor: bestGross,
    isLiveBulletin: bestIsLive,
    planCommand: `+ship/plan ${bestPortId}`,
    splitBonusMinor,
    splitPortSummary,
    refinedEstGrossMinor,
    refinedUpliftMinor,
    recommendedWorksRecipeId,
    recommendedWorksBatches,
    recommendedWorksSummary,
    recommendedWorksCommand,
  };
}

// ── Wave MI: Surface Site & Reading Ore Market Valuation ─────────────────────

export interface SurfaceReadingOreMarketQuote extends WashFamilyOreMarketQuote {
  estHopperLoadedMinor: number;
  estFullHopperMinor: number;
}

/**
 * Wave MI: Resolves the live market ore bid for an on-site mineral reading line (detecting
 * explicit `strategic`, `metal`, `carbon`, or `ice`/`volatile` ore mentions before falling back
 * to the site's wash family), plus estimated rig hopper and free hold payouts.
 */
export function resolveSurfaceReadingOreMarket(
  readingLine: string | null | undefined,
  fallbackFamily: string | null | undefined,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage?: StowageSnapshot | null,
  hopperLoadedTonnes = 0,
  hopperCapacityTonnes = 0,
): SurfaceReadingOreMarketQuote | null {
  const low = (readingLine ?? "").toLowerCase();
  const familyKey = low.includes("strategic")
    ? "strategic"
    : low.includes("metal")
      ? "metals"
      : low.includes("carbon")
        ? "carbon"
        : low.includes("ice") || low.includes("volatile")
          ? "volatiles"
          : (fallbackFamily ?? "");
  const base = resolveWashFamilyOreMarket(familyKey, trade ?? null, stowage ?? null);
  if (!base) return null;

  const safeLoaded = Math.max(0, Math.floor(hopperLoadedTonnes || 0));
  const safeCap = Math.max(0, Math.floor(hopperCapacityTonnes || 0));
  return {
    ...base,
    estHopperLoadedMinor: oreSaleMinor(base, safeLoaded),
    estFullHopperMinor: oreSaleMinor(base, safeCap),
  };
}

// ── Wave ML: Filed Sailing Plan Multi-Leg P/L Forecast ───────────────────────

/**
 * Review B-65: Maps a server port display name or venue id (e.g. `"Stickney Yards"`,
 * `"Aitken Highport"`, `"Ceres Freeport"`, `"Voltaire Anchorage"`) to its canonical
 * bulletin venue id (`"stickney"`, `"luna"`, `"ceres"`, `"deimos"`, `"isidis"`, `"titan"`, etc.).
 */
export function resolveCanonicalVenuePortId(raw: string | null | undefined): string {
  return venueNamed(raw)?.id ?? (raw ?? "").trim().toLowerCase();
}

/** A price, and the units that trade at it. */
export interface PricedUnits {
  unitMinor: number;
  qty: number;
}

/** What `qty` units come to against `levels`, best price first: no more at a price than it covers. */
export function priceFromBook(
  levels: readonly PricedUnits[],
  qty: number,
): { filledQty: number; totalMinor: number } {
  let filledQty = 0;
  let totalMinor = 0;
  for (const level of levels) {
    const take = Math.min(Math.max(0, qty - filledQty), Math.max(0, level.qty));
    filledQty += take;
    totalMinor += take * level.unitMinor;
  }
  return { filledQty, totalMinor };
}

/**
 * The offer that pays the most for `qty` units, no more of them at its price than it wants: a high
 * price for a unit or two never hides the port that takes them all. The first of equals wins.
 */
export function bestPaying<T>(
  offers: readonly T[],
  qty: number,
  priced: (offer: T) => PricedUnits,
): T | null {
  let best: T | null = null;
  let bestMinor = 0;
  for (const offer of offers) {
    const { totalMinor } = priceFromBook([priced(offer)], qty);
    if (totalMinor > bestMinor) {
      best = offer;
      bestMinor = totalMinor;
    }
  }
  return best;
}

/** A bulletin row's best bid, and the units wanted at it. */
export function quotedBid(quote: Pick<PortBulletinQuote, "bestBidMinor" | "bidQty">): PricedUnits {
  return { unitMinor: quote.bestBidMinor ?? 0, qty: quote.bidQty };
}

// ── Wave MN: Ground Chart Multi-Site Yield & Fuel-Efficiency Comparator ───────

export interface GroundChartSiteInput {
  letter: string;
  site: string;
  venue: string;
  passage?: string | null;
  here?: boolean;
  best?: string | null;
  best_line?: string | null;
}

export interface GroundSiteYieldEvaluation<T extends GroundChartSiteInput = GroundChartSiteInput> {
  site: T;
  oreLabel: string;
  bestBidMinor: number;
  bestPortLabel: string;
  yieldGrade: "rich" | "fair" | "lean" | "trace" | "barren";
  yieldScore: number;
  estHoldTonnes: number;
  estHoldGrossMinor: number;
  burnTonnes: number;
  roundTripFuelTonnes: number;
  creditsPerFuelTonne: number;
}

function resolveGroundSiteOreFamily(
  site: GroundChartSiteInput,
  fallbackFamily: string | null | undefined,
): string {
  const hint = (site.best_line || site.best || "").toLowerCase();
  if (hint.includes("strategic")) return "strategic";
  if (hint.includes("metal")) return "metals";
  if (hint.includes("carbon")) return "carbon";
  if (hint.includes("ice") || hint.includes("volatile")) return "volatiles";
  return fallbackFamily ?? "";
}

function classifyGroundYieldGrade(
  text: string | null | undefined,
): "rich" | "fair" | "lean" | "trace" | "barren" {
  const s = (text ?? "").trim().toLowerCase();
  // Review B-139: Barren / depleted / empty readings must not rank as trace.
  if (s === "" || s === "0" || s === "none" || /\b(barren|empty|exhausted|depleted|worked\s*out|nothing)\b/.test(s)) {
    return "barren";
  }
  if (s === "*" || /\b(rich|high|dense|bonanza|grade\s*3)\b/.test(s)) return "rich";
  if (s === "+" || /\b(fair|medium|moderate|good|pocket|vein|grade\s*2)\b/.test(s)) return "fair";
  if (s === "-" || /\b(lean|low|weak|grade\s*1)\b/.test(s)) return "lean";
  return "trace";
}

function parseGroundPassageBurnTonnes(passage: string | null | undefined): number {
  if (!passage) return 0;
  const m = /\bburn\s+(\d+(?:\.\d+)?)\s*t\b/i.exec(passage);
  if (!m) return 0;
  const val = Number.parseFloat(m[1]!);
  return Number.isFinite(val) && val > 0 ? Math.ceil(val) : 0;
}

/**
 * Wave MN: Scores planetary ground chart landing sites by live wash-ore market valuation,
 * yield grade multiplier, and round-trip fuel efficiency (`cr/fuel t`), returning both per-site
 * lookups and the ranked order + best hop recommendation.
 */
export function evaluateGroundChartSites<T extends GroundChartSiteInput>(
  sites: readonly T[],
  activeFamily: string | null | undefined,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
): {
  byLetter: Map<string, GroundSiteYieldEvaluation<T>>;
  ranked: GroundSiteYieldEvaluation<T>[];
  bestOverall: GroundSiteYieldEvaluation<T> | null;
  bestHop: GroundSiteYieldEvaluation<T> | null;
} {
  const byLetter = new Map<string, GroundSiteYieldEvaluation<T>>();
  const ranked: GroundSiteYieldEvaluation<T>[] = [];
  for (const s of sites) {
    const fam = resolveGroundSiteOreFamily(s, activeFamily);
    const mkt = resolveWashFamilyOreMarket(fam, trade, stowage);
    if (!mkt || mkt.bestBidMinor <= 0) continue;
    const grade = classifyGroundYieldGrade(s.best || s.best_line);
    const mult =
      grade === "rich" ? 1.5 : grade === "fair" ? 1.0 : grade === "lean" ? 0.6 : grade === "trace" ? 0.5 : 0;
    const hasHoldCap = Boolean(stowage && stowage.cargoMaxKg > 0);
    // Review B-139: A full hold (`cargoMaxKg > 0 && freeHoldTonnes === 0`) shows 0 t free, never 100 t.
    const estHoldTonnes = hasHoldCap ? mkt.freeHoldTonnes : 100;
    const estHoldGrossMinor = oreSaleMinor(mkt, estHoldTonnes);
    const burnTonnes = parseGroundPassageBurnTonnes(s.passage);
    const roundTripFuelTonnes = burnTonnes > 0 ? burnTonnes * 2 : 0;
    const creditsPerFuelTonne =
      roundTripFuelTonnes > 0
        ? Math.round(estHoldGrossMinor / 100 / roundTripFuelTonnes)
        : 0;
    const ev: GroundSiteYieldEvaluation<T> = {
      site: s,
      oreLabel: mkt.oreLabel,
      bestBidMinor: mkt.bestBidMinor,
      bestPortLabel: mkt.bestPortLabel,
      yieldGrade: grade,
      yieldScore: mkt.bestBidMinor * mult,
      estHoldTonnes,
      estHoldGrossMinor,
      burnTonnes,
      roundTripFuelTonnes,
      creditsPerFuelTonne,
    };
    byLetter.set(s.letter, ev);
    ranked.push(ev);
  }
  ranked.sort((a, b) => {
    if (b.yieldScore !== a.yieldScore) return b.yieldScore - a.yieldScore;
    if (b.creditsPerFuelTonne !== a.creditsPerFuelTonne) {
      return b.creditsPerFuelTonne - a.creditsPerFuelTonne;
    }
    const aBurn = a.burnTonnes > 0 ? a.burnTonnes : Number.MAX_SAFE_INTEGER;
    const bBurn = b.burnTonnes > 0 ? b.burnTonnes : Number.MAX_SAFE_INTEGER;
    if (aBurn !== bBurn) return aBurn - bBurn;
    return a.site.letter.localeCompare(b.site.letter);
  });
  const bestOverall = ranked[0] ?? null;
  const bestHop = ranked.find((r) => !r.site.here && Boolean(r.site.venue)) ?? bestOverall;
  return { byLetter, ranked, bestOverall, bestHop };
}

// ── Wave MQ: Space Asteroid Mining Ore-Family Target Options ─────────────────

export interface SpectralOreFamilyOption {
  familyToken: string;
  oreSlug: string;
  oreLabel: string;
  bestBidMinor: number;
  bestBidQty: number;
  bestPortLabel: string;
  isLiveBulletin: boolean;
  isPrimaryDefault: boolean;
  isTopValue: boolean;
}

/**
 * Wave MQ: Returns all legal server ore-family targets for an asteroid rock's spectral class
 * (`M-TYPE` -> `metals`, `strategic_elements`; `C-TYPE` -> `volatiles`, `carbon_feedstock`;
 * `S-TYPE` -> `metals`), priced against live Daily Port Bulletins.
 */
export function getSpectralOreFamilyOptions(
  spectralCode: string | null | undefined,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
): SpectralOreFamilyOption[] {
  const s = (spectralCode ?? "").trim().toUpperCase();
  if (!s) return [];

  let defs: Array<{ familyToken: string; washKey: string; isPrimaryDefault: boolean }>;
  if (s.startsWith("M")) {
    defs = [
      { familyToken: "metals", washKey: "metals", isPrimaryDefault: true },
      { familyToken: "strategic_elements", washKey: "strategic", isPrimaryDefault: false },
    ];
  } else if (s.startsWith("C")) {
    defs = [
      { familyToken: "volatiles", washKey: "volatiles", isPrimaryDefault: true },
      { familyToken: "carbon_feedstock", washKey: "carbon", isPrimaryDefault: false },
    ];
  } else if (s.startsWith("S")) {
    defs = [{ familyToken: "metals", washKey: "metals", isPrimaryDefault: true }];
  } else {
    return [];
  }

  const out: SpectralOreFamilyOption[] = [];
  let maxBid = -1;
  let maxIdx = -1;
  for (const d of defs) {
    const q = resolveWashFamilyOreMarket(d.washKey, trade, null);
    if (!q) continue;
    out.push({
      familyToken: d.familyToken,
      oreSlug: q.oreSlug,
      oreLabel: q.oreLabel,
      bestBidMinor: q.bestBidMinor,
      bestBidQty: q.bestBidQty,
      bestPortLabel: q.bestPortLabel,
      isLiveBulletin: q.isLiveBulletin,
      isPrimaryDefault: d.isPrimaryDefault,
      isTopValue: false,
    });
    if (q.bestBidMinor > maxBid) {
      maxBid = q.bestBidMinor;
      maxIdx = out.length - 1;
    }
  }
  if (maxIdx >= 0 && out[maxIdx]) {
    out[maxIdx]!.isTopValue = true;
  }
  return out;
}

// ── Wave MR: Solar System Chart Orbital Asteroid Mining Clusters ─────────────

export interface OrbitalMiningClusterSummary {
  clusterId: string;
  label: string;
  zone: "Core" | "Frontier";
  tenureSummary: string;
  anchorBody: string;
  rockComposition: string;
  hasMType: boolean;
  isSyndicateHeld: boolean;
  topOreLabel: string;
  topBidMinor: number;
  bestPortLabel: string;
  freeHoldTonnes: number;
  estFullHoldMinor: number;
  /** Review B-208: Optional estimated one-way transit seconds/fuel to the cluster's anchor body. */
  transitSeconds?: number | null;
  transitFuelTonnes?: number | null;
  estNetRunMinor?: number;
  autopilotCommand: string;
}

export interface OrbitalClusterTransitContext {
  currentBodyId?: string | null;
  routes?: ReadonlyArray<{
    to?: string | null;
    body?: string | null;
    loaded?: {
      total_s?: number | null;
      burn_t?: number | null;
      totalSeconds?: number | null;
      burnTonnes?: number | null;
    } | null;
    empty?: {
      total_s?: number | null;
      burn_t?: number | null;
      totalSeconds?: number | null;
      burnTonnes?: number | null;
    } | null;
  }> | null;
}

/**
 * Wave MR + Review B-208: Evaluates the 4 canonical orbital asteroid mining clusters
 * (`crates/tacsim/content/lane/ceres_phobos.json`) against live Daily Port Bulletins,
 * ship hold capacity, and optional transit distance/fuel, ranking best net-value belts first.
 */
export function evaluateOrbitalMiningClusters(
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
  transit?: OrbitalClusterTransitContext | null,
): OrbitalMiningClusterSummary[] {
  const defs: Array<{
    clusterId: string;
    label: string;
    zone: "Core" | "Frontier";
    tenureSummary: string;
    anchorBody: string;
    rockComposition: string;
    spectrals: string[];
    isSyndicateHeld: boolean;
  }> = [
    {
      clusterId: "ceres_halo",
      label: "Ceres Halo",
      zone: "Core",
      tenureSummary: "Patrolled Commons",
      anchorBody: "ceres",
      rockComposition: "C / S / C",
      spectrals: ["C-TYPE", "S-TYPE"],
      isSyndicateHeld: false,
    },
    {
      clusterId: "kirkwood_gap_3_1",
      label: "Kirkwood 3:1 Gap",
      zone: "Frontier",
      tenureSummary: "Open Claims",
      anchorBody: "ceres",
      rockComposition: "S / M / C",
      spectrals: ["S-TYPE", "M-TYPE", "C-TYPE"],
      isSyndicateHeld: false,
    },
    {
      clusterId: "pallas_inclined_belt",
      label: "Pallas Inclined Belt",
      zone: "Frontier",
      tenureSummary: "Syndicate + Open",
      anchorBody: "pallas",
      rockComposition: "S / M / S",
      spectrals: ["S-TYPE", "M-TYPE"],
      isSyndicateHeld: true,
    },
    {
      clusterId: "saturn_b_ring_edge",
      label: "Saturn B-Ring Edge",
      zone: "Frontier",
      tenureSummary: "Open Claims",
      anchorBody: "titan",
      rockComposition: "C / C / S",
      spectrals: ["C-TYPE", "S-TYPE"],
      isSyndicateHeld: false,
    },
  ];

  const maxT = stowage && stowage.cargoMaxKg > 0 ? Math.round(stowage.cargoMaxKg / 1000) : 0;
  const usedT = stowage ? Math.floor(Math.max(0, stowage.cargoKg) / 1000) : 0;
  // Review B-139: Only default to 100t when stowage is absent (`maxT <= 0`); a full hold shows 0t free.
  const freeHold = maxT > 0 ? Math.max(0, maxT - usedT) : 100;
  const estTonnes = freeHold;

  const currentBodyNorm = (transit?.currentBodyId ?? "").trim().toLowerCase();
  const routeList = transit?.routes ?? null;
  // Propellant reference cost (~50cr/t = 5,000 minor) for round-trip fuel adjustment in Best Belt ranking.
  const PROP_REF_MINOR_PER_T = 5_000;
  const resolveAnchorTransit = (
    anchorBody: string,
  ): { transitSeconds: number | null; transitFuelTonnes: number | null; distanceRank: number } => {
    const anchorNorm = anchorBody.trim().toLowerCase();
    if (currentBodyNorm && currentBodyNorm === anchorNorm) {
      return { transitSeconds: 0, transitFuelTonnes: 0, distanceRank: 0 };
    }
    if (routeList && routeList.length > 0) {
      for (const r of routeList) {
        const toNorm = (r.to ?? "").trim().toLowerCase();
        const bodyNorm = (r.body ?? "").trim().toLowerCase();
        if (toNorm === anchorNorm || bodyNorm === anchorNorm) {
          const p = r.loaded ?? r.empty;
          const rawSecs = p?.total_s ?? p?.totalSeconds;
          const rawBurn = p?.burn_t ?? p?.burnTonnes;
          const secs =
            typeof rawSecs === "number" && Number.isFinite(rawSecs)
              ? Math.max(0, Math.round(rawSecs))
              : null;
          const burn =
            typeof rawBurn === "number" && Number.isFinite(rawBurn)
              ? Math.max(0, Math.ceil(rawBurn))
              : null;
          return {
            transitSeconds: secs,
            transitFuelTonnes: burn,
            distanceRank: secs !== null ? secs : burn !== null ? burn * 100 : 1_000_000,
          };
        }
      }
    }
    // Canonical solar distance fallback when chart routes are absent (inner belt < outer Saturn ring).
    const fallbackRank = anchorNorm === "ceres" ? 1 : anchorNorm === "pallas" ? 2 : 3;
    return { transitSeconds: null, transitFuelTonnes: null, distanceRank: fallbackRank * 1_000_000 };
  };

  const out: Array<OrbitalMiningClusterSummary & { _distRank: number }> = defs.map((d) => {
    let topOreLabel = "Metal Ore";
    let topBidMinor = 0;
    let topBidQty = 0;
    let bestPortLabel = "Ceres Freeport";
    let hasMType = false;
    for (const spec of d.spectrals) {
      if (spec === "M-TYPE") hasMType = true;
      for (const opt of getSpectralOreFamilyOptions(spec, trade)) {
        if (opt.bestBidMinor > topBidMinor) {
          topBidMinor = opt.bestBidMinor;
          topBidQty = opt.bestBidQty;
          topOreLabel = opt.oreLabel;
          bestPortLabel = opt.bestPortLabel;
        }
      }
    }
    // Review B-203: Cap full-hold payout by live port bid intake (`bid_qty`, e.g. 12t strategic ore).
    const sellableTonnes = topBidQty > 0 ? Math.min(estTonnes, topBidQty) : estTonnes;
    const estFullHoldMinor = topBidMinor * sellableTonnes;
    const tr = resolveAnchorTransit(d.anchorBody);
    const roundTripFuelCostMinor =
      tr.transitFuelTonnes !== null ? tr.transitFuelTonnes * 2 * PROP_REF_MINOR_PER_T : 0;
    const estNetRunMinor = Math.max(0, estFullHoldMinor - roundTripFuelCostMinor);
    return {
      clusterId: d.clusterId,
      label: d.label,
      zone: d.zone,
      tenureSummary: d.tenureSummary,
      anchorBody: d.anchorBody,
      rockComposition: d.rockComposition,
      hasMType,
      isSyndicateHeld: d.isSyndicateHeld,
      topOreLabel,
      topBidMinor,
      bestPortLabel,
      freeHoldTonnes: estTonnes,
      estFullHoldMinor,
      transitSeconds: tr.transitSeconds,
      transitFuelTonnes: tr.transitFuelTonnes,
      estNetRunMinor,
      autopilotCommand: `+helm/autopilot ${d.clusterId}`,
      _distRank: tr.distanceRank,
    };
  });

  out.sort((a, b) => {
    const netA = estTonnes > 0 ? (a.estNetRunMinor ?? a.estFullHoldMinor) : a.topBidMinor;
    const netB = estTonnes > 0 ? (b.estNetRunMinor ?? b.estFullHoldMinor) : b.topBidMinor;
    if (netB !== netA) return netB - netA;
    if (a._distRank !== b._distRank) return a._distRank - b._distRank;
    if (b.topBidMinor !== a.topBidMinor) return b.topBidMinor - a.topBidMinor;
    if (a.isSyndicateHeld !== b.isSyndicateHeld) return a.isSyndicateHeld ? 1 : -1;
    if (a.zone !== b.zone) return a.zone === "Core" ? -1 : 1;
    return a.label.localeCompare(b.label);
  });
  return out.map(({ _distRank: _ignored, ...rest }) => rest);
}

export type OrbitalClusterZoneFilter = "all" | "core" | "frontier";

/**
 * Wave NP: Filters ranked orbital mining clusters by zone risk posture (`all`, `core`, `frontier`).
 */
export function filterOrbitalMiningClusters(
  clusters: readonly OrbitalMiningClusterSummary[],
  filter: OrbitalClusterZoneFilter,
): OrbitalMiningClusterSummary[] {
  if (filter === "all") return [...clusters];
  if (filter === "core") return clusters.filter((c) => c.zone === "Core");
  return clusters.filter((c) => c.zone === "Frontier");
}
