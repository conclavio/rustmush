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

/** The port or site whose whole name stands last in `text`: where a job from the board goes, or where its work is. */
export function lastVenueIn(text: string | null | undefined): (typeof CORRIDOR_DESTINATIONS)[number] | null {
  const low = (text ?? "").toLowerCase();
  const at = (venue: (typeof CORRIDOR_DESTINATIONS)[number]): number => low.lastIndexOf(venue.label.toLowerCase());
  return CORRIDOR_DESTINATIONS.filter((venue) => at(venue) >= 0).sort((a, b) => at(b) - at(a))[0] ?? null;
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

/** A part is held as its own lot and never loose (the server's `PART_PREFIX`). */
export function isPartGood(good: string): boolean {
  return canonicalCargoGoodSlug(good).startsWith("tacsim.part.");
}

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

export interface SellableCargoOffer {
  bid: PortListingRow;
  heldQty: number;
  sellQty: number;
  unit: string;
  grossMinor: number;
  sellAll: boolean;
}

function canonicalCargoGoodSlug(raw: string | null | undefined): string {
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

export interface DestinationCargoPayout {
  destLabel: string;
  totalTonnes: number;
  estGrossMinor: number;
  itemSummary: string;
}

function findBulletinBidForPort(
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

export type ExchangeQuickFilter = "all" | "in_hold" | "profitable";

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
export const PERSONAL_LISTING_FEE_PERMILLE = 10;
/** The least listing fee at a port, 10 cr (`berth.rs`, `LISTING_FLOOR_CR`). */
export const PERSONAL_LISTING_FEE_FLOOR_MINOR = 1_000;

/** What a personal listing of `grossMinor` costs to post (53a B-235). */
export function personalListingFeeMinor(grossMinor: number): number {
  if (grossMinor <= 0) return 0;
  return Math.max(PERSONAL_LISTING_FEE_FLOOR_MINOR, Math.floor((grossMinor * PERSONAL_LISTING_FEE_PERMILLE) / 1000));
}

export const PERSONAL_SALE_CUT_PERMILLE = 30;
export const PERSONAL_SALE_LEVY_PERMILLE = 10;
export const PORT_LOCKER_MAX_KG = 20_000;
export const PORT_LOCKER_MAX_L = 40_000;

// Review B-198: Co-op fixed programme reference prices (`crates/tacsim/content/lane/ceres_phobos.json:2845`)
// take precedence over `goods.json` `reference_major` per `crates/tacsim/src/port/proceeds.rs:166-179`.
const COOP_FIXED_REFERENCE_MINOR: Readonly<Record<string, number>> = {
  metal_ore: 3_500,
  ice_ore: 1_750,
};

// Review B-198: Corridor reference vendor asks (`crates/tacsim/content/lane/ceres_phobos.json:2835-2844`)
// used by `proceeds.rs:199-222` before falling back to `goods.json` `reference_major`.
const DEFAULT_GOOD_REFERENCE_MINOR: Readonly<Record<string, number>> = {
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

function titleCaseGoodSlug(slug: string): string {
  return slug
    .split("_")
    .filter(Boolean)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join(" ");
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

/**
 * What an estimate from market prices leaves out. Only the server has a works's fee and a hull's whole bill:
 * `+works/quote` and `+yard/quote` give them.
 */
export const BEFORE_WORKS_FEE = "before works fee";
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
