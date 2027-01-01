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

import { goodAmount, partyIn, type TradeParty } from "./fullHold";
import { icRate } from "./icRate.svelte";
import {
  bestPostedBid,
  BODIES,
  type BodyId,
  CLUSTERS,
  CONSTANTS,
  COOP,
  type GoodId,
  goodRef,
  GOODS,
  lockerCrewDays,
  MARKET_PORT_IDS,
  PORT_IDS,
  type PortId,
  PORTS,
  postedBid,
  postedWorth,
  type RecipeId,
  RECIPES,
  ROUTES,
  UNITS,
} from "./reference";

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
  /** What a unit sold into a bid is worth to the seller, after the port's part and a duty, but before the Co-op's share. */
  netUnitMinor?: number;
  unit: string;
  unitPriceMinor: number;
  unitPriceText: string;
  funded: boolean;
  isPersonal?: boolean;
  /** Who posted it. Nothing from an older server. */
  party?: TradeParty;
  /** The server sells this lot only whole (`is_exact_lot`). */
  soldWhole?: boolean;
  isPrivate?: boolean;
  /** The shop that deals in the good, by its id. Null when no shop does, or the server says no shops. */
  shop?: string | null;
}

/** A shop of the port: a name, a keeper and rooms for some of its goods. */
export interface PortShop {
  id: string;
  name: string;
  /** Null while the person is not in this world. */
  keeperId: string | null;
  keeperName: string | null;
  /** The first room is the keeper's. */
  rooms: { roomEntry: string; roomName: string }[];
  /** Its list stands apart: of its bids the whole port has only those for what lies in the hold. */
  ownList: boolean;
}

export interface BerthGallerySnapshot {
  portEntry: string | null;
  dockedCount: number;
  dockedHulls: DockedHullSummary[];
  ownHull: string | null;
  ownHullName: string | null;
  ownHullDockedHere: boolean;
}

const BERTH_STATES = ["docked", "settled", "under_way", "free_flight", "elsewhere"] as const;

/** Where a ship is, in the feed's own words. */
export type BerthState = (typeof BERTH_STATES)[number];

/** Null for a word that is not there or that this client does not know. */
const berthStateOf = (word: unknown): BerthState | null =>
  BERTH_STATES.find((known) => known === word) ?? null;

/** A part of a passage: the drive burns, is off, or brakes, until so long after the departure. */
export interface FlightPhase {
  kind: "burn" | "coast" | "brake";
  untilIcSecs: number;
}

export interface PortVoyageSnapshot {
  status: "under_way" | "departing";
  origin?: string | null;
  destination: string;
  leg: number;
  legs: number;
  etaIcDays: string;
  etaRealSeconds?: number | null;
  progressPermille?: number;
  /** The whole passage in order, all legs together. Null when she flies no plan of her own. */
  phases?: readonly FlightPhase[] | null;
  capturedAtMs?: number;
  /** Her clearance is filed and the passage cannot begin. Null when the server did not say. */
  isHeld?: boolean | null;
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

/** One passage on the sky chart in view, with a full hold: how long it takes, the days of stores for each person, and the fuel. */
export interface PassageHere {
  secs: number;
  soloDays: number;
  burnT: number;
}

/** The passages of the sky chart in view: the port that they start from, and one for each venue that it clears for. */
export interface PassagesInView {
  port: string;
  to: Readonly<Record<string, PassageHere>>;
  /** The fuel that a departure from that port keeps aboard for maneuvers, beside the burn. */
  maneuverT?: number;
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
  /** The shops of the port, none away from one or from an older server. */
  shops?: readonly PortShop[];
  hasMore: boolean;
  nextAfterId: number | null;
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
  /** The port or the pad where she lies, as people call it. */
  hullPortName?: string | null;
  /** Where she is. Null when the server did not say. */
  berthState?: BerthState | null;
  /** The venue words this port clears a ship for, from the sky chart. None while the chart is of another port. */
  clearedVenues?: readonly string[] | null;
  /** The passages from this port, under the same rule. */
  passages?: PassagesInView | null;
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

/**
 * The port or site that `raw` names in full: by its venue word (`luna`), its name (`Aitken Highport`), its place
 * in the pack (`aitken_highport`) or its port entry (`luna_port`). Two sites are called Commons and two names hold
 * "Freeport", so a part of a name is no match (53a B-082). It says how a port is called and never where a ship can go:
 * that is in `destinations` of `port.passage`.
 */
export function venueNamed(raw: string | null | undefined): { id: PortId; label: string } | null {
  const snake = (name: string): string => name.trim().toLowerCase().replace(/[\s-]+/g, "_");
  const key = snake(raw ?? "").replace(/_port$/, "");
  const id = PORT_IDS.find((port) => port === key || snake(PORTS[port].name) === key);
  return id ? { id, label: PORTS[id].name } : null;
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

/** The goods as the server ships them, until its own table comes (`tacsim.content`). */
export function buildFallbackGoodsTable(): Map<string, GoodItemDef> {
  return new Map(
    Object.entries(GOODS).map(([id, good]) => [
      id,
      {
        id,
        label: good.label,
        goodClass: good.class,
        ledgerUnit: good.unit,
        massKgPerUnit: good.mass_kg,
        volumeLPerUnit: good.volume_l,
        stowage: good.stowage,
        isConsumable: good.consumable,
        referencePriceCr: good.reference_minor / 100,
      },
    ]),
  );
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

export function emptyStowageSnapshot(): StowageSnapshot {
  return {
    cargoKg: 0,
    cargoMaxKg: UNITS.dray.cargo_kg,
    cargoL: 0,
    cargoMaxL: UNITS.dray.cargo_l,
    propellantKg: 0,
    propellantMaxKg: UNITS.dray.propellant_kg,
    provisionsCrewDays: 0,
    provisionsMaxCrewDays: lockerCrewDays("dray"),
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
    creditsText: "unknown",
    hasCreditBalance: false,
    asks: [],
    bids: [],
    hasMore: false,
    nextAfterId: null,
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
      fallbackVenue,
    venue: asStr(r["venue"], fallbackVenue),
    quantity: Math.max(
      0,
      Math.trunc(asNum(r["available_qty"], asNum(r["qty"], asNum(r["quantity"], 0)))),
    ),
    ...(typeof r["wanted_qty"] === "number" ? { wantedQuantity: r["wanted_qty"] } : {}),
    ...(typeof r["net_unit_minor"] === "number" ? { netUnitMinor: r["net_unit_minor"] } : {}),
    unit: asStr(r["unit"], goodDef ? goodDef.ledgerUnit : "t"),
    unitPriceMinor,
    unitPriceText,
    funded: asBool(r["funded"], true),
    isPersonal: asBool(r["is_personal"], false),
    ...partyIn(r["party"]),
    soldWhole: asBool(r["is_exact_lot"], false),
    isPrivate: asBool(r["is_private"], false),
    shop: asStr(r["shop"]) || null,
  };
}

const parseShops = (raw: unknown): PortShop[] =>
  (asArr(raw) ?? []).flatMap((item) => {
    const shop = asObj(item);
    const id = shop ? asStr(shop["id"]) : "";
    if (!shop || !id) return [];
    const rooms = (asArr(shop["rooms"]) ?? []).map(asObj);
    return {
      id,
      name: asStr(shop["name"], id),
      keeperId: asStr(shop["keeper_id"]) || null,
      keeperName: asStr(shop["keeper_name"]) || null,
      rooms: rooms.flatMap((room) => (room ? { roomEntry: asStr(room["room_entry"]), roomName: asStr(room["room_name"]) } : [])),
      ownList: shop["own_list"] === true,
    };
  });

/**
 * Decodes a `port.trade` keyframe as the server builds it
 * (`tacsim::client_sync::build_port_trade_frame`; the shared fixture
 * `fixtures/port/port_trade.json` is a real frame, held to the live shape by
 * tacsim's `port_trade_frame_matches_the_clients_shared_fixture`). 48e L8
 * (clients:G2): reads the server's exact keys — `balance_minor`, `port_name`,
 * `listings[].available_qty`, `next_after`, `ship.hull_name`,
 * `ship.hull_id`, `ship.stowage`, `berth.docked_hulls` — cleanly.
 */
export function decodePortTradeFeed(
  data: unknown,
  goodsById: ReadonlyMap<string, GoodItemDef>,
  previous: PortTradeSnapshot,
  appendPage = false,
  /** The board is open and reads its further pages again, so their rows stay until then (plan PT7). */
  keepsRows = false,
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
    (hasCreditBalance ? formatMinorCredits(creditsMinor) : previous.creditsText);

  const hasListingsField =
    Array.isArray(root["listings"]) ||
    Array.isArray(root["asks"]) ||
    Array.isArray(root["bids"]);
  // The board and the locker are those of one port. In another one they are unread until an answer has them.
  const held =
    venueId === previous.venueId
      ? previous
      : { asks: [], bids: [], shops: [], hasMore: false, nextAfterId: null, locker: null };
  // A page goes from its `after` down to its `next_after`, and says all that is on the board there.
  const from = appendPage ? asNum(asObj(root["params"])?.["after"], 0) : Number.POSITIVE_INFINITY;
  const to = asNum(root["next_after"], 0);
  const above = ({ listingId }: PortListingRow): boolean => !hasListingsField || listingId >= from;
  const below = ({ listingId }: PortListingRow): boolean => hasListingsField && (appendPage || keepsRows) && listingId < to;
  const asks: PortListingRow[] = held.asks.filter(above);
  const bids: PortListingRow[] = held.bids.filter(above);
  const shops = Array.isArray(root["listings"]) ? parseShops(root["shops"]) : (held.shops ?? []);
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

  // The pages behind this one are read again next. Where the board reads no further by itself, their rows would stay old.
  if (asks.length + bids.length < BOARD_READS) {
    asks.push(...held.asks.filter(below));
    bids.push(...held.bids.filter(below));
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
  if (!hasListingsField) {
    // An answer without the board says nothing of its pages.
    ({ hasMore, nextAfterId } = held);
  } else if ("next_after" in root) {
    const na = root["next_after"];
    if (typeof na === "number" && Number.isFinite(na) && na > 0 && na < from) {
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
      const rawReal = vObj["eta_real_seconds"];
      const etaRealSeconds =
        typeof rawReal === "number" && Number.isFinite(rawReal) && rawReal >= 0
          ? Math.trunc(rawReal)
          : null;
      const progressPermille = Math.max(
        0,
        Math.min(1000, Math.trunc(asNum(vObj["progress_permille"], 0))),
      );
      voyage = {
        status,
        origin,
        destination,
        leg,
        legs,
        etaIcDays,
        etaRealSeconds,
        progressPermille,
        phases: flightPhases(vObj["phases"]),
        capturedAtMs: Date.now(),
        isHeld: typeof vObj["is_held"] === "boolean" ? vObj["is_held"] : null,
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

  let locker: PortLockerSnapshot | null = held.locker ?? null;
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
      massLimitKg: Math.max(1, asNum(lkObj["mass_limit_kg"], CONSTANTS.locker_kg)),
      volumeL: Math.max(0, asNum(lkObj["volume_l"], 0)),
      volumeLimitL: Math.max(1, asNum(lkObj["volume_limit_l"], CONSTANTS.locker_l)),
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
    shops,
    hasMore,
    nextAfterId,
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
    hullPortName: hullObj
      ? asStr(hullObj["port_name"]) || null
      : shipCleared
        ? null
        : (previous.hullPortName ?? null),
    berthState: hullObj
      ? berthStateOf(hullObj["berth_state"])
      : shipCleared
        ? null
        : (previous.berthState ?? null),
    voyage,
    berth,
    marketBulletins,
    locker,
    simulator,
  };
}

/** How many listings the board reads by itself while it is open. More come with a press. */
export const BOARD_READS = 100;

/** Whether the open board reads its next page now, one after another. The rows behind a changed page do not count. */
export function readsOn(trade: Pick<PortTradeSnapshot, "asks" | "bids" | "hasMore" | "nextAfterId">): boolean {
  const next = trade.nextAfterId;
  if (!trade.hasMore || next === null) return false;
  return [...trade.asks, ...trade.bids].filter((row) => row.listingId >= next).length < BOARD_READS;
}

/**
 * Computes exact remaining hold/tank/locker capacity in units for a listing (may be 0 when full).
 */
export function computeRemainingFitUnits(
  row: Pick<PortListingRow, "goodId">,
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

/** The `phases` of a feed, or null when it has none. */
export function flightPhases(value: unknown): FlightPhase[] | null {
  const phases = (asArr(value) ?? []).flatMap((entry): FlightPhase[] => {
    const { kind, until_ic_secs: until } = asObj(entry) ?? {};
    return (kind === "burn" || kind === "coast" || kind === "brake") && typeof until === "number" ? [{ kind, untilIcSecs: until }] : [];
  });
  return phases.length > 0 ? phases : null;
}

/** The part of the passage that she is in at `progress01`: the first one that is not over. */
function phaseAt(phases: readonly FlightPhase[], progress01: number): { at: number; index: number } {
  const at = progress01 * phases.at(-1)!.untilIcSecs;
  const index = phases.findIndex((phase) => at < phase.untilIcSecs);
  return { at, index: index < 0 ? phases.length - 1 : index };
}

/**
 * What she does now and what comes next, or null when nobody sent her phases. `fixtures/passage.json` has the same words
 * for all three clients.
 */
export function flightWords(phases: readonly FlightPhase[] | null | undefined, progress01: number): string | null {
  if (!phases?.length) return null;
  const { at, index } = phaseAt(phases, progress01);
  const { kind, untilIcSecs } = phases[index]!;
  if (kind === "brake") return "Brake";
  const minutes = Math.max(1, Math.floor((untilIcSecs - at) / icRate() / 60));
  const left = minutes < 60 ? `${minutes}m` : `${Math.floor(minutes / 60)}h ${String(minutes % 60).padStart(2, "0")}m`;
  if (kind === "coast") return `Coast, brakes in ${left}`;
  return `Burn, ${phases[index + 1]?.kind === "coast" ? "drive off" : "turns"} in ${left}`;
}

export type OrbitalFlipBurnPhase = "departing" | "accel" | "coast" | "flip" | "brake" | "approach";

export interface OrbitalFlipBurnTelemetry {
  phase: OrbitalFlipBurnPhase;
  label: string;
  /** Ship exterior yaw in degrees (0 = nose prograde, 180 = nose retrograde for braking burn). */
  yawDeg: number;
  /** Fusion drive plume intensity multiplier (throttled down through the 50% turnover flip). */
  plumeScale: number;
}

const ACCEL = { phase: "accel", label: "Accel burn", yawDeg: 0, plumeScale: 0.96 } as const;
const BRAKE = { phase: "brake", label: "Braking burn", yawDeg: 180, plumeScale: 1.04 } as const;
const APPROACH = { phase: "approach", label: "Final approach", yawDeg: 180, plumeScale: 0.58 } as const;

/** How far she has turned at `t` of the turn, in degrees. */
const turnedDeg = (t: number): number => Math.round(t * t * (3 - 2 * t) * 180 * 10) / 10;

/** The turn from the burn to the brake, at `t` of it. */
const flipAt = (t: number): OrbitalFlipBurnTelemetry => ({
  phase: "flip",
  label: "Flip turnover",
  yawDeg: turnedDeg(t),
  // Dip fusion plume cleanly at exact 50% midpoint turnover (t = 0.5).
  plumeScale: 0.2 + Math.abs(t - 0.5) * 2 * 0.65,
});

/** The phase as the server's plan has it. She turns in the last tenth of a coast, or about the middle of a leg without one. */
function phaseOfPlan(phases: readonly FlightPhase[], progress01: number): OrbitalFlipBurnTelemetry {
  const { at, index } = phaseAt(phases, progress01);
  const startOf = (of: number): number => phases[of - 1]?.untilIcSecs ?? 0;
  const { kind, untilIcSecs } = phases[index]!;
  if (kind === "coast") {
    const done = (at - startOf(index)) / (untilIcSecs - startOf(index));
    return { phase: "coast", label: "Coast", yawDeg: turnedDeg(Math.max(0, done - 0.9) * 10), plumeScale: 0 };
  }
  /** Where `at` lies in the turn about the end of the burn `burn`: 6% of its leg, and outside 0 to 1 when she does not turn. */
  const turn = (burn: number): number => {
    const width = (phases[burn + 1]!.untilIcSecs - startOf(burn)) * 0.06;
    return (at - phases[burn]!.untilIcSecs) / width + 0.5;
  };
  if (kind === "burn") return phases[index + 1]?.kind === "brake" && turn(index) >= 0 ? flipAt(turn(index)) : ACCEL;
  if (phases[index - 1]?.kind === "burn" && turn(index - 1) < 1) return flipAt(turn(index - 1));
  return index === phases.length - 1 && progress01 >= 0.9 ? APPROACH : BRAKE;
}

/**
 * Classifies a corridor voyage's brachistochrone flip-and-burn flight phase from normalized
 * progress `[0, 1]` (Wave 169):
 *   - `departing`: clearing station berth
 *   - `accel` (`[0.00, 0.47)`): acceleration torch burn prograde (`0 deg` yaw)
 *   - `flip` (`[0.47, 0.53)`): midpoint 180 deg turnover, torch throttled down
 *   - `brake` (`[0.53, 0.90)`): deceleration torch burn retrograde (`180 deg` yaw)
 *   - `approach` (`[0.90, 1.00]`): final braking approach to destination station (`180 deg` yaw)
 *
 * These limits are for a passage without `phases`. One that has them goes by them ({@link phaseOfPlan}).
 */
export function classifyFlipBurnPhase(
  isDeparting: boolean,
  progress01: number,
  phases?: readonly FlightPhase[] | null,
): OrbitalFlipBurnTelemetry {
  const p = Number.isFinite(progress01) ? Math.max(0, Math.min(1, progress01)) : 0;
  if (isDeparting) {
    return {
      phase: "departing",
      label: "Clearing station",
      yawDeg: 0,
      plumeScale: 1.28,
    };
  }
  if (phases?.length) return phaseOfPlan(phases, p);
  if (p < 0.47) return ACCEL;
  if (p < 0.53) return flipAt((p - 0.47) / 0.06);
  return p < 0.9 ? BRAKE : APPROACH;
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
 * when available, and the port's posted bids until a bulletin comes.
 */
export function estimateDestinationCargoPayout(
  destPort: string | null | undefined,
  stowage: StowageSnapshot,
  marketBulletins?: MarketBulletinSnapshot | null,
): DestinationCargoPayout | null {
  if (!destPort) return null;
  const d = destPort.trim().toLowerCase();
  const port = MARKET_PORT_IDS.find((id) => id === resolveCanonicalVenuePortId(d)) ?? null;
  // One that was read and names no good is a bulletin too: then no port has a price.
  const hasBulletins = marketBulletins != null;
  if (!port && !hasBulletins) return null;

  let destLabel = port ? PORTS[port].name : destPort.trim();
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
    } else if (!hasBulletins && port) {
      const posted = postedBid(port, slug);
      if (posted) {
        refBidMinor = posted.price_minor;
        sellableQty = Math.min(info.qty, posted.cap);
      }
    }
    if (refBidMinor <= 0 || sellableQty <= 0) continue;
    const gross = sellableQty * refBidMinor;
    estGrossMinor += gross;
    parts.push({ gross, text: `${goodAmount(slug, sellableQty)} ${info.name}` });
  }
  if (estGrossMinor <= 0) return null;

  parts.sort((a, b) => b.gross - a.gross);
  return {
    destLabel,
    estGrossMinor,
    itemSummary: parts.map((p) => p.text).join(" + "),
  };
}

/** What one port pays for a hold, and how long the flight there takes: 0 for this port, null when no chart shows it. */
export interface PortPayout {
  portId: string;
  destLabel: string;
  grossMinor: number;
  secs: number | null;
}

/** Every port that pays for something in `stowage`, the nearest first. What it pays is before the fuel. */
export function portPayouts(
  stowage: StowageSnapshot,
  marketBulletins: MarketBulletinSnapshot | null | undefined,
  here: string | null,
  passages: PassagesInView | null | undefined,
): PortPayout[] {
  return MARKET_PORT_IDS.flatMap((portId) => {
    const payout = estimateDestinationCargoPayout(portId, stowage, marketBulletins);
    if (!payout || payout.estGrossMinor <= 0) return [];
    const secs = portId === here ? 0 : here === null ? null : flightSecs(passages, here, portId);
    return [{ portId, destLabel: payout.destLabel, grossMinor: payout.estGrossMinor, secs }];
  }).sort((a, b) => nearestFirst(a.secs, b.secs));
}

export interface BestDestinationCargoPayout {
  portId: string;
  payout: DestinationCargoPayout;
}

/**
 * Wave LV: Evaluates stowed commercial & mined cargo across all the ports
 * (preferring live Daily Port Bulletin bids) and returns the highest-grossing port.
 */
export function estimateBestDestinationCargoPayout(
  stowage: StowageSnapshot | null | undefined,
  marketBulletins?: MarketBulletinSnapshot | null,
): BestDestinationCargoPayout | null {
  if (!stowage) return null;
  let best: BestDestinationCargoPayout | null = null;
  for (const portId of MARKET_PORT_IDS) {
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
  const maxTankT = Math.max(1, Math.floor(Math.max(0, stowage.propellantMaxKg ?? UNITS.dray.propellant_kg) / 1000));
  const maxStoresD = Math.max(1, Math.floor(Math.max(0, stowage.provisionsMaxCrewDays ?? lockerCrewDays("dray"))));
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

export function formatRealTransitDuration(icSeconds: number): string {
  if (!Number.isFinite(icSeconds) || icSeconds <= 0) return "";
  const realSec = Math.max(60, Math.round(icSeconds / icRate()));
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
 * It has the full name: only by that does the server tell that the person left while the player typed.
 */
export function applyNpcAddressPrefill(currentInput: string, targetName: string): string {
  const addr = primaryActorName(targetName);
  if (!addr) return "say ";
  const prefix = `say ${addr}, `;
  const trimmed = (currentInput ?? "").trimStart();
  if (!trimmed) return prefix;

  if (trimmed.toLowerCase().startsWith("say ")) {
    const afterSay = trimmed.slice(4).trimStart();
    if (!afterSay) return prefix;
    // A name can have a nickname in quotes; a separator inside quoted speech ends no name.
    const sepMatch = /^[^",:]{1,64}(?:"[^",:]*"[^",:]*)?[,:]\s*(.*)$/.exec(afterSay);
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
): { chips: RoomNpcAddressChip[] } {
  if (!contents || contents.length === 0 || !npcIds || npcIds.size === 0) {
    return { chips: [] };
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
  return { chips };
}

// ── Wave L: In-Transit Living Bridge Light-Delay Relay Lag Telemetry ──────────

/** How far from the sun a body is: a moon as far as its planet. */
function solarAu(body: BodyId): number {
  const { orbit_au, parent } = BODIES[body];
  return parent === null ? orbit_au : solarAu(parent as BodyId);
}

/** Of a port that a player or a line names in any way: its venue word, the first word of its name, or its body. */
function resolvePortOrbitalAu(raw: string | null | undefined): number {
  const s = (raw ?? "").trim().toLowerCase();
  // Two ports are called Commons, so a whole name comes first.
  const named =
    PORT_IDS.find((id) => PORTS[id].name.toLowerCase() === s) ??
    PORT_IDS.find((id) => [id, PORTS[id].name.toLowerCase().split(" ")[0]!, PORTS[id].body].some((word) => s.includes(word)));
  if (named) return solarAu(PORTS[named].body as BodyId);
  return solarAu(s in BODIES ? (s as BodyId) : "ceres");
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

export const COOP_DEFAULT_SHARE_PERMILLE = COOP.share_permille;

export const PERSONAL_SALE_CUT_PERMILLE = CONSTANTS.sale_cut_permille;
export const PERSONAL_SALE_LEVY_PERMILLE = CONSTANTS.sale_levy_permille;

// What the Co-op's share is measured by (`proceeds.rs`, B-198): the programme's fixed price first, then the ask of the
// house that it names, then the catalog.
const COOP_FIXED_REFERENCE_MINOR: Readonly<Record<string, number>> = COOP.fixed_reference_minor;
const COOP_REFERENCE_MINOR: Readonly<Record<string, number>> = COOP.reference_minor;

/**
 * What the Co-op takes of a sale out of this hold: nothing without a charter, else the share of the pilot's own papers
 * (300 for one who signed while the Republic held the approach), else the usual one while the papers are not read. The
 * server's flag of the hold is what counts, also while a buyout waits.
 */
export function coopSharePermilleOf(
  stowage: { charterLocked?: boolean } | null | undefined,
  statement?: { hasStatement: boolean; sharePermille: number } | null,
): number {
  if (!stowage?.charterLocked) return 0;
  return statement?.hasStatement && statement.sharePermille > 0 ? statement.sharePermille : COOP_DEFAULT_SHARE_PERMILLE;
}

export function resolveGoodReferencePriceMinor(
  goodSlug: string | null | undefined,
  stowage?: { cargoLines?: readonly { good: string; label?: string | null; referenceMinor?: number }[] } | null,
  goodsById?: ReadonlyMap<string, GoodItemDef> | null,
  fallbackBidMinor = 0,
): number {
  const slug = canonicalCargoGoodSlug(goodSlug);
  if (!slug) return 0;
  // 1. The programme's fixed price.
  const fixed = COOP_FIXED_REFERENCE_MINOR[slug];
  if (typeof fixed === "number" && fixed > 0) return fixed;
  // 2. The ask of the house that the program names. The lot carries the catalog's price, which is another one for some goods.
  const named = COOP_REFERENCE_MINOR[slug];
  if (typeof named === "number" && named > 0) return named;
  // 3. The catalog's price, on a lot or built in.
  for (const line of stowage?.cargoLines ?? []) {
    const g = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (g === slug && typeof line.referenceMinor === "number" && line.referenceMinor > 0) {
      return Math.round(line.referenceMinor);
    }
  }
  const builtIn = goodRef(slug)?.reference_minor;
  if (typeof builtIn === "number" && builtIn > 0) return builtIn;
  // 4. A good that only the server's own table has.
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

/** What `tonnes` of the ore bring at the quote's bid: no more of it than the bid takes (53a B-041). */
export function oreSaleMinor(
  quote: Pick<WashFamilyOreMarketQuote, "bestBidMinor" | "bestBidQty">,
  tonnes: number,
): number {
  return quote.bestBidMinor * Math.min(tonnes, quote.bestBidQty);
}

/** The ore of a mineral wash family, or null for a word that names none. */
function washFamilyOre(family: string | null | undefined): { oreSlug: string; oreLabel: string } | null {
  switch ((family ?? "").trim().toLowerCase()) {
    case "carbon":
    case "carbon_ore":
    case "carbon_feedstock":
    case "carbon feedstock":
      return { oreSlug: "carbon_ore", oreLabel: "Carbon Ore" };
    case "metals":
    case "metal":
    case "metal_ore":
    case "metal ore":
      return { oreSlug: "metal_ore", oreLabel: "Metal Ore" };
    case "volatiles":
    case "ice":
    case "ice_ore":
    case "ice ore":
      return { oreSlug: "ice_ore", oreLabel: "Ice Ore" };
    case "strategic":
    case "strategic_ore":
    case "strategic_elements":
    case "strategic elements":
      return { oreSlug: "strategic_ore", oreLabel: "Strategic Ore" };
    default:
      return null;
  }
}

/**
 * Wave LY: Resolves the highest public port bid (of the Daily Port Bulletin, or the posted one while no
 * bulletin is read; null when the bulletin has none) and estimated full-hold payout for a Ground Chart
 * mineral wash family (`carbon`, `metals`, `volatiles`, `strategic`). The port is the one that pays
 * the most for `loadTonnes`: the free hold, or 100 t without one.
 */
export function resolveWashFamilyOreMarket(
  family: string | null | undefined,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
  loadTonnes?: number,
): WashFamilyOreMarketQuote | null {
  const ore = washFamilyOre(family);
  if (!ore) return null;
  const { oreSlug, oreLabel } = ore;

  const maxT = stowage && stowage.cargoMaxKg > 0 ? Math.round(stowage.cargoMaxKg / 1000) : 0;
  const usedT = stowage ? Math.floor(Math.max(0, stowage.cargoKg) / 1000) : 0;
  const freeHoldTonnes = Math.max(0, maxT - usedT);
  const load = loadTonnes ?? (maxT > 0 ? Math.max(1, freeHoldTonnes) : 100);
  const bestQuote = getBestBulletinBid(trade, oreSlug, false, load);
  const posted = trade?.marketBulletins ? null : bestPostedBid(oreSlug, load);
  const bid = bestQuote
    ? { bestBidMinor: bestQuote.bestBidMinor!, bestBidQty: bestQuote.bidQty, bestPortLabel: bestQuote.portName || titleCaseGoodSlug(bestQuote.portId) }
    : posted && { bestBidMinor: posted.bid.price_minor, bestBidQty: posted.bid.cap, bestPortLabel: PORTS[posted.port].name };
  if (!bid) return null;

  return {
    oreSlug,
    oreLabel,
    ...bid,
    isLiveBulletin: bestQuote !== null,
    freeHoldTonnes,
    estFullHoldMinor: oreSaleMinor(bid, freeHoldTonnes),
  };
}

// ── Wave MZ: Ground Chart Multi-Family Wash Price Matrix & Best-Wash Recommender ─

export interface GroundWashFamilyOption {
  family: string;
  label: string;
  oreLabel: string;
  /** Null when no port bids for the ore: the player can still pick the family. */
  quote: WashFamilyOreMarketQuote | null;
  isActive: boolean;
  isBest: boolean;
}

export interface GroundWashFamilyComparison {
  options: GroundWashFamilyOption[];
  active: GroundWashFamilyOption | null;
  best: (GroundWashFamilyOption & { quote: WashFamilyOreMarketQuote }) | null;
  bestBeatsActive: boolean;
  deltaOverActiveMinor: number;
}

const hasQuote = (opt: GroundWashFamilyOption): opt is GroundWashFamilyOption & { quote: WashFamilyOreMarketQuote } =>
  opt.quote !== null;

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
    const ore = washFamilyOre(fam);
    if (!ore) continue;
    const quote = resolveWashFamilyOreMarket(fam, trade, stowage);
    seen.add(fam);
    rawOptions.push({
      family: fam,
      label: fam.charAt(0).toUpperCase() + fam.slice(1),
      oreLabel: ore.oreLabel,
      quote,
      isActive: fam === activeKey,
      isBest: false,
    });
  }

  if (rawOptions.length === 0) return null;

  let best: GroundWashFamilyComparison["best"] = null;
  let active: GroundWashFamilyOption | null = null;
  for (const opt of rawOptions) {
    if (opt.isActive) active = opt;
    if (hasQuote(opt) && (!best || opt.quote.bestBidMinor > best.quote.bestBidMinor)) {
      best = opt;
    }
  }
  if (best && rawOptions.length > 1) {
    best.isBest = true;
  }

  const activeBid = active?.quote?.bestBidMinor ?? 0;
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

/** What the port's house posts for a good, for the time before the first bulletin is read. */
function postedRefBid(destPort: string, goodSlug: string): { bidMinor: number; bidQty: number } | null {
  const port = MARKET_PORT_IDS.find((id) => id === resolveCanonicalVenuePortId(destPort.trim().toLowerCase()));
  const posted = port && postedBid(port, goodSlug);
  return posted ? { bidMinor: posted.price_minor, bidQty: posted.cap } : null;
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
  if (!net.hasBasis) return "cost unknown, before fuel";
  const whole = Math.floor(Math.abs(net.netPnlMinor) / 100);
  const profit =
    net.netPnlMinor > 0 ? `+${whole}cr over cost` : net.netPnlMinor < 0 ? `${whole}cr under cost` : "at cost";
  return `${profit}${net.hasUnknownCost ? ", some cost unknown" : ""}, before fuel`;
}

/**
 * The profit that the destination would pay on the stowed cargo with a known cost: what was paid,
 * or nothing for ore the player mined.
 */
export function estimateDestinationCargoNetPnl(
  destPort: string | null | undefined,
  stowage: StowageSnapshot | null | undefined,
  marketBulletins?: MarketBulletinSnapshot | null,
  opts?: { coopSharePermille?: number },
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
    // The same prices as in the payout above.
    const bidInfo = marketBulletins
      ? resolveDestinationRefBidMinor(destPort, slug, marketBulletins)
      : postedRefBid(destPort, slug);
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
        coopSharePermille: opts?.coopSharePermille,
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

const ORE_DISPLAY_NAMES: Readonly<Record<string, string>> = {
  strategic_ore: "Strategic Ore",
  metal_ore: "Metal Ore",
  carbon_ore: "Carbon Ore",
  ice_ore: "Ice Ore",
};

/** The recipe that takes one good alone and makes the next of it. The players have none for volatiles (B-81). */
export const MILL_RECIPES = {
  metal_ore: "metals",
  ice_ore: "volatiles",
  carbon_ore: "carbon_feedstock",
  metals: "structural_alloys",
} as const satisfies Partial<Record<GoodId, RecipeId>>;

export interface MillBatch {
  recipeId: RecipeId;
  inQty: number;
  outGood: GoodId;
  outQty: number;
}

/** What one batch takes and makes when `good` alone is milled, or null when no recipe does that. */
export function millBatch(good: string): MillBatch | null {
  const recipeId = (MILL_RECIPES as Readonly<Record<string, RecipeId>>)[good];
  if (!recipeId) return null;
  const recipe = RECIPES[recipeId];
  return {
    recipeId,
    inQty: recipe.inputs[0]!.qty,
    outGood: recipe.output as GoodId,
    outQty: recipe.output_qty,
  };
}

/** What `qty` units bring at the posted bid that pays the most: only for a time when no bulletin is read. */
function postedSaleMinor(good: string, qty: number): number {
  const posted = bestPostedBid(good, qty);
  return posted ? postedWorth(posted.bid, qty) : 0;
}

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

  const candidatePorts = new Set<string>(MARKET_PORT_IDS);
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
    let portLabel = PORTS[pid as PortId]?.name ?? titleCaseGoodSlug(pid);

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
        const posted = pid in PORTS ? postedBid(pid as PortId, slug) : null;
        if (posted) {
          bid = posted.price_minor;
          bidQtyCap = posted.cap;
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
      return { text: `${qty}t ${ORE_DISPLAY_NAMES[slug] ?? titleCaseGoodSlug(slug)}`, weight: postedSaleMinor(slug, qty) };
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
        let portLabel = PORTS[pid as PortId]?.name ?? titleCaseGoodSlug(pid);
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
          const posted = pid in PORTS ? postedBid(pid as PortId, slug) : null;
          if (posted) {
            bid = posted.price_minor;
            bidQtyCap = posted.cap;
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

  // Wave OC: Compare the raw ore's sale with milling full batches at the works.
  let hasCraftableMillBatch = false;
  let topRecipeId: string | null = null;
  let topRecipeBatches = 0;
  let topRecipeUpliftMinor = 0;

  /** What `qty` units fetch at the port that pays the most for that many. */
  const bestSaleValueMinor = (slug: string, qty: number): number => {
    const quotes =
      trade?.marketBulletins?.byGood?.[slug] ?? trade?.marketBulletins?.byGood?.[`tacsim:${slug}`];
    if (!trade?.marketBulletins?.byGood) return postedSaleMinor(slug, qty);
    const best = bestPaying(quotes ?? [], qty, quotedBid);
    return best ? priceFromBook([quotedBid(best)], qty).totalMinor : 0;
  };

  for (const [slug, qty] of oreQty.entries()) {
    const rawAllValue = bestSaleValueMinor(slug, qty);
    const rule = millBatch(slug);
    if (!rule) continue;
    const batches = Math.min(99, Math.floor(qty / rule.inQty));
    if (batches < 1) continue;
    hasCraftableMillBatch = true;
    const remainderOre = qty - batches * rule.inQty;
    const milledValue =
      bestSaleValueMinor(rule.outGood, batches * rule.outQty) + bestSaleValueMinor(slug, remainderOre);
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
 * Wave MI: Resolves the live market ore bid for a reading's ore, or for the family of the site's wash
 * when it has none, plus estimated rig hopper and free hold payouts.
 */
export function resolveSurfaceReadingOreMarket(
  family: string | null,
  fallbackFamily: string | null | undefined,
  trade: Pick<PortTradeSnapshot, "marketBulletins"> | null | undefined,
  stowage?: StowageSnapshot | null,
  hopperLoadedTonnes = 0,
  hopperCapacityTonnes = 0,
): SurfaceReadingOreMarketQuote | null {
  const base = resolveWashFamilyOreMarket(family ?? fallbackFamily ?? "", trade ?? null, stowage ?? null);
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

const ROUTE_LEGS: ReadonlySet<string> = new Set(Object.values(ROUTES).map(({ from, to }) => `${from} ${to}`));

/** Whether a ship can clear from one port straight for the other. A route has one direction, and not each has its way back. */
export const hasRoute = (from: string, to: string): boolean =>
  ROUTE_LEGS.has(`${resolveCanonicalVenuePortId(from)} ${resolveCanonicalVenuePortId(to)}`);

/** The flight time of the chart in view between two ports, in IC seconds, or null when it shows none. */
export const flightSecs = (passages: PassagesInView | null | undefined, from: string, to: string): number | null =>
  passages?.port === resolveCanonicalVenuePortId(from) ? (passages.to[resolveCanonicalVenuePortId(to)]?.secs ?? null) : null;

/** For {@link Array.sort}: the nearest port first, and those of an unknown flight time last. */
export const nearestFirst = (a: number | null, b: number | null): number =>
  a === b ? 0 : a === null ? 1 : b === null ? -1 : a - b;

/**
 * A list of runs, sorted with the best first, as goods: the best good first, and all its buyers together, the nearest
 * first. `limit` counts goods and not rows.
 */
export function listByGood<T>(rows: readonly T[], of: (row: T) => { good: string; secs: number | null }, limit = 0): T[] {
  const groups = new Map<string, T[]>();
  for (const row of rows) {
    const { good } = of(row);
    const group = groups.get(good);
    if (group) group.push(row);
    else groups.set(good, [row]);
  }
  const goods = [...groups.values()].slice(0, limit > 0 ? limit : undefined);
  return goods.flatMap((group) => group.sort((a, b) => nearestFirst(of(a).secs, of(b).secs)));
}

/** Whether the feed's ship is docked at this port, so that a sale or a delivery takes from its hold. */
export function shipDockedHere(
  trade: { hullDocked?: boolean; hullPort?: string | null; venueId?: string | null } | null | undefined,
): boolean {
  return (
    Boolean(trade?.hullDocked) &&
    resolveCanonicalVenuePortId(trade?.hullPort) === resolveCanonicalVenuePortId(trade?.venueId)
  );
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
  passage_burn_t: number | null;
  here?: boolean;
  best_family: string | null;
  best_grade: string | null;
}

export interface GroundSiteYieldEvaluation<T extends GroundChartSiteInput = GroundChartSiteInput> {
  site: T;
  oreLabel: string;
  bestBidMinor: number;
  bestPortLabel: string;
  /** Null for a site of which the player has no reading. */
  yieldGrade: string | null;
  yieldScore: number;
  estHoldTonnes: number;
  estHoldGrossMinor: number;
  /** For the way out alone. The way home with ore takes more, and nobody knows it yet. */
  burnTonnes: number;
  creditsPerFuelTonne: number;
}

/** How much of a full hold each grade is worth in the ranking. A site without a reading comes after a lean one. */
const GRADE_WORTH: Readonly<Record<string, number>> = { rich: 1.5, fair: 1, lean: 0.6, barren: 0 };
const UNREAD_WORTH = 0.5;

/**
 * Wave MN: Scores planetary ground chart landing sites by live wash-ore market valuation,
 * yield grade multiplier, and the fuel of the way out (`cr/fuel t`), returning both per-site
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
    const mkt = resolveWashFamilyOreMarket(s.best_family ?? activeFamily ?? "", trade, stowage);
    if (!mkt || mkt.bestBidMinor <= 0) continue;
    const worth = GRADE_WORTH[s.best_grade ?? ""] ?? UNREAD_WORTH;
    const hasHoldCap = Boolean(stowage && stowage.cargoMaxKg > 0);
    // Review B-139: A full hold (`cargoMaxKg > 0 && freeHoldTonnes === 0`) shows 0 t free, never 100 t.
    const estHoldTonnes = hasHoldCap ? mkt.freeHoldTonnes : 100;
    const estHoldGrossMinor = oreSaleMinor(mkt, estHoldTonnes);
    const burnTonnes = s.passage_burn_t ?? 0;
    const creditsPerFuelTonne = burnTonnes > 0 ? Math.round(estHoldGrossMinor / 100 / burnTonnes) : 0;
    const ev: GroundSiteYieldEvaluation<T> = {
      site: s,
      oreLabel: mkt.oreLabel,
      bestBidMinor: mkt.bestBidMinor,
      bestPortLabel: mkt.bestPortLabel,
      yieldGrade: s.best_grade,
      yieldScore: mkt.bestBidMinor * worth,
      estHoldTonnes,
      estHoldGrossMinor,
      burnTonnes,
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
  /** 0 when no port bids for the ore: the player can still pick it. */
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
  let maxBid = 0;
  let maxIdx = -1;
  for (const d of defs) {
    const q = resolveWashFamilyOreMarket(d.washKey, trade, null);
    out.push({
      familyToken: d.familyToken,
      ...washFamilyOre(d.washKey)!,
      bestBidMinor: q?.bestBidMinor ?? 0,
      bestBidQty: q?.bestBidQty ?? 0,
      bestPortLabel: q?.bestPortLabel ?? "",
      isLiveBulletin: q?.isLiveBulletin ?? false,
      isPrimaryDefault: d.isPrimaryDefault,
      isTopValue: false,
    });
    if (q && q.bestBidMinor > maxBid) {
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
    full?: { total_s: number; burn_t: number } | null;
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
  const defs = CLUSTERS.map((cluster) => {
    const held = cluster.rocks.some((rock) => rock.tenure === "held");
    const spectrals = [...new Set(cluster.rocks.map((rock) => rock.spectral))];
    return {
      clusterId: cluster.id,
      label: cluster.label,
      zone: cluster.zone as "Core" | "Frontier",
      tenureSummary: cluster.rocks.every((rock) => rock.tenure === "commons")
        ? "Patrolled Commons"
        : held
          ? "Syndicate + Open"
          : "Open Claims",
      anchorBody: cluster.anchor_body,
      rockComposition: cluster.rocks.map((rock) => rock.spectral[0]).join(" / "),
      spectrals,
      isSyndicateHeld: held,
    };
  });

  const maxT = stowage && stowage.cargoMaxKg > 0 ? Math.round(stowage.cargoMaxKg / 1000) : 0;
  const usedT = stowage ? Math.floor(Math.max(0, stowage.cargoKg) / 1000) : 0;
  // Review B-139: Only default to 100t when stowage is absent (`maxT <= 0`); a full hold shows 0t free.
  const freeHold = maxT > 0 ? Math.max(0, maxT - usedT) : 100;
  const estTonnes = freeHold;

  const currentBodyNorm = (transit?.currentBodyId ?? "").trim().toLowerCase();
  const routeList = transit?.routes ?? null;
  // What the fuel of the way out costs, for the ranking of the belts. The way home with ore takes more.
  const PROP_REF_MINOR_PER_T = GOODS.propellant.reference_minor;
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
          const secs = r.full?.total_s ?? null;
          return { transitSeconds: secs, transitFuelTonnes: r.full?.burn_t ?? null, distanceRank: secs ?? 1_000_000 };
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
    const estNetRunMinor = Math.max(0, estFullHoldMinor - (tr.transitFuelTonnes ?? 0) * PROP_REF_MINOR_PER_T);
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
