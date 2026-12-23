// Reactive Svelte 5 store for the Web 3D Station/Ship Viewport & Diegetic Port UI.
// Lazily syncs `tacsim.content` packs and `port.trade` over the existing WebSocket
// without altering `GameApp`'s pinned `hydrationQueries` sequence.

import { SKY_CHART_FEED, type ChartFrame } from "../chart";
import type { NarrativeKind, ObjRef, RichText, RoomView } from "../proto";
import { plainText } from "../render";
import { storageGet, storageSet } from "../storage";
import { tacsimAudio } from "../tacsim/audio";
import {
  AVATAR_FEED,
  clampAvatarProfile,
  clearLocalAvatar,
  createDefaultAvatar,
  encodeAvatarSpec,
  loadLocalAvatar,
  parseAvatarSpec,
  saveLocalAvatar,
  type AvatarProfile,
} from "../tacsim/avatar";
import {
  consumeChatOfferKey,
  foldChatOffersFromLine,
  JOB_LISTING_RE,
  sanitizeChatOfferProse,
  type ChatOfferAction,
  type PlayerText,
} from "../tacsim/chatOffers";
import {
  foldAccountStandingLines,
  foldActiveContractsLines,
  foldActiveRosterLines,
  foldBayLines,
  foldCoopStatementLines,
  foldCoreLines,
  foldDebtLines,
  foldIndustryOrderLines,
  foldJobBoardLines,
  foldMarketDepthLines,
  foldMarketHistoryLine,
  foldMiningClaimsLines,
  foldPersonalMarketLines,
  foldInventoryLotsLines,
  foldMarketDirectoryLines,
  foldPilotConditionLines,
  foldSailingOrderLines,
  foldSalvageDeskLines,
  foldSortieBoardLines,
  foldTreasuryGovernanceLines,
  foldFleetCustodyLines,
  foldFacilityWorkOrderLines,
  foldExtractionDeskLines,
  foldWreckAndLedgerLines,
  foldAutonomyAndCaptivesLines,
  foldCorridorAtlasAndClockLines,
  foldMindMarketLines,
  foldSortiePlanningAndStationLines,
  foldJourneyAndMindWorkshopLines,
  formatMindInfoCommand,
  MIND_JOB_QUEUED_RE,
  MIND_SAVED_RE,
  parseJourneyAndMindWorkshopLines,
  foldRecoveryAndContactsLines,
  foldCampaignForcesAndOpsLines,
  deskListOf,
  isValidHullDbref,
  marketHistoryAsked,
  MARKET_HISTORY_NONE_RE,
  parseMarketHistoryLines,
  SequentialBatchDispatcher,
  startDeskList,
  type MarketHistorySource,
} from "../tacsim/economyLines";
import {
  mergeSimHistoryReplays,
  parseSimHistoryMatchLines,
  type SimHistoryReplayEntry,
} from "../tacsim/groundCombatTactics";
import {
  areRoomsConnectedWithinHops,
  buildFallbackDray,
  buildFallbackFreeport,
  buildFallbackOocArea,
  contextualQuickActions,
  decodeTacsimRoomAmbient,
  filterVisibleRoomActors,
  findShipExitPath,
  mergeCastPackIntoNeighborhood,
  normalizeUnitId,
  parseNeighborhoodPack,
  parseShipUnitJson,
  resolveDynamicDockTarget,
  resolveShipCompartmentFromRoom,
  resolveStationPackAndEntry,
  type AtlasNeighborhoodPack,
  type DecodedRoomAmbient,
  type DockedHullSummary,
  type QuickActionItem,
  type QuickActionQuestContext,
  type ShipUnitTemplate,
  type VisibleRoomActor,
} from "../tacsim/spatial";
import {
  beginOneClickBuy,
  buildFallbackGoodsTable,
  computeTradeStateDeltas,
  CORRIDOR_DESTINATIONS,
  decodePortTradeFeed,
  emptyPortTradeSnapshot,
  formatOneClickAtomicBuyCommand,
  formatOneClickSellCommand,
  isPartGood,
  parseGoodsJson,
  PORT_TRADE_FEED,
  resolvePendingQuoteFromFeed,
  goodCodeNamed,
  suggestUniqueHullName,
  venueNamed,
  TACSIM_CONTENT_FEED,
  type GoodItemDef,
  type PendingQuoteLatch,
  type PortListingRow,
  type PortTradeSnapshot,
  type TradeStateDelta,
} from "../tacsim/trade";
import { isHelpPage } from "../tacsim/tradeHelp";
import {
  accumulateSpaceCombatTally,
  decodeSpaceFireFeed,
  emptyOrbitalClusterAssayState,
  emptySpaceFireSnapshot,
  foldOrbitalMiningAssayLine,
  parsePicketEvent,
  parseSpaceCombatEvent,
  type OrbitalClusterAssayState,
  type SpaceCombatEvent,
  type SpaceCombatTally,
  type SpaceFireSnapshot,
} from "../tacsim/space-fire";
import {
  buildFactionInspectCommand,
  buildStandingInspectCommand,
  emptyWorldAffairsState,
  foldWorldAffairsOutput,
  selectWorldFaction,
  type WorldAffairsState,
} from "../tacsim/worldAffairs";
import {
  buildBlackBoxCommand,
  emptySquadAndLogState,
  foldSquadAndLogOutput,
  prepareFreshBlackBox,
  prepareFreshPartyQuery,
  type SquadAndLogState,
} from "../tacsim/squadAndLog";
import {
  emptyQuartersAndRelayState,
  foldQuartersAndRelayOutput,
  prepareFreshHome,
  prepareFreshRelayReceipts,
  type QuartersAndRelayState,
} from "../tacsim/quartersAndRelay";
import {
  buildTicketReadCommand,
  emptyComplianceAndTicketsState,
  foldComplianceAndTicketsOutput,
  prepareFreshRecord,
  type ComplianceAndTicketsState,
} from "../tacsim/complianceAndTickets";
import {
  emptyTravelSeatsOrdersState,
  foldTravelSeatsOrdersOutput,
  prepareFreshOrdersQuery,
  type TravelSeatsOrdersState,
} from "../tacsim/travelSeatsOrders";
import {
  buildIntelQueryCommand,
  buildNpcLoreCommand,
  buildNpcRelationshipCommand,
  buildRecapCommand,
  emptySceneAndNpcIntelState,
  foldSceneAndNpcIntelOutput,
  prepareLoreQuery,
  prepareRecapQuery,
  prepareRelationshipQuery,
  type SceneAndNpcIntelState,
} from "../tacsim/sceneAndNpcIntel";
import {
  buildMusterCommand,
  emptyRelayFoundryAndMusterState,
  foldRelayFoundryAndMusterOutput,
  type RelayFoundryAndMusterState,
} from "../tacsim/relayFoundryAndMuster";
import {
  emptyFieldAndRigsState,
  foldFieldAndRigsOutput,
  isUnsolicitedFieldPushLine,
  type FieldAndRigsState,
} from "../tacsim/fieldAndRigs";
import {
  buildProposalShowCommand,
  emptyWorldgenBuilderState,
  foldWorldgenBuilderOutput,
  type WorldgenBuilderState,
} from "../tacsim/worldgenBuilder";

export const SCENE_3D_PREF_KEY = "rustmush.scene3d";
export const PACK_IN_FLIGHT_TIMEOUT_MS = 5_000;
export const PACK_RETRY_BASE_DELAY_MS = 1_000;
export const PACK_MAX_RETRIES = 4;

export type TacsimModalKind =
  | "coop"
  | "trade"
  | "inventory"
  | "sailing"
  | "npc"
  | "sim"
  | "rig"
  | "detail"
  | "avatar"
  | "world"
  | "squad"
  | null;

export interface TacsimTransportHooks {
  hasPanel: (feed: string) => boolean;
  subscribePanel: (feed: string, params?: Record<string, unknown>) => boolean;
  sendCommand: (line: string) => void;
  /** Optional silent read-only UI query path (skips echoing raw CLI commands to scrollback). */
  sendSilentQuery?: (line: string) => void;
  selfCharacterId: () => string | null;
  /** Optional active character display name for self-scoped system parsers (B-22). */
  selfCharacterName?: () => string | null;
  /** Writes a line of the client's own in the main scrollback. */
  notice?: (text: string) => void;
  /** Optional session/server/character scope key to partition pack caches across switches. */
  sessionScopeKey?: () => string | null;
}

export type PendingSysParserFamily =
  | "marketHistory"
  | "marketDepth"
  | "jobBoard"
  | "industry"
  | "debts"
  | "sailingOrders"
  | "coopStatement"
  | "activeRoster"
  | "activeContracts"
  | "salvageDesk"
  | "treasuryDesk"
  | "fleetCustody"
  | "facilityWorkOrders"
  | "extractionDesk"
  | "wreckAndLedger"
  | "autonomyAndCaptives"
  | "corridorAtlas"
  | "mindMarket"
  | "sortiePlanning"
  | "journeyWorkshop"
  | "recoveryAndContacts"
  | "campaignForcesOps"
  | "personalMarket"
  | "inventoryLots"
  | "marketDirectory"
  | "bayReport"
  | "coreDesk"
  | "accountStanding"
  | "sortieBoard"
  | "pilotCondition"
  | "miningClaims"
  | "orbitalAssay"
  | "worldAffairs"
  | "squadAndLog"
  | "quartersAndRelay"
  | "complianceAndTickets"
  | "travelSeatsOrders"
  | "sceneAndNpcIntel"
  | "relayFoundryAndMuster"
  | "fieldAndRigs"
  | "worldgenBuilder"
  | "simHistory";

/** The panels that list another person's words: notes, tickets, recaps, intel and ship orders. */
const PLAYER_TEXT_PANELS: ReadonlySet<PendingSysParserFamily> = new Set([
  "squadAndLog",
  "complianceAndTickets",
  "sceneAndNpcIntel",
  "travelSeatsOrders",
  "recoveryAndContacts",
]);

export interface ObserveSysResult {
  consumedBySilentQuery: boolean;
}

interface PendingSysQuery {
  expiresAtMs: number;
  /** Only the desk asked, so the scrollback leaves the answer out. */
  silent: boolean;
  /** The desk asked last, by itself. The panel shows the answer, so the strip of server lines leaves it out. */
  deskAsked: boolean;
}

const PENDING_QUERY_WINDOW_MS = 6_000;
const UI_QUERY_THROTTLE_MS = 2_500;
const MAIL_HEADER_START_RE = /^MAIL:\s+Message\s+\d+\s+in\s+/i;
const MAIL_HEADER_LINE_RE = /^(?:From|To|Date|Subject|In-Reply-To|Transit):/i;
const RECAP_HEADER_RE = /^Recap of .+ \(scene #\d+\)/i;

// The server's own lines on a hull, each from its first word to its last (`tacsim/src/port/ship.rs`,
// `voyage.rs`). A name, a note or an invitation that only holds such words moves no hull.
/** A hull's name as the Registry admits it (`port/coop.rs`, `name_shape_ok`). */
const HULL = "(?<hull>[A-Za-z][A-Za-z0-9 '.-]{0,31})";
/** A port's name, or a cluster's with its id: `Ceres Halo (ceres_halo)` (`voyage.rs`, `venue_name`). */
const DEST = "[^.,;()]+(?: \\([a-z0-9_.]+\\))?";
const DEPARTS = "(?:; departs \\d\\d:\\d\\d UTC \\(in [^()]+\\))?\\.\\r?$";
const UNDER_WAY_RE = new RegExp(
  `^${HULL} \\([^()]+\\): under way for (?<dest>${DEST}), leg (\\d+) of (\\d+); ` +
    `arrives in ([0-9.]+) IC days(?:, about ([^.]+))?\\.\\r?$`,
  "m",
);
const CLEARANCE_RE = new RegExp(
  `^Clearance granted\\. .+ crew-days committed; the ${HULL} is under way for ` +
    `(?<dest>${DEST}), arrival in ([0-9.]+) IC days\\.\\r?$`,
  "m",
);
const LOCK_SEALS_RE = new RegExp(
  `^The ${HULL}'s lock seals\\. (?:Berth clamps release; |The pad drops away under the drive\\.)`,
  "m",
);
const AT_PORT_RES = [
  new RegExp(`^${HULL} docks at [^.;()]+\\.\\r?$`, "m"),
  new RegExp(`^\\d\\d:\\d\\d UTC ${HULL} (?:docked|settled on the pad) at [^.;()]+\\.`, "m"),
  new RegExp(`^${HULL} \\([^()]+\\): (?:docked|settled on the pad at) [^.;()]+${DEPARTS}`, "m"),
  new RegExp(
    `^Aboard the ${HULL} \\([^()]+\\), (?:docked|settled on the pad) at [^.;()]+${DEPARTS}`,
    "m",
  ),
];
const TOW_LOCK_RE = /^\[SALVAGE\] Tow line locked to disabled derelict (#\d+)/;
const CLAMP_LOCK_RE =
  /^(?:\[DOCKING\] Hard dock and magnetic collar seal confirmed on derelict [^#]*\((#\d+)\)|Collar hard-docked to derelict (#\d+))/;
const TOW_RELEASE_RE =
  /^(?:\[SALVAGE\] Tow line and collar clamp released|No active tow line or collar clamp)/;

/**
 * Review B-01: Maps an outbound command sent by this client to the specific text-parser
 * families authorized to consume its system reply lines.
 */
export function classifyPendingParserFamilies(rawCmd: string): PendingSysParserFamily[] {
  const trimmed = (rawCmd ?? "").trim();
  if (!trimmed) return [];
  const head = (trimmed.split(/\s+/)[0] ?? "").toLowerCase();
  const out: PendingSysParserFamily[] = [];
  if (head === "+market/history") out.push("marketHistory");
  else if (head === "+market/depth") out.push("marketDepth");
  else if (head === "+market/jobs") out.push("jobBoard");
  // Review B-161: Include `+market/orders` & `+market/accept` so Open Quotes populate under reply-window scoping.
  else if (
    head === "+market/mine" ||
    head === "+market/post" ||
    head === "+market/bid" ||
    head === "+market/quote" ||
    head === "+market/withdraw" ||
    head === "+market/orders" ||
    head === "+market/accept"
  ) out.push("personalMarket");
  else if (head === "+market/show" || head === "+market/vendors") out.push("marketDirectory");
  else if (
    head === "@inv/lots" ||
    head === "@inv/lot" ||
    head === "@inv/split" ||
    head === "@inv/merge" ||
    head === "@inv/dissolve" ||
    head === "@inv/crystallize"
  ) out.push("inventoryLots");
  else if (head === "+works" || head.startsWith("+works/") || head === "+yard" || head.startsWith("+yard/")) out.push("industry");
  else if (head === "+debts" || head.startsWith("+debts/")) out.push("debts");
  // Review B-161: Include `+ship/plan`, `+ship`, `+ship/hold`, `+ship/undock`, `+ship/lift`.
  else if (
    head === "+ship/orders" ||
    head === "+ship/order" ||
    head === "+ship/plan" ||
    head === "+ship" ||
    head === "+ship/hold" ||
    head === "+ship/undock" ||
    head === "+ship/lift"
  ) {
    out.push("sailingOrders");
    if (head === "+ship") out.push("autonomyAndCaptives");
  }
  else if (head === "+coop" || head.startsWith("+coop/")) out.push("coopStatement");
  else if (head === "+sortie/crew") out.push("jobBoard", "sortieBoard");
  else if (head === "+sortie/condition" || head === "+sortie/extract") out.push("pilotCondition");
  else if (head === "+sortie/contract" || head === "+passage" || head.startsWith("+passage/")) out.push("activeRoster");
  else if (head === "+sortie" || head.startsWith("+sortie/")) out.push("sortieBoard", "activeRoster", "sortiePlanning");
  else if (
    head === "+haul" ||
    head.startsWith("+haul/") ||
    head === "+escort" ||
    head.startsWith("+escort/") ||
    head === "+survey" ||
    head.startsWith("+survey/")
  )
    out.push("activeContracts");
  else if (head === "+salvage" || head.startsWith("+salvage/")) {
    out.push("activeContracts");
    out.push("salvageDesk");
  }
  else if (
    head === "@account" ||
    head.startsWith("@account/") ||
    head === "@econ" ||
    head.startsWith("@econ/") ||
    head === "@hold" ||
    head.startsWith("@hold/") ||
    head === "@obligation" ||
    head.startsWith("@obligation/") ||
    head === "@contract" ||
    head.startsWith("@contract/")
  ) {
    out.push("treasuryDesk");
  }
  else if (
    head === "@asset" ||
    head.startsWith("@asset/") ||
    head === "@vault" ||
    head.startsWith("@vault/") ||
    head === "@unitgrant" ||
    head.startsWith("@unitgrant/")
  ) {
    out.push("fleetCustody");
  }
  else if (
    head === "@facility" ||
    head.startsWith("@facility/") ||
    head === "@wo" ||
    head.startsWith("@wo/")
  ) {
    out.push("facilityWorkOrders");
  }
  else if (
    head === "@deposit" ||
    head.startsWith("@deposit/") ||
    head === "@survey" ||
    head === "@claim" ||
    head.startsWith("@claim/") ||
    head === "@extract" ||
    head.startsWith("@extract/") ||
    head === "@license" ||
    head.startsWith("@license/") ||
    head === "@licence" ||
    head.startsWith("@licence/")
  ) {
    out.push("extractionDesk");
  }
  else if (
    head === "@salvage" ||
    head.startsWith("@salvage/") ||
    head === "@inv/show" ||
    head === "@inv/reservations" ||
    head === "+ship/mind"
  ) {
    out.push("wreckAndLedger");
  }
  else if (
    head === "+ship/posture" ||
    head === "+ship/captives" ||
    head === "+ship/release" ||
    head === "@station/handoff" ||
    head === "@station/release" ||
    head === "@station/cancel"
  ) {
    out.push("autonomyAndCaptives");
    if (head.startsWith("@station/")) out.push("sortiePlanning");
  }
  else if (head === "@station/show") {
    out.push("sortiePlanning");
  }
  else if (
    head === "@corridor" ||
    head.startsWith("@corridor/") ||
    head === "@tacsim/time" ||
    head === "@tacsim/pack" ||
    head === "+market/sell"
  ) {
    out.push("corridorAtlas");
  }
  else if (
    head === "+minds" ||
    head.startsWith("+minds/") ||
    head === "@mind/publish" ||
    head === "@mind/attest" ||
    head === "@mind/fork"
  ) {
    out.push("mindMarket");
  }
  else if (
    head === "@journey" ||
    head.startsWith("@journey/") ||
    head === "@mind" ||
    head.startsWith("@mind/")
  ) {
    out.push("journeyWorkshop");
  }
  else if (
    head === "@recovery" ||
    head.startsWith("@recovery/") ||
    head === "+contacts" ||
    head === "+contact" ||
    head === "+order/report" ||
    head === "@prop/envelopes"
  ) {
    out.push("recoveryAndContacts");
  }
  else if (
    head === "@formation" ||
    head.startsWith("@formation/") ||
    head === "@force" ||
    head.startsWith("@force/") ||
    head === "@op" ||
    head.startsWith("@op/")
  ) {
    out.push("campaignForcesOps");
  }
  else if (head === "+bay" || head.startsWith("+bay/")) {
    out.push("bayReport");
    out.push("wreckAndLedger");
  }
  else if (
    head === "+core" ||
    head.startsWith("+core/")
  )
    out.push("coreDesk");
  else if (head === "+credit" || head === "+licence" || head === "+license" || head.startsWith("+licence/") || head.startsWith("+license/")) out.push("accountStanding");
  // Review B-161: Include `+claim`, `+claim/*`, and `+registry` so Web Mining Claims Portfolio receives replies.
  else if (
    head === "+mine" ||
    head.startsWith("+mine/") ||
    head === "+claim" ||
    head.startsWith("+claim/") ||
    head === "+registry" ||
    head.startsWith("+registry/")
  ) out.push("miningClaims", "orbitalAssay");
  else if (head === "+factions" || head === "+faction" || head.startsWith("+faction/") || head === "+clocks" || head === "+territory" || head === "+operation" || head.startsWith("+operation/") || head === "+chronicle" || head.startsWith("+chronicle/")) out.push("worldAffairs");
  else if (head === "+standing" || head.startsWith("+standing/")) out.push("worldAffairs", "accountStanding");
  // Review B-161: Include `+note/*` (e.g. `+note/del`).
  else if (head === "+party" || head.startsWith("+party/") || head === "+law" || head.startsWith("+law/") || head === "+hull/box" || head === "+notes" || head === "+note" || head.startsWith("+note/")) out.push("squadAndLog");
  // Review B-161: Include `+guest`/`+guest/*` and `+focus`/`+focus/*`.
  else if (head === "+home" || head.startsWith("+home/") || head === "+guest" || head.startsWith("+guest/") || head === "+stations" || head === "+focus" || head.startsWith("+focus/") || head === "+relay" || head.startsWith("+relay/")) {
    out.push("quartersAndRelay");
    if (head === "+stations") out.push("sortiePlanning");
  }
  else if (head === "+record" || head.startsWith("+record/") || head === "+jobs" || head === "+job" || head.startsWith("+job/") || head === "+request") out.push("complianceAndTickets");
  else if (head === "+enduser" || head.startsWith("+enduser/")) out.push("complianceAndTickets", "coreDesk");
  // Review B-161: Include `+intercept`/`+intercept/*`, `+orders/*` (`+orders/ack`), `+crewcall`/`+crewcall/*`.
  else if (head === "+travel" || head.startsWith("+travel/") || head === "+stakeout" || head.startsWith("+stakeout/") || head === "+intercept" || head.startsWith("+intercept/") || head === "+seat" || head.startsWith("+seat/") || head === "+orders" || head.startsWith("+orders/") || head === "+order" || head === "+crewcall" || head.startsWith("+crewcall/")) out.push("travelSeatsOrders");
  else if (head === "+scene" || head.startsWith("+scene/") || head === "+recap" || head.startsWith("+recap/") || head === "+intel" || head.startsWith("+intel/") || head === "+npc" || head.startsWith("+npc/") || head === "+timestop" || head.startsWith("+timestop/")) out.push("sceneAndNpcIntel");
  else if (head === "+relaypair" || head.startsWith("+relaypair/") || head === "+relayfleet" || head.startsWith("+relayfleet/") || head === "+muster" || head.startsWith("+muster/")) out.push("relayFoundryAndMuster");
  else if (head === "+field" || head.startsWith("+field/") || head === "+tv" || head.startsWith("+tv/")) {
    out.push("fieldAndRigs");
    if (head === "+tv" || head.startsWith("+tv/")) out.push("autonomyAndCaptives");
  }
  else if (head === "+build" || head.startsWith("+build/")) out.push("worldgenBuilder");
  else if (head === "sim" && /^sim\s+history\b/i.test(trimmed)) out.push("simHistory");
  return out;
}

/** How long a void offer stays open: ten IC minutes at 24 IC seconds a second (`VOID_WINDOW_IC_S`). */
const VOID_OFFER_MS = 25_000;

function unrefTimer(timer: ReturnType<typeof setTimeout>): ReturnType<typeof setTimeout> {
  if (typeof timer === "object" && timer !== null && "unref" in timer) {
    (timer as { unref?: () => void }).unref?.();
  }
  return timer;
}

function asObj(v: unknown): Record<string, unknown> | null {
  return typeof v === "object" && v !== null && !Array.isArray(v)
    ? (v as Record<string, unknown>)
    : null;
}

function formatArrivalPortDisplayName(raw: string | null | undefined): string | null {
  if (!raw || !raw.trim()) return null;
  const low = raw.trim().toLowerCase();
  if (low === "ceres" || low.includes("ceres")) return "Ceres Freeport";
  if (low === "stickney" || low.includes("stickney")) return "Stickney Yards";
  if (low === "luna" || low.includes("aitken")) return "Aitken Highport";
  if (low === "deimos" || low.includes("voltaire")) return "Voltaire Anchorage";
  if (low === "titan" || low.includes("ligeia")) return "Ligeia Terminal";
  if (low === "isidis" || low.includes("isidis")) return "Isidis Concession";
  return raw.trim();
}

export class TacsimPortStore {
  /** Whether the 3D Scene Viewport split is open on Screen 1. */
  view3dOpen = $state<boolean>(storageGet(SCENE_3D_PREF_KEY) === "1");
  /** Viewport height in pixels (user-resizable). */
  viewportHeightPx = $state<number>(380);
  /** Whether the pilot is currently seated in the Bridge Helm crash couch. */
  seatedAtBridgeHelm = $state<boolean>(false);
  /** Whether the 3D viewport is showing exterior orbital departure / transit cruise. */
  orbitalCruiseView = $state<boolean>(false);
  /** Wall-clock timestamp (ms) when berth clamps released so the station recedes over ~10.5s. */
  departureStartedAtMs = $state<number | null>(null);
  /** Dismissible port name set when an active voyage transitions `under_way -> docked`. */
  recentArrivalPort = $state<string | null>(null);

  /** Active diegetic modal over the Scene screen. */
  activeModal = $state<TacsimModalKind>(null);
  /** Optional focused good id when opening the Inventory / Cargo Manifest modal. */
  selectedInventoryGood = $state<string | null>(null);
  focusedNpc = $state<{ id: string; name: string; bio: string; isNpc: boolean } | null>(null);
  detailModal = $state<{ title: string; body: string } | null>(null);
  modalLog = $state<string[]>([]);
  /** The help page that came while the trade dialog was open. It covers the scrollback, so it shows the page. */
  helpPage = $state.raw<{ title: string; body: string } | null>(null);
  /** The latest whole `+market/history` reply (heading plus every week row). */
  marketHistoryLines = $state<string[]>([]);
  /** The good and the venue of `marketHistoryLines`, from the question that they answer. */
  marketHistorySource = $state<MarketHistorySource | null>(null);
  #marketHistoryAsked: MarketHistorySource[] = [];
  /** Latest `+market/depth` order-book ladder & 7d trade tape reply lines. */
  marketDepthLines = $state<string[]>([]);
  /** Latest `+market/jobs` and `+sortie/crew` reply lines for interactive Job Board cards. */
  jobBoardLines = $state<string[]>([]);
  /** Latest `+works` and `+yard` facility status + active orders for interactive Industry cards. */
  industryOrderLines = $state<string[]>([]);
  /** Latest `+debts` ledger lines for interactive 1-click Pay Debt cards. */
  debtLines = $state<string[]>([]);
  /** Latest `+ship/orders` & `+ship/order` sailing plan itinerary lines. */
  sailingOrderLines = $state<string[]>([]);
  /** Latest `+coop/statement` ledger lines for the visual buyout progress meter. */
  coopStatementLines = $state<string[]>([]);
  /** Latest `+sortie/contract` & `+passage` lines for active crew and passenger roster cards. */
  activeRosterLines = $state<string[]>([]);
  #crewDischarged = "";
  /** Latest `+haul`, `+escort`, `+survey`, & `+salvage/jobs` lines for Active Contracts Portfolio cards. */
  activeContractLines = $state<string[]>([]);
  /** Wave OA: Latest `+salvage` claims, legal recovery, & `+salvage/forsale` dealership lines. */
  salvageDeskLines = $state<string[]>([]);
  /** Wave OE: Latest `@account`, `@econ`, `@hold`, `@obligation`, & `@contract` governance lines. */
  treasuryDeskLines = $state<string[]>([]);
  /** Wave OF: Latest `@asset`, `@vault`, & `@unitgrant` fleet custody lines. */
  fleetCustodyLines = $state<string[]>([]);
  /** Wave OG: Latest `@facility` & `@wo` industrial work-order lines. */
  facilityWorkOrderLines = $state<string[]>([]);
  /** Wave OH: Latest `@deposit`, `@survey`, `@claim`, `@extract`, & `@license` lines. */
  extractionDeskLines = $state<string[]>([]);
  /** Wave OI: Latest `@salvage/*`, `@inv/show|reservations`, & `+ship/mind` lines. */
  wreckAndLedgerLines = $state<string[]>([]);
  /** Wave OJ: Latest `+ship/posture`, `+ship/captives|release`, & `+tv/*` posture/cab/permissions lines. */
  autonomyAndCaptivesLines = $state<string[]>([]);
  /** Wave OK: Latest `@corridor/*`, `+market/sell <obj>=<vendor>`, & `@tacsim/time|pack` lines. */
  corridorAtlasLines = $state<string[]>([]);
  /** Wave OL: Latest `+minds/*` & `@mind/publish|attest|fork` lines. */
  mindMarketLines = $state<string[]>([]);
  /** Wave OM: Latest `+sortie/*` planning/consent/operations & `+stations`/`@station/*` lines. */
  sortiePlanningLines = $state<string[]>([]);
  /** Wave ON: Latest `@journey/*` & `@mind/*` workshop/filing/proving/doctrine lines. */
  journeyWorkshopLines = $state<string[]>([]);
  /** The draft that the check reports on the desk are of. The server's own lines do not name it (53a B-248). */
  mindCheckedDraft = $state("");
  #mindJobDraft = "";
  /** Wave OO: Latest `@recovery/*`, `+contacts`, `+contact`, `+order/report`, & `@prop/envelopes` lines. */
  recoveryAndContactsLines = $state<string[]>([]);
  /** Wave OP: Latest `@formation/*`, `@force/*`, & `@op/*` fleet order-of-battle and operations lines. */
  campaignForcesOpsLines = $state<string[]>([]);
  /** Review B-86 / B-150: Commit-paced sequential dispatcher for multi-command authoritative batches. */
  batchDispatcher = new SequentialBatchDispatcher();
  batchReceiptSeq = $state(0);

  notifyBatchReceipt(line?: string, isError = false): boolean {
    this.batchReceiptSeq += 1;
    return this.batchDispatcher.onReceipt(line, isError);
  }

  observeBatchServerLine(line: string, isError = false): void {
    const outcome = this.batchDispatcher.observeServerLine(line, isError);
    if (outcome !== "ignored") {
      this.batchReceiptSeq += 1;
    }
  }

  /** Latest `+market/mine` & `+market/orders` lines for Player Market Desk cards. */
  personalMarketLines = $state<string[]>([]);
  /** Wave NX: Latest `@inv/lots` & `@inv/lot` lines for the Lot Inspector & Operations drawer. */
  inventoryLotsLines = $state<string[]>([]);
  /** Wave NX: Latest `+market/show` & `+market/vendors` lines for Listing Detail & Vendor Directory. */
  marketDirectoryLines = $state<string[]>([]);
  /** Wave J: Latest `+bay` / `+bay/order` lines for Visual Ship Bay & Ordnance panel. */
  bayReportLines = $state<string[]>([]);
  /** Wave J: Latest `+core` & `+core/offers` lines for Governed Core Shop cards. */
  coreDeskLines = $state<string[]>([]);
  /** Wave J: Latest `+credit` & `+license` lines for Account Standing badges. */
  accountStandingLines = $state<string[]>([]);
  /** Wave K: Latest `+sortie/*` lines for Visual Sortie Roster & Launch Board. */
  sortieBoardLines = $state<string[]>([]);
  /** Wave K: Latest `+sortie/condition` & medical/extraction lines for Pilot Medical Strip. */
  pilotConditionLines = $state<string[]>([]);
  /** Wave M: Latest `+claim/list` & `+registry <site>` lines for Mining Claims Portfolio. */
  miningClaimLines = $state<string[]>([]);
  /** Wave O: Structured Corridor World Affairs state (factions, standing, clocks, territory, operation, chronicle). */
  worldAffairs = $state<WorldAffairsState>(emptyWorldAffairsState());
  /** Wave P: Structured Party/Squadron, Law Receipts, Hull Black Box, and Character Notes state. */
  squadAndLog = $state<SquadAndLogState>(emptySquadAndLogState());
  /** Wave Q: Structured Quarters/Guests (+home), Control Billets (+stations), and Relay Board (+relay). */
  quartersAndRelay = $state<QuartersAndRelayState>(emptyQuartersAndRelayState());
  /** Wave R: Structured Legal Record (+record), Class III End-User Registry (+enduser), and Support Tickets (+jobs/+job). */
  complianceAndTickets = $state<ComplianceAndTicketsState>(emptyComplianceAndTicketsState());
  /** Wave S: Structured Atlas Travel (+travel/+stakeout/+intercept), Proxy Seats (+seat/*), and Standing Orders (+orders/+order). */
  travelSeatsOrders = $state<TravelSeatsOrdersState>(emptyTravelSeatsOrdersState());
  /** Wave T: Structured RP Scenes (+scene/+timestop/+recap), Informant Intel Log (+intel), and Private NPC Relationship/Lore (+npc/*). */
  sceneAndNpcIntel = $state<SceneAndNpcIntelState>(emptySceneAndNpcIntelState());
  /** Wave U: Structured Lunar Relay Foundry (+relaypair), Mobile Relay Fleet (+relayfleet), and Operation Muster (+muster). */
  relayFoundryAndMuster = $state<RelayFoundryAndMusterState>(emptyRelayFoundryAndMusterState());
  /** Wave V: Structured Tactical Ground Field ROE (+field) and Dray-P Terrain Vehicle Rig Bay (+tv). */
  fieldAndRigs = $state<FieldAndRigsState>(emptyFieldAndRigsState());
  /** The last `+tv` asked for the whole bay, and no row of the answer has come. */
  #rigListAsked = false;
  /** Wave W: Structured Worldgen Site Builder (+build/status, /place, /show, /answer, /feedback, /go, /withdraw). */
  worldgenBuilder = $state<WorldgenBuilderState>(emptyWorldgenBuilderState());
  /** Offers parsed from live NPC dialogue / server notices (passage, crew, quests). */
  chatOffers = $state<ChatOfferAction[]>([]);
  #knownOfferActorNames = new Map<string, string>();
  coopSuggestedHull = $state<string>(suggestUniqueHullName());
  selectedDestination = $state<string>(CORRIDOR_DESTINATIONS[1]?.id ?? "stickney");
  selectedQtyPreset = $state<number | "max">(1);

  /** Latest decoded `RoomView` & `ambient`. */
  roomView = $state<RoomView | null>(null);
  /** Monotonic revision incremented strictly on server `Room` events (never on chat/typing/holotank). */
  roomRevision = $state<number>(0);
  ambient = $state<DecodedRoomAmbient>(decodeTacsimRoomAmbient(null));
  isAboardShip = $state<boolean>(false);
  serverStationRoomEntry = $state<string | null>(null);
  serverShipCompartment = $state<string | null>(null);
  /** Physical room/compartment tracked by 3D avatar walking (may lead `serverStationRoomEntry` by 1-2 hops). */
  physicalLocationKey = $state<string | null>(null);

  /** Loaded 3D packs & goods catalog. */
  stationPack = $state.raw<AtlasNeighborhoodPack>(buildFallbackFreeport());
  shipTemplate = $state.raw<ShipUnitTemplate>(buildFallbackDray("tacsim.unit.dray"));
  goodsById = $state.raw<Map<string, GoodItemDef>>(buildFallbackGoodsTable());
  packsRevision = $state<number>(0);

  /** Structured `port.trade` snapshot. */
  trade = $state<PortTradeSnapshot>(emptyPortTradeSnapshot());
  /** Wave D (P5): Floating credit/cargo/supply delta toast chips emitted on post-hydration trade updates. */
  tradeDeltas = $state<TradeStateDelta[]>([]);
  /** Authoritative Doc 49 (`CC.9`) `space.cockpit` mounts, magazines & 5-band lock snapshot. */
  spaceFire = $state<SpaceFireSnapshot>(emptySpaceFireSnapshot());
  /** Wave MT: Live orbital asteroid prospecting ping reserves, claim tenure, and `+mine/status` bloom heat. */
  orbitalClusterAssay = $state<OrbitalClusterAssayState>(emptyOrbitalClusterAssayState());
  /** Review B-92: Last observed authoritative orbital cluster id from `space.cockpit.mining.cluster`. */
  #lastOrbitalClusterId: string | null = null;
  /** Wave AA: Bounded ring of live space combat engagement events parsed from `tacsim.space` Sys lines. */
  spaceCombatEvents = $state<SpaceCombatEvent[]>([]);
  /** Review B-52: Cumulative space combat engagement tally covering the full battle beyond the 24-event ring. */
  spaceCombatTally = $state<SpaceCombatTally | null>(null);
  /** Wave ES: Live helm guidance mode and decoupled free-flight indicator tracked from space Sys confirmations. */
  spaceGuidanceMode = $state<string | null>(null);
  spaceDecoupled = $state(false);
  /** Wave EU: Active salvage derelict tow target tracked from `[SALVAGE] Tow line locked/released` Sys lines. */
  spaceTowTarget = $state<string | null>(null);
  /** Review B-30: Derelict currently hard-docked to our magnetic collar (`+helm/tow` prerequisite). */
  spaceClampedDerelict = $state<string | null>(null);
  /** Wave EV: Active free-flight autopilot destination tracked from `Autopilot engaged for ...` Sys lines. */
  spaceAutopilotDest = $state<string | null>(null);
  /** Wave EW: Active bridge station seat tracked from `now holds \`<seat>\` on` / `vacate your bridge station` Sys lines. */
  spaceBridgeSeat = $state<string | null>(null);
  /** Wave HZ: Recent arena match replay pills parsed from authoritative `SIM HISTORY` Sys lines. */
  recentSimReplays = $state<SimHistoryReplayEntry[]>([]);
  lastSpaceCombatPulse = $state<{
    seq: number;
    kind: "beam" | "railgun" | "torpedo" | "pdc" | "impact";
    isKill?: boolean;
  } | null>(null);
  #spaceCombatSeq = 0;

  /** Active speech bubbles & composing flags keyed by actor id or lowercase name. */
  actorSpeech = $state<Record<string, { text: string; expiresAt: number }>>({});
  actorComposing = $state<Record<string, boolean>>({});

  /** Wave N: Server-synced 3D character avatar profile & room players' customized looks. */
  selfAvatar = $state<AvatarProfile>(loadLocalAvatar());
  avatarSyncedWire = $state<string | null>(null);
  remoteAvatars = $state<Record<string, AvatarProfile>>({});
  /** What people read when they look at this player: the game's line about the saved look, and the player's `own` text below it. */
  lookParts = $state<{ line: string | null; own: string | null } | null>(null);

  /** Focused 3D interactable prompt (`[E] ...`). */
  focusedPrompt = $state<{ title: string; subtitle: string } | null>(null);

  #hooks: TacsimTransportHooks;
  #rawPacks = new Map<string, { json: string; sha256: string | null; canonicalId: string }>();
  #manifestDigests = new Map<string, string>();
  #packsInFlight = new Map<string, { sentAtMs: number; sha256: string | null }>();
  #packsFailed = new Map<string, string | null>();
  #packRetryCounts = new Map<string, number>();
  #packRetryAfterMs = new Map<string, number>();
  #manifestReceived = false;
  #manifestInFlightAtMs: number | null = null;
  #manifestRetryCount = 0;
  #desiredStationPackId = "neighborhood.ceres_freeport";
  #desiredShipUnitId = "tacsim.unit.dray";
  #activeSessionScopeKey: string | null = null;
  #lastVoyageDestination: string | null = null;
  #packQueue: string[] = [];
  #packDrainTimer: ReturnType<typeof setTimeout> | null = null;
  #packRetryTimer: ReturnType<typeof setTimeout> | null = null;
  #pendingQuote: PendingQuoteLatch | null = null;
  /** The highest listing id that a further market page was asked after. Such a page holds only lower ids. */
  #tradePageAskedAfter = 0;
  #hasHydratedTrade = false;
  #deltaCleanupTimer: ReturnType<typeof setTimeout> | null = null;
  #voidOfferTimer: ReturnType<typeof setTimeout> | null = null;
  #lastAutoTradeRefreshAt = 0;
  #playerChoseBridgeInterior = false;
  #pendingSysQueries = new Map<PendingSysParserFamily, PendingSysQuery>();
  /** The desk lists asked for whose answer has not started, each with the line sent. */
  #deskListsAsked = new Map<string, string>();
  /** The line that a dialog's button asks now. Its answer goes in the dialog's log. */
  #askedInLog: string | null = null;
  #recentQuerySentAtMs = new Map<string, number>();
  #mailReadState: "idle" | "header" | "body" = "idle";
  #inRecapStream = false;
  #avatarCharacterKey: string | null = null;
  /** The look last saved here or on the server. `selfAvatar` may show an edit on top of it. */
  #savedAvatar: AvatarProfile = loadLocalAvatar();
  #avatarEdited = false;

  constructor(hooks: TacsimTransportHooks) {
    this.#hooks = hooks;
  }

  /** Whether the current room or server advertises Corridor port/ship/sim features. */
  get available(): boolean {
    return (
      this.#hooks.hasPanel(PORT_TRADE_FEED) ||
      this.#hooks.hasPanel(TACSIM_CONTENT_FEED) ||
      this.ambient.atlasPack !== null ||
      this.ambient.tacsimMode !== null ||
      this.isAboardShip
    );
  }

  /** Docked hulls for the Berth Gallery, preferring live `port.trade.berth.docked_hulls` (`W3D-H4`). */
  get berthDockedHulls(): DockedHullSummary[] {
    if (this.trade.berth !== null) {
      return this.trade.berth.dockedHulls;
    }
    return this.ambient.dockedHulls;
  }

  /** Active hull `#<dbref>` required by `+escort/post` (`C-21`) and supported by `+bay`. */
  get activeHullRef(): string | null {
    const candidates = [
      this.ambient.hullId,
      this.trade.hullId,
      this.trade.berth?.ownHull ?? null,
      this.ambient.ownHull,
    ];
    for (const c of candidates) {
      if (isValidHullDbref(c)) return c!.trim();
    }
    return null;
  }

  /** Dynamic docking target venue derived from orbital site, current port, or selected route (`H-40`). */
  get dockTarget(): string {
    return resolveDynamicDockTarget({
      cockpitSiteId: this.spaceFire.siteId,
      ambientPort: this.ambient.port,
      ambientPortEntry: this.ambient.portEntry,
      tradeHullPort: this.trade.hullPort,
      tradeVenueId: this.trade.venueId,
      stationPackId: this.stationPack.packId,
      selectedDestination: this.selectedDestination,
    });
  }

  get visibleActors(): VisibleRoomActor[] {
    return filterVisibleRoomActors(
      this.roomView,
      this.ambient,
      this.#hooks.selfCharacterId(),
      this.isAboardShip ? null : this.stationPack,
      this.berthDockedHulls,
    );
  }

  get quickActions(): QuickActionItem[] {
    return this.quickActionsWithQuest();
  }

  quickActionsWithQuest(questCtx?: QuickActionQuestContext): QuickActionItem[] {
    const authoritativeLoc = this.isAboardShip
      ? this.serverShipCompartment
      : this.serverStationRoomEntry;
    const loc = this.view3dOpen
      ? (this.physicalLocationKey ?? authoritativeLoc)
      : authoritativeLoc;
    return contextualQuickActions(
      loc,
      this.isAboardShip,
      this.seatedAtBridgeHelm,
      this.dockTarget,
      this.#authoritativeStationPackId(),
      questCtx,
    );
  }

  toggle3dView(force?: boolean): void {
    const next = force !== undefined ? force : !this.view3dOpen;
    this.view3dOpen = next;
    storageSet(SCENE_3D_PREF_KEY, next ? "1" : "0");
    if (next) {
      this.ensurePacksSynced();
      this.#maybeAutoRefreshTrade(Date.now());
    } else {
      this.physicalLocationKey = this.isAboardShip
        ? this.serverShipCompartment
        : this.serverStationRoomEntry;
    }
  }

  ensurePacksSynced(): void {
    this.#ensureSessionScope();
    if (!this.#hooks.hasPanel(TACSIM_CONTENT_FEED)) return;
    const now = Date.now();
    this.#expireTimedOutPacks(now);
    if (this.#manifestReceived) {
      this.#pumpPackQueue(now);
      return;
    }
    if (
      this.#manifestInFlightAtMs !== null &&
      now - this.#manifestInFlightAtMs < PACK_IN_FLIGHT_TIMEOUT_MS
    ) {
      return;
    }
    if (this.#manifestInFlightAtMs !== null) {
      this.#manifestRetryCount += 1;
      if (this.#manifestRetryCount > PACK_MAX_RETRIES) {
        return;
      }
    }
    const sent = this.#hooks.subscribePanel(TACSIM_CONTENT_FEED, { op: "manifest" });
    this.#manifestInFlightAtMs = sent ? now : null;
  }

  clear(): void {
    this.seatedAtBridgeHelm = false;
    this.orbitalCruiseView = false;
    this.departureStartedAtMs = null;
    this.#playerChoseBridgeInterior = false;
    this.activeModal = null;
    this.selectedInventoryGood = null;
    this.focusedNpc = null;
    this.detailModal = null;
    this.modalLog = [];
    this.helpPage = null;
    this.marketHistoryLines = [];
    this.marketHistorySource = null;
    this.#marketHistoryAsked = [];
    this.marketDepthLines = [];
    this.jobBoardLines = [];
    this.industryOrderLines = [];
    this.debtLines = [];
    this.sailingOrderLines = [];
    this.coopStatementLines = [];
    this.activeRosterLines = [];
    this.activeContractLines = [];
    this.salvageDeskLines = [];
    this.treasuryDeskLines = [];
    this.fleetCustodyLines = [];
    this.facilityWorkOrderLines = [];
    this.extractionDeskLines = [];
    this.wreckAndLedgerLines = [];
    this.autonomyAndCaptivesLines = [];
    this.corridorAtlasLines = [];
    this.mindMarketLines = [];
    this.sortiePlanningLines = [];
    this.journeyWorkshopLines = [];
    this.mindCheckedDraft = "";
    this.recoveryAndContactsLines = [];
    this.campaignForcesOpsLines = [];
    this.personalMarketLines = [];
    this.inventoryLotsLines = [];
    this.marketDirectoryLines = [];
    this.batchDispatcher.clear();
    this.bayReportLines = [];
    this.coreDeskLines = [];
    this.accountStandingLines = [];
    this.sortieBoardLines = [];
    this.pilotConditionLines = [];
    this.miningClaimLines = [];
    this.worldAffairs = emptyWorldAffairsState();
    this.squadAndLog = emptySquadAndLogState();
    this.quartersAndRelay = emptyQuartersAndRelayState();
    this.complianceAndTickets = emptyComplianceAndTicketsState();
    this.travelSeatsOrders = emptyTravelSeatsOrdersState();
    this.sceneAndNpcIntel = emptySceneAndNpcIntelState();
    this.relayFoundryAndMuster = emptyRelayFoundryAndMusterState();
    this.fieldAndRigs = emptyFieldAndRigsState();
    this.worldgenBuilder = emptyWorldgenBuilderState();
    this.chatOffers = [];
    this.#knownOfferActorNames.clear();
    this.roomView = null;
    this.roomRevision = 0;
    this.ambient = decodeTacsimRoomAmbient(null);
    this.isAboardShip = false;
    this.serverStationRoomEntry = null;
    this.serverShipCompartment = null;
    this.physicalLocationKey = null;
    this.trade = emptyPortTradeSnapshot();
    this.spaceFire = emptySpaceFireSnapshot();
    this.orbitalClusterAssay = emptyOrbitalClusterAssayState();
    this.#lastOrbitalClusterId = null;
    this.spaceCombatEvents = [];
    this.spaceCombatTally = null;
    this.spaceGuidanceMode = null;
    this.spaceDecoupled = false;
    this.spaceTowTarget = null;
    this.spaceClampedDerelict = null;
    this.spaceAutopilotDest = null;
    this.spaceBridgeSeat = null;
    this.recentSimReplays = [];
    this.lastSpaceCombatPulse = null;
    this.#spaceCombatSeq = 0;
    this.actorSpeech = {};
    this.actorComposing = {};
    this.focusedPrompt = null;
    this.recentArrivalPort = null;
    this.#lastVoyageDestination = null;
    this.#activeSessionScopeKey = null;
    this.#pendingQuote = null;
    this.#tradePageAskedAfter = 0;
    this.#pendingSysQueries.clear();
    this.#deskListsAsked.clear();
    this.#chart = null;
    this.#chartAskedFor = null;
    this.icClock = null;
    this.#recentQuerySentAtMs.clear();
    this.#mailReadState = "idle";
    this.#inRecapStream = false;
    // Review B-38: Never leak prior character's avatar or synced wire into the next session/character.
    this.#scopeAvatars(this.#hooks.selfCharacterId());
    this.#resetPackCaches();
  }

  /**
   * Review B-38: Re-scopes local avatar storage & resets synced/remote avatar state whenever
   * the connected character id changes.
   */
  syncCharacterAvatarScope(): void {
    const charId = this.#hooks.selfCharacterId();
    if (charId === this.#avatarCharacterKey) return;
    this.#scopeAvatars(charId);
  }

  #scopeAvatars(charId: string | null): void {
    this.#avatarCharacterKey = charId;
    this.avatarSyncedWire = null;
    this.remoteAvatars = {};
    this.lookParts = null;
    this.#savedAvatar = loadLocalAvatar(charId);
    this.selfAvatar = this.#savedAvatar;
    this.#avatarEdited = false;
  }

  /**
   * Review B-01 / B-25: Authorizes the matching text-parser families for an outbound command
   * sent by this client so unsolicited system lines (mail bodies, +recap emits, room prose)
   * cannot inject rows or buttons into UI panels.
   */
  recordOutboundCommand(rawCmd: string, silent = false, nowMs = Date.now()): void {
    const deskAsked = silent && this.#askedInLog !== rawCmd.trim();
    this.#askedInLog = null;
    const families = classifyPendingParserFamilies(rawCmd);
    if (families.length === 0) return;
    const asked = marketHistoryAsked(rawCmd, this.trade.venueId);
    if (asked) {
      const waiting = this.#pendingQueryEntry("marketHistory", nowMs) ? this.#marketHistoryAsked : [];
      this.#marketHistoryAsked = [...waiting, asked].slice(-8);
    }
    const list = deskListOf(rawCmd);
    if (list) this.#deskListsAsked.set(list, rawCmd.trim());
    const mindJob = /^@mind\/(?:check|save)\s+([^=@]+)/i.exec(rawCmd.trim());
    if (mindJob) this.#mindJobDraft = mindJob[1]!.trim();
    this.#crewDischarged = /^\+sortie\/discharge\s+#?(\d+)$/i.exec(rawCmd.trim())?.[1] ?? this.#crewDischarged;
    const trimmed = rawCmd.trim().toLowerCase();
    if (/^\+tv\b/.test(trimmed)) this.#rigListAsked = trimmed === "+tv";
    if (trimmed === "+party" || trimmed.startsWith("+party ")) {
      this.squadAndLog = prepareFreshPartyQuery(this.squadAndLog);
    }
    for (const fam of families) {
      const existing = this.#pendingSysQueries.get(fam);
      // If a visible user command runs while a silent query is pending for the same family,
      // clear the silent flag so the user's visible command reply is never hidden.
      const keepSilent = silent && (existing ? existing.silent : true);
      this.#pendingSysQueries.set(fam, {
        expiresAtMs: nowMs + PENDING_QUERY_WINDOW_MS,
        silent: keepSilent,
        deskAsked,
      });
    }
  }

  /**
   * The question about `good` that the server answers now. It takes them in turn, so the ones before this one got a
   * refusal or no answer at all.
   */
  #historyAnswered(good: string | null): MarketHistorySource | null {
    const code = goodCodeNamed(good, this.goodsById);
    const at = this.#marketHistoryAsked.findIndex((asked) => asked.goodId === code);
    return at < 0 ? null : (this.#marketHistoryAsked.splice(0, at + 1).pop() ?? null);
  }

  /** A desk's kept lines, without the old answer when `line` starts the new one. */
  #answerStart(desk: PendingSysParserFamily, kept: readonly string[], line: string): readonly string[] {
    return startDeskList(desk, kept, line, this.#deskListsAsked);
  }

  #pendingQueryEntry(
    fam: PendingSysParserFamily,
    nowMs: number,
  ): PendingSysQuery | null {
    const entry = this.#pendingSysQueries.get(fam);
    if (!entry) return null;
    if (nowMs > entry.expiresAtMs) {
      this.#pendingSysQueries.delete(fam);
      return null;
    }
    return entry;
  }

  /**
   * The server drops a void offer at the player's next command (Q-53-9), so the client calls this
   * when it sends one. While the offer is open it sends no query of its own.
   */
  closeVoidOffer(): void {
    this.#stopVoidOfferTimer();
    if (this.fieldAndRigs.friendlyFireVoidPending) {
      this.fieldAndRigs = { ...this.fieldAndRigs, friendlyFireVoidPending: false, friendlyFireAlert: "" };
    }
  }

  #stopVoidOfferTimer(): void {
    if (this.#voidOfferTimer !== null) clearTimeout(this.#voidOfferTimer);
    this.#voidOfferTimer = null;
  }

  /**
   * The match, unless the line names another ship. A player may own several, and `+ship` lists them all.
   */
  #ofThisShip(match: RegExpExecArray | null): RegExpExecArray | null {
    const own = this.trade.hullName ?? this.ambient.hullName ?? this.ambient.ownHullName;
    const named = match?.groups?.["hull"];
    return !own || named?.toLowerCase() === own.toLowerCase() ? match : null;
  }

  #dispatchUiQuery(cmd: string, force = false): boolean {
    const trimmed = cmd.trim();
    if (!trimmed || this.fieldAndRigs.friendlyFireVoidPending) return false;
    const key = trimmed.toLowerCase();
    const now = Date.now();
    // Review B-26: Deduplicate and throttle repeated silent modal hydration queries so
    // switching between Squad and World modals never trips the server flood limit.
    if (!force) {
      const prevAt = this.#recentQuerySentAtMs.get(key);
      if (prevAt !== undefined && now - prevAt < UI_QUERY_THROTTLE_MS) {
        return false;
      }
    }
    this.#recentQuerySentAtMs.set(key, now);
    if (this.#hooks.sendSilentQuery) {
      this.recordOutboundCommand(trimmed, true, now);
      this.#hooks.sendSilentQuery(trimmed);
    } else {
      this.recordOutboundCommand(trimmed, false, now);
      this.#hooks.sendCommand(trimmed);
    }
    return true;
  }

  #isVerifiedRoomNpc(actor: ObjRef | null | undefined): boolean {
    if (!actor?.id) return false;
    return this.ambient.npcIds.has(actor.id);
  }

  observeRoom(view: RoomView): void {
    this.#ensureSessionScope();
    const prevRoomId = this.roomView?.id ?? null;
    const wasAboard = this.isAboardShip;
    const prevDocked = this.ambient.docked || this.ambient.settledPad;
    const prevHasVoyage = this.trade.voyage !== null;
    this.roomView = view;
    this.roomRevision += 1;
    if (prevRoomId !== null && prevRoomId !== view.id) {
      this.actorComposing = {};
      this.chatOffers = [];
      // Review B-38: Prune stale remote avatars from prior rooms upon room transition.
      const presentIds = new Set((view.contents ?? []).map((c) => c.id));
      const kept: Record<string, AvatarProfile> = {};
      for (const [id, prof] of Object.entries(this.remoteAvatars)) {
        if (presentIds.has(id)) kept[id] = prof;
      }
      this.remoteAvatars = kept;
    }
    const dec = decodeTacsimRoomAmbient(view);
    this.ambient = dec;

    if (dec.stowage) {
      this.trade = { ...this.trade, stowage: dec.stowage };
    } else if (dec.ownStowage) {
      this.trade = { ...this.trade, stowage: dec.ownStowage };
    }

    // Check if aboard a ship interior
    const desiredUnit = dec.unit ? normalizeUnitId(dec.unit) : this.#desiredShipUnitId;
    this.#desiredShipUnitId = desiredUnit;
    if (desiredUnit !== this.shipTemplate.unitId) {
      this.#rebuildShipTemplate(desiredUnit);
    }

    const shipComp = resolveShipCompartmentFromRoom(view, dec, this.shipTemplate);
    if (shipComp !== null) {
      this.isAboardShip = true;
      this.serverShipCompartment = shipComp;
      this.serverStationRoomEntry = null;
      if (shipComp !== "bridge" && this.seatedAtBridgeHelm) {
        this.seatedAtBridgeHelm = false;
      }
      if (
        !this.view3dOpen ||
        !wasAboard ||
        !this.physicalLocationKey ||
        (this.physicalLocationKey !== shipComp &&
          findShipExitPath(this.shipTemplate, shipComp, this.physicalLocationKey).length === 0)
      ) {
        this.physicalLocationKey = shipComp;
      }
      if (this.view3dOpen) this.ensurePacksSynced();
      // Hydrate bridge holotank & canopy panels immediately upon boarding or entering Bridge
      // (instead of waiting until the pilot manually clicks `Take Bridge Helm`).
      if (!wasAboard || shipComp === "bridge") {
        if (this.#hooks.hasPanel("space.holotank")) {
          this.#hooks.subscribePanel("space.holotank");
        }
        if (this.#hooks.hasPanel("space.cockpit")) {
          this.#hooks.subscribePanel("space.cockpit");
        }
      }
      const nowDocked = dec.docked || dec.settledPad;
      if (nowDocked && this.trade.voyage?.status === "under_way") {
        this.trade = {
          ...this.trade,
          hullDocked: true,
          hullPort: dec.port ?? this.trade.hullPort,
          voyage: null,
        };
      } else if (nowDocked !== this.trade.hullDocked) {
        this.trade = {
          ...this.trade,
          hullDocked: nowDocked,
          hullPort: nowDocked ? (dec.port ?? this.trade.hullPort) : this.trade.hullPort,
        };
      }
      const nowHasVoyage = !nowDocked || this.trade.voyage !== null;
      this.#handleVoyageTransition(
        prevDocked,
        nowDocked,
        prevHasVoyage || !prevDocked,
        nowHasVoyage,
        wasAboard,
      );
      return;
    }

    // Otherwise Station / OOC room
    this.isAboardShip = false;
    this.seatedAtBridgeHelm = false;
    this.orbitalCruiseView = false;
    this.departureStartedAtMs = null;
    this.recentArrivalPort = null;
    this.#playerChoseBridgeInterior = false;
    this.serverShipCompartment = null;

    const { desiredPackId, entryId } = resolveStationPackAndEntry(view, dec, this.stationPack);
    if (dec.atlasPack || desiredPackId !== this.stationPack.packId) {
      this.#desiredStationPackId = desiredPackId;
    }
    const targetPackId = this.#authoritativeStationPackId();
    if (targetPackId !== this.stationPack.packId) {
      this.#rebuildStationPack(targetPackId);
    }
    const resolvedEntry =
      entryId ??
      resolveStationPackAndEntry(view, dec, this.stationPack).entryId;
    this.serverStationRoomEntry = resolvedEntry;

    if (
      !this.view3dOpen ||
      wasAboard ||
      !this.physicalLocationKey ||
      !resolvedEntry ||
      !areRoomsConnectedWithinHops(this.stationPack, resolvedEntry, this.physicalLocationKey, 3)
    ) {
      this.physicalLocationKey = resolvedEntry;
    }

    if (this.view3dOpen) {
      this.ensurePacksSynced();
      this.#maybeAutoRefreshTrade(Date.now());
    }
  }

  #pushSpaceCombatEvent(ev: SpaceCombatEvent): void {
    // Review B-52: Accumulate full cumulative engagement tally before slicing the 24-item display ring.
    this.spaceCombatTally = accumulateSpaceCombatTally(this.spaceCombatTally, ev);
    // Who submits or runs hears the picket's line twice: in the room and as their own reply.
    const last = this.spaceCombatEvents.at(-1);
    const repeat =
      ev.kind === "picket" && last?.kind === "picket" && last.summary === ev.summary;
    this.spaceCombatEvents = [
      ...(repeat ? this.spaceCombatEvents.slice(0, -1) : this.spaceCombatEvents),
      ev,
    ].slice(-24);
  }

  observeNarrative(ev: { kind: NarrativeKind; actor?: ObjRef | null; text: RichText | string }): void {
    const plain = typeof ev.text === "string" ? ev.text : plainText(ev.text);
    const displayPlain = sanitizeChatOfferProse(plain);
    const now = Date.now();
    // The server tells the whole hull of a contact and of the picket's hail as narration that names
    // no actor.
    if (ev.kind === "emit" && !ev.actor) {
      const picket = parsePicketEvent(plain, ++this.#spaceCombatSeq);
      if (picket) this.#pushSpaceCombatEvent(picket);
    }
    if (ev.actor && displayPlain.trim().length > 0) {
      const next: Record<string, { text: string; expiresAt: number }> = {};
      const setOwn = (key: string, value: { text: string; expiresAt: number }): void => {
        Object.defineProperty(next, key, {
          value,
          writable: true,
          enumerable: true,
          configurable: true,
        });
      };
      for (const [k, v] of Object.entries(this.actorSpeech)) {
        if (v.expiresAt > now) setOwn(k, v);
      }
      const exp = now + 8_500;
      const entry = { text: displayPlain.trim(), expiresAt: exp };
      setOwn(ev.actor.id, entry);
      setOwn(ev.actor.name.toLowerCase(), entry);
      this.actorSpeech = next;
    }
    if (this.activeModal !== null && displayPlain.trim().length > 0) {
      const who = ev.actor?.name ? `${ev.actor.name}: ` : "";
      this.#pushModalLine(`${who}${displayPlain.trim()}`);
    }
    if (plain.trim().length > 0) {
      // Review B-29: Never synthesize clickable offer chips from player say, page, pose, or ooc lines.
      // Only allow server-signed HMAC offers when spoken by a verified room NPC.
      const isDirectNpcSpeech =
        (ev.kind === "say" || ev.kind === "emit") &&
        ev.actor != null &&
        this.#isVerifiedRoomNpc(ev.actor);
      const source = isDirectNpcSpeech ? "npc_narrative" : "player_narrative";
      const nextOffers = foldChatOffersFromLine(
        this.chatOffers,
        this.#knownOfferActorNames,
        plain,
        ev.actor?.name ?? null,
        source,
      );
      if (nextOffers !== this.chatOffers) {
        this.chatOffers = nextOffers;
      }
    }
    this.#maybeAutoRefreshTrade(now);
  }

  observeComposing(ev: { actor: ObjRef; active: boolean }): void {
    if (ev.actor.id === this.#hooks.selfCharacterId()) return;
    this.actorComposing = {
      ...this.actorComposing,
      [ev.actor.id]: ev.active,
      [ev.actor.name.toLowerCase()]: ev.active,
    };
  }

  /**
   * A save makes a newer revision, so the one that the workshop desk read is old. The desk keeps the
   * answer, which blanks it, and asks for the info again (53a B-093). The mind editor saves by RPC, so
   * no line of the server says it, and the editor calls this itself.
   */
  mindSaved(answer: string): void {
    this.journeyWorkshopLines = foldJourneyAndMindWorkshopLines(this.journeyWorkshopLines, answer) ?? this.journeyWorkshopLines;
    const read = formatMindInfoCommand(parseJourneyAndMindWorkshopLines(this.journeyWorkshopLines).draftInfo?.name ?? "");
    if (read) this.#dispatchUiQuery(read, true);
  }

  /**
   * `serverOffers`: the commands the server marked as its own offers in this line.
   * `playerText`: how much of the line another person wrote (`playerTextIn`).
   */
  observeSys(
    line: string,
    isError = false,
    serverOffers: readonly string[] = [],
    playerText: PlayerText = "none",
  ): ObserveSysResult {
    const trimmed = line.trim();
    const now = Date.now();
    const serverLine = playerText === "none";

    // Review B-01: Fence `@mail/read` headers & body (`MAIL: Message ...` .. `----` .. `----`)
    // so arbitrary player-mailed text can NEVER fold into panel state or offer chips.
    if (serverLine && MAIL_HEADER_START_RE.test(trimmed)) {
      this.#mailReadState = "header";
      this.#inRecapStream = false;
      if (this.activeModal !== null && trimmed.length > 0) this.#pushModalLine(trimmed);
      return { consumedBySilentQuery: false };
    }
    if (this.#mailReadState === "header") {
      if (trimmed === "----") {
        this.#mailReadState = "body";
        return { consumedBySilentQuery: false };
      }
      if (MAIL_HEADER_LINE_RE.test(trimmed) || trimmed.length === 0) {
        return { consumedBySilentQuery: false };
      }
      this.#mailReadState = "idle";
    } else if (this.#mailReadState === "body") {
      // The body can hold its own `----`; only the server's closes it.
      if (serverLine && trimmed === "----") {
        this.#mailReadState = "idle";
      }
      return { consumedBySilentQuery: false };
    }

    // Review B-01: Fence `+recap` replays (`Recap of ... (scene #N)` + indented lines) so
    // replayed player emits go ONLY to `sceneAndNpcIntel` when pending and NEVER to any other panel.
    if (serverLine && RECAP_HEADER_RE.test(trimmed)) {
      this.#inRecapStream = true;
      const pendingRecap = this.#pendingQueryEntry("sceneAndNpcIntel", now);
      let consumedSilent = false;
      if (pendingRecap) {
        const nextSceneIntel = foldSceneAndNpcIntelOutput(this.sceneAndNpcIntel, line);
        if (nextSceneIntel.changed) {
          this.sceneAndNpcIntel = nextSceneIntel.next;
          consumedSilent = pendingRecap.silent;
        }
      }
      return { consumedBySilentQuery: consumedSilent };
    }
    if (this.#inRecapStream) {
      if (line.startsWith("  ") || trimmed.length === 0) {
        const pendingRecap = this.#pendingQueryEntry("sceneAndNpcIntel", now);
        let consumedSilent = false;
        if (pendingRecap) {
          const nextSceneIntel = foldSceneAndNpcIntelOutput(this.sceneAndNpcIntel, line);
          if (nextSceneIntel.changed) {
            this.sceneAndNpcIntel = nextSceneIntel.next;
            consumedSilent = pendingRecap.silent;
          }
        }
        return { consumedBySilentQuery: consumedSilent };
      }
      this.#inRecapStream = false;
    }

    // Another person's words are shown and nothing is read from them. A line the server opens
    // still fills the panels that list such words; their rows are told by those opening words.
    if (playerText === "whole") {
      if (this.activeModal !== null && trimmed.length > 0) this.#pushModalLine(trimmed);
      return { consumedBySilentQuery: false };
    }
    // No desk reads a help page, and it is no line of the log.
    if (serverLine && (this.activeModal === "trade" || this.activeModal === "sailing") && isHelpPage(line)) {
      this.helpPage = { title: this.modalLog.at(-1) ?? "", body: trimmed };
      this.modalLog = this.modalLog.slice(0, -1);
      return { consumedBySilentQuery: false };
    }
    const pending = (fam: PendingSysParserFamily): PendingSysQuery | null =>
      serverLine || PLAYER_TEXT_PANELS.has(fam) ? this.#pendingQueryEntry(fam, now) : null;

    let consumedBySilentQuery = false;
    let answersDesk = false;
    // Review B-86 / B-150: Feed server sys/error lines into the commit-paced batch queue
    // (ignoring pre-commit handler lines & "Queued.", advancing on "Done.", aborting on refusals).
    if (serverLine && trimmed.length > 0) {
      this.observeBatchServerLine(trimmed, isError);
    }
    const markConsumed = (entry: PendingSysQuery): void => {
      if (entry.silent) consumedBySilentQuery = true;
      if (entry.deskAsked) answersDesk = true;
    };

    const pHist = pending("marketHistory");
    if (pHist) {
      const history = foldMarketHistoryLine(this.marketHistoryLines, line);
      const none = MARKET_HISTORY_NONE_RE.exec(line);
      if (none) this.#historyAnswered(none[1]!);
      if (history !== null) {
        if (history.length === 1) this.marketHistorySource = this.#historyAnswered(parseMarketHistoryLines(history).goodLabel);
        this.marketHistoryLines = history;
        markConsumed(pHist);
      }
    }
    const pDepth = pending("marketDepth");
    if (pDepth) {
      const depth = foldMarketDepthLines(this.marketDepthLines, line);
      if (depth !== null) {
        this.marketDepthLines = depth;
        markConsumed(pDepth);
      }
    }
    const pJobs = pending("jobBoard");
    if (pJobs) {
      const jobs = foldJobBoardLines(this.jobBoardLines, line, serverOffers);
      if (jobs !== null) {
        this.jobBoardLines = jobs;
        markConsumed(pJobs);
      }
    }
    const pInd = pending("industry");
    if (pInd) {
      const industry = foldIndustryOrderLines(this.industryOrderLines, line);
      if (industry !== null) {
        this.industryOrderLines = industry;
        markConsumed(pInd);
      }
    }
    const pDebts = pending("debts");
    if (pDebts) {
      const debts = foldDebtLines(this.debtLines, line);
      if (debts !== null) {
        this.debtLines = debts;
        markConsumed(pDebts);
      }
    }
    const pSail = pending("sailingOrders");
    if (pSail) {
      const sailingOrders = foldSailingOrderLines(this.sailingOrderLines, line);
      if (sailingOrders !== null) {
        this.sailingOrderLines = sailingOrders;
        markConsumed(pSail);
      }
    }
    const pCoop = pending("coopStatement");
    if (pCoop) {
      const coopStmt = foldCoopStatementLines(this.coopStatementLines, line);
      if (coopStmt !== null) {
        this.coopStatementLines = coopStmt;
        markConsumed(pCoop);
      }
    }
    const pRoster = pending("activeRoster");
    if (pRoster) {
      const roster = foldActiveRosterLines(this.activeRosterLines, line, this.#crewDischarged);
      if (roster !== null) {
        this.activeRosterLines = roster;
        markConsumed(pRoster);
      }
    }
    const pContracts = pending("activeContracts");
    if (pContracts) {
      const contracts = foldActiveContractsLines(this.activeContractLines, line);
      if (contracts !== null) {
        this.activeContractLines = contracts;
        markConsumed(pContracts);
      }
    }
    const pSalvage = pending("salvageDesk");
    if (pSalvage) {
      const salvage = foldSalvageDeskLines(this.salvageDeskLines, line);
      if (salvage !== null) {
        this.salvageDeskLines = salvage;
        markConsumed(pSalvage);
      }
    }
    const pTreasury = pending("treasuryDesk");
    if (pTreasury) {
      const treasury = foldTreasuryGovernanceLines(this.#answerStart("treasuryDesk", this.treasuryDeskLines, line), line);
      if (treasury !== null) {
        this.treasuryDeskLines = treasury;
        markConsumed(pTreasury);
      }
    }
    const pCustody = pending("fleetCustody");
    if (pCustody) {
      const custody = foldFleetCustodyLines(this.#answerStart("fleetCustody", this.fleetCustodyLines, line), line);
      if (custody !== null) {
        this.fleetCustodyLines = custody;
        markConsumed(pCustody);
      }
    }
    const pFacWo = pending("facilityWorkOrders");
    if (pFacWo) {
      const facWo = foldFacilityWorkOrderLines(this.#answerStart("facilityWorkOrders", this.facilityWorkOrderLines, line), line);
      if (facWo !== null) {
        this.facilityWorkOrderLines = facWo;
        markConsumed(pFacWo);
      }
    }
    const pExtract = pending("extractionDesk");
    if (pExtract) {
      const ext = foldExtractionDeskLines(this.#answerStart("extractionDesk", this.extractionDeskLines, line), line);
      if (ext !== null) {
        this.extractionDeskLines = ext;
        markConsumed(pExtract);
      }
    }
    const pWreckLedger = pending("wreckAndLedger");
    if (pWreckLedger) {
      const wl = foldWreckAndLedgerLines(this.#answerStart("wreckAndLedger", this.wreckAndLedgerLines, line), line);
      if (wl !== null) {
        this.wreckAndLedgerLines = wl;
        markConsumed(pWreckLedger);
      }
    }
    const pAutonomy = pending("autonomyAndCaptives");
    if (pAutonomy) {
      const au = foldAutonomyAndCaptivesLines(this.#answerStart("autonomyAndCaptives", this.autonomyAndCaptivesLines, line), line);
      if (au !== null) {
        this.autonomyAndCaptivesLines = au;
        markConsumed(pAutonomy);
      }
    }
    const pCorridor = pending("corridorAtlas");
    if (pCorridor) {
      const ca = foldCorridorAtlasAndClockLines(this.corridorAtlasLines, line);
      if (ca !== null) {
        this.corridorAtlasLines = ca;
        markConsumed(pCorridor);
      }
    }
    const pMindMkt = pending("mindMarket");
    if (pMindMkt) {
      const mm = foldMindMarketLines(this.mindMarketLines, line);
      if (mm !== null) {
        this.mindMarketLines = mm;
        markConsumed(pMindMkt);
      }
    }
    const pSortiePlan = pending("sortiePlanning");
    if (pSortiePlan) {
      const sp = foldSortiePlanningAndStationLines(this.#answerStart("sortiePlanning", this.sortiePlanningLines, line), line);
      if (sp !== null) {
        this.sortiePlanningLines = sp;
        markConsumed(pSortiePlan);
      }
    }
    const pJourneyWorkshop = pending("journeyWorkshop");
    // A save is checked by a worker first, so its answer can come after the time that a question waits.
    if (serverLine && MIND_SAVED_RE.test(trimmed)) {
      this.mindSaved(line);
      if (pJourneyWorkshop) markConsumed(pJourneyWorkshop);
    } else if (pJourneyWorkshop) {
      const jw = foldJourneyAndMindWorkshopLines(this.journeyWorkshopLines, line);
      if (jw !== null) {
        if (MIND_JOB_QUEUED_RE.test(trimmed)) this.mindCheckedDraft = this.#mindJobDraft;
        this.journeyWorkshopLines = jw;
        markConsumed(pJourneyWorkshop);
      }
    }
    const pRecoveryContacts = pending("recoveryAndContacts");
    if (pRecoveryContacts) {
      const rc = foldRecoveryAndContactsLines(this.#answerStart("recoveryAndContacts", this.recoveryAndContactsLines, line), line);
      if (rc !== null) {
        this.recoveryAndContactsLines = rc;
        markConsumed(pRecoveryContacts);
      }
    }
    const pCampaignOps = pending("campaignForcesOps");
    if (pCampaignOps) {
      const co = foldCampaignForcesAndOpsLines(this.#answerStart("campaignForcesOps", this.campaignForcesOpsLines, line), line);
      if (co !== null) {
        this.campaignForcesOpsLines = co;
        markConsumed(pCampaignOps);
      }
    }
    const pPersonal = pending("personalMarket");
    if (pPersonal) {
      const personal = foldPersonalMarketLines(this.#answerStart("personalMarket", this.personalMarketLines, line), line);
      if (personal !== null) {
        this.personalMarketLines = personal;
        markConsumed(pPersonal);
      }
    }
    const pLots = pending("inventoryLots");
    if (pLots) {
      const invLots = foldInventoryLotsLines(this.inventoryLotsLines, line);
      if (invLots !== null) {
        this.inventoryLotsLines = invLots;
        markConsumed(pLots);
      }
    }
    const pDir = pending("marketDirectory");
    if (pDir) {
      const dir = foldMarketDirectoryLines(this.marketDirectoryLines, line);
      if (dir !== null) {
        this.marketDirectoryLines = dir;
        markConsumed(pDir);
      }
    }
    const pBay = pending("bayReport");
    if (pBay) {
      const bay = foldBayLines(this.bayReportLines, line);
      if (bay !== null) {
        this.bayReportLines = bay;
        markConsumed(pBay);
      }
    }
    const pCore = pending("coreDesk");
    if (pCore) {
      const coreDesk = foldCoreLines(this.coreDeskLines, line);
      if (coreDesk !== null) {
        this.coreDeskLines = coreDesk;
        markConsumed(pCore);
      }
    }
    const pAcct = pending("accountStanding");
    if (pAcct) {
      const acctStanding = foldAccountStandingLines(this.accountStandingLines, line);
      if (acctStanding !== null) {
        this.accountStandingLines = acctStanding;
        markConsumed(pAcct);
      }
    }
    const pSortie = pending("sortieBoard");
    if (pSortie) {
      const sortieBoard = foldSortieBoardLines(this.sortieBoardLines, line);
      if (sortieBoard !== null) {
        this.sortieBoardLines = sortieBoard;
        markConsumed(pSortie);
      }
    }
    const pCond = pending("pilotCondition");
    if (pCond) {
      const pilotCond = foldPilotConditionLines(this.pilotConditionLines, line);
      if (pilotCond !== null) {
        this.pilotConditionLines = pilotCond;
        markConsumed(pCond);
      }
    }
    const pClaims = pending("miningClaims");
    if (pClaims) {
      const claims = foldMiningClaimsLines(this.miningClaimLines, line);
      if (claims !== null) {
        this.miningClaimLines = claims;
        markConsumed(pClaims);
      }
    }
    const pAssay = pending("orbitalAssay");
    if (pAssay) {
      const nextAssay = foldOrbitalMiningAssayLine(this.orbitalClusterAssay, line);
      if (nextAssay !== null) {
        this.orbitalClusterAssay = nextAssay;
        markConsumed(pAssay);
      }
    }
    const pWorld = pending("worldAffairs");
    if (pWorld) {
      const nextWorld = foldWorldAffairsOutput(this.worldAffairs, line);
      if (nextWorld !== null) {
        this.worldAffairs = nextWorld;
        markConsumed(pWorld);
      }
    }
    let consumedPlayerAuthoredSys = false;
    const pSquad = pending("squadAndLog");
    if (pSquad) {
      const nextSquad = foldSquadAndLogOutput(this.squadAndLog, line);
      if (nextSquad !== null) {
        this.squadAndLog = nextSquad;
        markConsumed(pSquad);
        // Review B-165: `+notes` and `+party` render player-authored strings as `Sys`.
        consumedPlayerAuthoredSys = true;
      }
    }
    const pQuarters = pending("quartersAndRelay");
    if (pQuarters) {
      const nextQuarters = foldQuartersAndRelayOutput(this.quartersAndRelay, line);
      if (nextQuarters !== null) {
        this.quartersAndRelay = nextQuarters;
        markConsumed(pQuarters);
      }
    }
    const pComp = pending("complianceAndTickets");
    if (pComp) {
      const prevCompStream = this.complianceAndTickets.stream;
      const nextComp = foldComplianceAndTicketsOutput(this.complianceAndTickets, line);
      if (nextComp !== null) {
        this.complianceAndTickets = nextComp;
        markConsumed(pComp);
        // Review B-165: `+jobs`/`+job` titles & comments carry player-authored prose as `Sys`.
        if (
          nextComp.stream === "jobs_table" ||
          nextComp.stream === "job_detail" ||
          prevCompStream === "jobs_table" ||
          prevCompStream === "job_detail" ||
          /^Job\s+\d+/i.test(trimmed)
        ) {
          consumedPlayerAuthoredSys = true;
        }
      }
    }
    const pTso = pending("travelSeatsOrders");
    if (pTso) {
      const nextTso = foldTravelSeatsOrdersOutput(this.travelSeatsOrders, line);
      if (nextTso.changed) {
        this.travelSeatsOrders = nextTso.next;
        markConsumed(pTso);
      }
    }
    const pSceneIntel = pending("sceneAndNpcIntel");
    if (pSceneIntel) {
      const prevSceneStream = this.sceneAndNpcIntel.stream;
      const nextSceneIntel = foldSceneAndNpcIntelOutput(this.sceneAndNpcIntel, line);
      if (nextSceneIntel.changed) {
        this.sceneAndNpcIntel = nextSceneIntel.next;
        markConsumed(pSceneIntel);
        // Review B-165: `+intel` records & `+recap` lines carry player-authored/quoted text as `Sys`.
        if (
          nextSceneIntel.next.stream === "intel_list" ||
          nextSceneIntel.next.stream === "recap_lines" ||
          prevSceneStream === "intel_list" ||
          prevSceneStream === "recap_lines"
        ) {
          consumedPlayerAuthoredSys = true;
        }
      }
    }
    const pRfm = pending("relayFoundryAndMuster");
    if (pRfm) {
      const nextRfm = foldRelayFoundryAndMusterOutput(this.relayFoundryAndMuster, line);
      if (nextRfm.changed) {
        this.relayFoundryAndMuster = nextRfm.next;
        markConsumed(pRfm);
      }
    }
    const pField = pending("fieldAndRigs");
    // Review B-162: Always admit exact server unsolicited `+field` / `VOID_OFFERED` / `VOID_WAITING`
    // push notifications even outside a pending `+field` reply window.
    if (pField || (serverLine && isUnsolicitedFieldPushLine(trimmed))) {
      let nextFieldRigs = foldFieldAndRigsOutput(this.fieldAndRigs, line);
      if (this.#rigListAsked && nextFieldRigs.next.rigs !== this.fieldAndRigs.rigs) {
        // The first row of a new list: what is no longer in the bay goes (53a B-348).
        this.#rigListAsked = false;
        nextFieldRigs = foldFieldAndRigsOutput({ ...this.fieldAndRigs, rigs: [] }, line);
      }
      if (nextFieldRigs.changed) {
        const offered = nextFieldRigs.next.friendlyFireVoidPending && !this.fieldAndRigs.friendlyFireVoidPending;
        this.fieldAndRigs = nextFieldRigs.next;
        if (offered) {
          this.#stopVoidOfferTimer();
          this.#voidOfferTimer = unrefTimer(setTimeout(() => this.closeVoidOffer(), VOID_OFFER_MS));
        }
        if (pField) markConsumed(pField);
      }
    }
    const pBuild = pending("worldgenBuilder");
    if (pBuild) {
      const nextBuilder = foldWorldgenBuilderOutput(this.worldgenBuilder, line);
      if (nextBuilder.changed) {
        this.worldgenBuilder = nextBuilder.next;
        markConsumed(pBuild);
      }
    }
    // Review B-165: Fence player-authored `Sys` surfaces (`+jobs`/`+job`, `+notes`, `+party`, `+intel`)
    // from unfenced voyage/tow/clamp state transitions.
    if (consumedPlayerAuthoredSys || !serverLine) {
      if (this.activeModal !== null && trimmed.length > 0 && !answersDesk) {
        this.#pushModalLine(trimmed);
      }
      return { consumedBySilentQuery };
    }
    // A listing puts its commands on its own cards. Rows of them would push the offer the player
    // was just made out of the chip bar.
    const listed = consumedBySilentQuery || JOB_LISTING_RE.test(line);
    const nextOffers = foldChatOffersFromLine(
      this.chatOffers,
      this.#knownOfferActorNames,
      line,
      null,
      "sys",
      listed ? [] : serverOffers,
    );
    if (nextOffers !== this.chatOffers) {
      this.chatOffers = nextOffers;
    }
    const prevDocked = this.trade.hullDocked;
    const prevHasVoyage = this.trade.voyage !== null;
    const uwMatch = this.#ofThisShip(UNDER_WAY_RE.exec(trimmed));
    const clrMatch = !uwMatch ? this.#ofThisShip(CLEARANCE_RE.exec(trimmed)) : null;
    if (uwMatch) {
      const destination = (uwMatch.groups?.["dest"] ?? "").trim();
      const leg = Number.parseInt(uwMatch[3] ?? "1", 10) || 1;
      const legs = Number.parseInt(uwMatch[4] ?? "1", 10) || 1;
      const etaIcDays = (uwMatch[5] ?? "").trim();
      const etaUtc = uwMatch[6] ? uwMatch[6].trim() : null;
      this.trade = {
        ...this.trade,
        hullDocked: false,
        voyage: {
          status: "under_way",
          origin: this.trade.voyage?.origin ?? this.ambient.port ?? this.trade.hullPort ?? null,
          destination,
          leg,
          legs,
          etaIcDays,
          etaUtc,
          etaRealSeconds: this.trade.voyage?.etaRealSeconds ?? null,
          progressPermille: this.trade.voyage?.progressPermille ?? 0,
          capturedAtMs: Date.now(),
          summary: `→ ${destination} (leg ${leg}/${legs}) · ETA ${etaIcDays}d${etaUtc ? ` (~${etaUtc})` : ""}`,
        },
      };
      this.#handleVoyageTransition(prevDocked, false, prevHasVoyage, true, true);
    } else if (clrMatch) {
      const destination = (clrMatch.groups?.["dest"] ?? "").trim();
      const etaIcDays = (clrMatch[3] ?? "").trim();
      this.trade = {
        ...this.trade,
        hullDocked: false,
        voyage: {
          status: "under_way",
          origin: this.ambient.port ?? this.trade.hullPort ?? null,
          destination,
          leg: 1,
          legs: 1,
          etaIcDays,
          etaUtc: null,
          etaRealSeconds: null,
          progressPermille: 0,
          capturedAtMs: Date.now(),
          summary: `→ ${destination} · ETA ${etaIcDays}d`,
        },
      };
      this.#handleVoyageTransition(prevDocked, false, prevHasVoyage, true, true);
    } else if (this.#ofThisShip(LOCK_SEALS_RE.exec(trimmed))) {
      const dest = this.trade.voyage?.destination || this.selectedDestination || "Corridor";
      this.trade = {
        ...this.trade,
        hullDocked: false,
        voyage: this.trade.voyage ?? {
          status: "departing",
          origin: this.ambient.port ?? this.trade.hullPort ?? null,
          destination: dest,
          leg: 1,
          legs: 1,
          etaIcDays: "",
          etaUtc: null,
          etaRealSeconds: null,
          progressPermille: 0,
          capturedAtMs: Date.now(),
          summary: `Departing → ${dest}`,
        },
      };
      this.#handleVoyageTransition(prevDocked, false, prevHasVoyage, true, true);
    } else if (AT_PORT_RES.some((re) => this.#ofThisShip(re.exec(trimmed)))) {
      if (this.trade.voyage !== null) {
        this.trade = { ...this.trade, hullDocked: true, voyage: null };
        this.#handleVoyageTransition(prevDocked, true, prevHasVoyage, false, true);
      }
      this.spaceDecoupled = false;
      this.spaceGuidanceMode = null;
      this.spaceAutopilotDest = null;
      this.spaceClampedDerelict = null;
      this.spaceCombatTally = null;
    }
    const guidMatch = /^helm guidance mode set:\s*`?([a-z_]+)`?/i.exec(trimmed);
    const towLockMatch = TOW_LOCK_RE.exec(trimmed);
    const clampLockMatch = CLAMP_LOCK_RE.exec(trimmed);
    const apMatch = /^autopilot engaged for [^`]*`([^`]+)`/i.exec(trimmed);
    // Review B-22: Only update our own bridge seat pill when the assigned actor is "You" or matches our own character name.
    const seatMatch = /^(.+?)\s+now holds `(command|helm|tactical|ew|engineering|flight_ops)` on\b/i.exec(trimmed);
    if (guidMatch?.[1]) {
      this.spaceGuidanceMode = guidMatch[1].toLowerCase();
    } else if (/^(?:Decoupled from corridor leg\b|Ship is already decoupled in free flight)/.test(trimmed)) {
      this.spaceDecoupled = true;
      this.spaceAutopilotDest = null;
    } else if (apMatch?.[1]) {
      this.spaceAutopilotDest = apMatch[1].trim();
    } else if (seatMatch?.[1] && seatMatch?.[2]) {
      const assignedWho = seatMatch[1].trim().toLowerCase();
      const selfName = (this.#hooks.selfCharacterName?.() ?? "").trim().toLowerCase();
      if (assignedWho === "you" || (selfName.length > 0 && assignedWho === selfName)) {
        this.spaceBridgeSeat = seatMatch[2].toLowerCase();
      }
    } else if (/^You vacate your bridge station\b/.test(trimmed)) {
      this.spaceBridgeSeat = null;
    } else if (clampLockMatch?.[1] || clampLockMatch?.[2]) {
      this.spaceClampedDerelict = clampLockMatch[1] ?? clampLockMatch[2] ?? null;
    } else if (towLockMatch?.[1]) {
      this.spaceTowTarget = towLockMatch[1];
      this.spaceClampedDerelict = towLockMatch[1];
    } else if (TOW_RELEASE_RE.test(trimmed)) {
      this.spaceTowTarget = null;
      this.spaceClampedDerelict = null;
    }
    const pSimHist = this.#pendingQueryEntry("simHistory", now);
    if (pSimHist) {
      const simHist = parseSimHistoryMatchLines(line);
      if (simHist.length > 0) {
        this.recentSimReplays = mergeSimHistoryReplays(this.recentSimReplays, simHist);
        markConsumed(pSimHist);
      }
    }
    const spaceEv = parseSpaceCombatEvent(trimmed, ++this.#spaceCombatSeq);
    if (spaceEv !== null) {
      this.#pushSpaceCombatEvent(spaceEv);
      const isPdcConfigToggle =
        spaceEv.kind === "pdc" &&
        /(auto-intercept (enabled|disabled)|mode set)/i.test(spaceEv.summary);
      if (
        !isPdcConfigToggle &&
        (spaceEv.kind === "beam" ||
          spaceEv.kind === "railgun" ||
          spaceEv.kind === "torpedo" ||
          spaceEv.kind === "pdc" ||
          spaceEv.kind === "impact")
      ) {
        const isKill =
          spaceEv.kind === "impact" &&
          /\b(disabled|derelict|destroyed|hulk)\b/i.test(spaceEv.summary);
        this.lastSpaceCombatPulse = { seq: spaceEv.seq, kind: spaceEv.kind, isKill };
      }
    }
    if (this.activeModal !== null && trimmed.length > 0 && !answersDesk) {
      this.#pushModalLine(trimmed);
    }
    return { consumedBySilentQuery };
  }

  /** The sky chart as last read: the port it is of, and the ports that one clears for. */
  #chart: { port: string; venues: readonly string[] } | null = null;
  /** The port and the room that the chart was last asked for, so that each asks once. */
  #chartAskedFor: string | null = null;

  /** The IC clock at the last sky chart. Each chart sets a new one. */
  icClock = $state.raw<{ icNow: number } | null>(null);

  observeSkyChart(frame: ChartFrame): void {
    this.icClock = { icNow: frame.chart.ic_now };
    this.#chart = {
      port: venueNamed(frame.chart.vantage.port)?.id ?? "",
      venues: frame.chart.routes.map((route) => route.venue),
    };
    this.trade = this.#withClearedVenues(this.trade);
  }

  /**
   * `trade` with the ports that this one clears for. The chart is a pull feed, read from the port where the ship is
   * docked, so an arrival asks for it again. So does another room, for a chart that never came or is of another port.
   */
  #withClearedVenues(trade: PortTradeSnapshot): PortTradeSnapshot {
    const here = venueNamed((trade.hullDocked && trade.hullPort) || trade.portName)?.id ?? null;
    const known = here !== null && this.#chart?.port === here;
    const asking = `${here} ${this.roomView?.id}`;
    if (here !== null && !known && this.#chartAskedFor !== asking && this.#hooks.hasPanel(SKY_CHART_FEED)) {
      if (this.#hooks.subscribePanel(SKY_CHART_FEED)) this.#chartAskedFor = asking;
    }
    return { ...trade, clearedVenues: known ? this.#chart!.venues : null };
  }

  observePortTrade(data: unknown): void {
    const prevTrade = this.trade;
    const prevHullId = prevTrade.hullId;
    const prevDocked = prevTrade.hullDocked;
    const prevHasVoyage = prevTrade.voyage !== null;
    if (prevTrade.voyage?.destination) {
      this.#lastVoyageDestination = prevTrade.voyage.destination;
    }
    const alone = decodePortTradeFeed(data, this.goodsById, prevTrade);
    if (alone.venueId !== prevTrade.venueId) this.#tradePageAskedAfter = 0;
    // The reply to a refresh may land before the further page. It begins at the newest listing, so its ids tell.
    const after = this.#tradePageAskedAfter;
    const append = after > 0 && [...alone.asks, ...alone.bids].every((r) => r.listingId < after);
    const updated = this.#withClearedVenues(
      append ? decodePortTradeFeed(data, this.goodsById, prevTrade, true) : alone,
    );
    if (updated.voyage?.destination) {
      this.#lastVoyageDestination = updated.voyage.destination;
    }
    this.trade = updated;

    if (this.#hasHydratedTrade && !append) {
      const now = Date.now();
      const fresh = computeTradeStateDeltas(prevTrade, updated, now);
      if (fresh.length > 0) {
        const active = this.tradeDeltas.filter((d) => d.expiresAtMs > now);
        this.tradeDeltas = [...active, ...fresh].slice(-6);
        const hasCreditOrCargo = fresh.some((d) => d.kind === "credits" || d.kind === "cargo");
        if (hasCreditOrCargo) {
          tacsimAudio.playMarketFillChime();
        } else {
          tacsimAudio.playUiChime();
        }
        if (this.#deltaCleanupTimer !== null) clearTimeout(this.#deltaCleanupTimer);
        this.#deltaCleanupTimer = setTimeout(() => {
          this.#deltaCleanupTimer = null;
          const t = Date.now();
          this.tradeDeltas = this.tradeDeltas.filter((d) => d.expiresAtMs > t);
        }, 4300);
      }
    }
    if (!append) {
      this.#hasHydratedTrade = true;
    }
    const nowHasVoyage = updated.voyage !== null;
    if (nowHasVoyage !== prevHasVoyage || updated.hullDocked !== prevDocked) {
      const hadKnownHullState = prevHullId !== null || this.roomRevision > 0;
      this.#handleVoyageTransition(
        prevDocked,
        updated.hullDocked,
        prevHasVoyage,
        nowHasVoyage,
        hadKnownHullState,
      );
    }

    const res = resolvePendingQuoteFromFeed(updated, this.#pendingQuote, Date.now());
    if (res.clearLatch) {
      this.#pendingQuote = null;
    }
    if (res.acceptCommand) {
      this.#pushModalLine(`[QUOTE VERIFIED] ${res.acceptCommand}`);
      tacsimAudio.playMarketFillChime();
      this.#hooks.sendCommand(res.acceptCommand);
      this.requestPortTrade();
    } else if (res.priceWarning) {
      this.#pushModalLine(`[PRICE MOVED] ${res.priceWarning}`);
    }
  }

  observeSpaceCockpit(data: unknown): void {
    this.spaceFire = decodeSpaceFireFeed(data);
    // Review B-92: Clear cached orbital cluster assay whenever the ship changes cluster or leaves a cluster.
    const nextClusterId = this.spaceFire.mining?.clusterId?.trim().toLowerCase() || null;
    if (nextClusterId !== null) {
      const assayStatusCluster = this.orbitalClusterAssay.status?.clusterId?.trim().toLowerCase() || null;
      const assayNameSlug = this.orbitalClusterAssay.clusterName
        ? this.orbitalClusterAssay.clusterName.trim().toLowerCase().replace(/[^a-z0-9]+/g, "_").replace(/^_|_$/g, "")
        : null;
      const clusterChanged =
        (this.#lastOrbitalClusterId !== null && this.#lastOrbitalClusterId !== nextClusterId) ||
        (assayStatusCluster !== null && assayStatusCluster !== nextClusterId) ||
        (this.#lastOrbitalClusterId === null &&
          assayStatusCluster === null &&
          assayNameSlug !== null &&
          assayNameSlug.length > 0 &&
          assayNameSlug !== nextClusterId &&
          !nextClusterId.startsWith(assayNameSlug) &&
          !assayNameSlug.startsWith(nextClusterId));
      if (clusterChanged) {
        this.orbitalClusterAssay = emptyOrbitalClusterAssayState();
      }
      this.#lastOrbitalClusterId = nextClusterId;
    } else if (this.#lastOrbitalClusterId !== null && this.spaceFire.mining === null) {
      this.orbitalClusterAssay = emptyOrbitalClusterAssayState();
      this.#lastOrbitalClusterId = null;
    }
    const obj = asObj(data);
    // B-007: the frame says whether the ship flies free, to all the crew and after a reload.
    if (typeof obj?.["free_flight"] === "boolean") this.spaceDecoupled = obj["free_flight"];
    // Review B-22: Prefer structured bridge seat from the cockpit frame when provided.
    const rawSeat = obj
      ? (typeof obj["seat"] === "string"
          ? obj["seat"]
          : typeof obj["bridge_seat"] === "string"
            ? obj["bridge_seat"]
            : null)
      : null;
    if (rawSeat && /^(command|helm|tactical|ew|engineering|flight_ops)$/i.test(rawSeat.trim())) {
      this.spaceBridgeSeat = rawSeat.trim().toLowerCase();
    }
  }

  observeContentFeed(data: unknown): void {
    this.#ensureSessionScope();
    const obj = asObj(data);
    if (!obj) return;

    const now = Date.now();
    this.#expireTimedOutPacks(now);

    const op = typeof obj["op"] === "string" ? obj["op"] : "";
    // Manifest frame (`op: "manifest"`, `packs: [{ id, category, sha256 }, ...]`)
    if (op === "manifest" || Array.isArray(obj["packs"])) {
      this.#manifestReceived = true;
      this.#manifestInFlightAtMs = null;
      this.#manifestRetryCount = 0;

      const packs = Array.isArray(obj["packs"]) ? obj["packs"] : [];
      const wanted: string[] = [];
      for (const item of packs) {
        const p = asObj(item);
        if (!p) continue;
        const id = typeof p["id"] === "string" ? p["id"] : "";
        const cat = typeof p["category"] === "string" ? p["category"] : "";
        const digest =
          typeof p["sha256"] === "string" && p["sha256"].trim().length > 0
            ? p["sha256"].trim()
            : null;
        if (!id) continue;
        const prevDigest = this.#manifestDigests.get(id) ?? null;
        if (digest !== null) {
          this.#manifestDigests.set(id, digest);
          if (prevDigest !== null && prevDigest !== digest) {
            this.#packRetryCounts.delete(id);
            this.#packRetryAfterMs.delete(id);
          }
        }
        if (
          cat === "neighborhood" ||
          cat === "cast" ||
          cat === "unit" ||
          cat === "market"
        ) {
          const cached = this.#rawPacks.get(id);
          if (cached && digest !== null && cached.sha256 !== digest) {
            this.#evictCachedPack(id);
            this.#packRetryCounts.delete(id);
            this.#packRetryAfterMs.delete(id);
          }

          if (this.#packsFailed.has(id)) {
            const failedDigest = this.#packsFailed.get(id) ?? null;
            if (digest !== null && failedDigest !== digest) {
              this.#packsFailed.delete(id);
              this.#packRetryCounts.delete(id);
              this.#packRetryAfterMs.delete(id);
            }
          }

          const inFlight = this.#packsInFlight.get(id);
          if (inFlight && digest !== null && inFlight.sha256 !== digest) {
            this.#packsInFlight.delete(id);
            this.#packRetryCounts.delete(id);
            this.#packRetryAfterMs.delete(id);
          }

          if (
            !this.#rawPacks.has(id) &&
            !this.#packsInFlight.has(id) &&
            !this.#packsFailed.has(id)
          ) {
            wanted.push(id);
          }
        }
      }
      this.#enqueuePackFetches(wanted, now);
      return;
    }

    // Individual pack frame (`op: "pack"`, `found`, `id`, `requested_id`, `sha256`, `json`);
    // a pack the server no longer has (`found: false`) is recorded in `#packsFailed`
    // and is not re-asked unless the manifest digest changes.
    const id = typeof obj["id"] === "string" ? obj["id"] : "";
    const reqId = typeof obj["requested_id"] === "string" ? obj["requested_id"] : "";
    const packSha =
      typeof obj["sha256"] === "string" && obj["sha256"].trim().length > 0
        ? obj["sha256"].trim()
        : null;

    const clearPendingId = (key: string): void => {
      if (!key) return;
      this.#packsInFlight.delete(key);
      this.#packRetryCounts.delete(key);
      this.#packRetryAfterMs.delete(key);
      const qIdx = this.#packQueue.indexOf(key);
      if (qIdx >= 0) this.#packQueue.splice(qIdx, 1);
    };
    clearPendingId(id);
    clearPendingId(reqId);

    if (obj["found"] === false) {
      const failedDigest =
        (id ? this.#manifestDigests.get(id) : undefined) ??
        (reqId ? this.#manifestDigests.get(reqId) : undefined) ??
        null;
      if (id) this.#packsFailed.set(id, failedDigest);
      if (reqId) this.#packsFailed.set(reqId, failedDigest);
      this.#schedulePackMaintenance(now);
      return;
    }

    const jsonText =
      typeof obj["json"] === "string"
        ? obj["json"]
        : obj["pack"] && typeof obj["pack"] === "object"
          ? JSON.stringify(obj["pack"])
          : "";
    if (!id || !jsonText) {
      this.#schedulePackMaintenance(now);
      return;
    }

    const expectedDigest =
      this.#manifestDigests.get(id) ??
      (reqId ? this.#manifestDigests.get(reqId) : undefined) ??
      null;
    if (packSha !== null && expectedDigest !== null && packSha !== expectedDigest) {
      // Stale in-flight reply from an older manifest; re-fetch the current digest.
      this.#enqueuePackFetches([id], now);
      return;
    }

    const effectiveSha = packSha ?? expectedDigest;
    this.#rawPacks.set(id, { json: jsonText, sha256: effectiveSha, canonicalId: id });
    this.#packsFailed.delete(id);
    if (reqId && reqId !== id) {
      this.#rawPacks.set(reqId, { json: jsonText, sha256: effectiveSha, canonicalId: id });
      this.#packsFailed.delete(reqId);
    }

    if (id === "goods" || reqId === "goods") {
      this.goodsById = parseGoodsJson(jsonText);
    } else if (id.startsWith("neighborhood.") || reqId.startsWith("neighborhood.")) {
      const targetPackId = this.#authoritativeStationPackId();
      if (id === targetPackId || reqId === targetPackId) {
        this.#rebuildStationPack(targetPackId);
        if (!this.isAboardShip && this.roomView) {
          const resolvedEntry = resolveStationPackAndEntry(
            this.roomView,
            this.ambient,
            this.stationPack,
          ).entryId;
          this.serverStationRoomEntry = resolvedEntry;
          if (
            !this.view3dOpen ||
            !this.physicalLocationKey ||
            !this.stationPack.rooms.has(this.physicalLocationKey)
          ) {
            this.physicalLocationKey = resolvedEntry;
          }
        }
      }
    } else if (id.startsWith("cast.") || reqId.startsWith("cast.")) {
      this.#rebuildStationPack(this.#authoritativeStationPackId());
    } else {
      const normUnit = normalizeUnitId(id);
      const normReq = reqId ? normalizeUnitId(reqId) : null;
      const targetUnit = this.#desiredShipUnitId || this.shipTemplate.unitId;
      if (normUnit === targetUnit || normReq === targetUnit) {
        this.#rebuildShipTemplate(targetUnit);
        if (this.isAboardShip && this.roomView) {
          const resolvedComp = resolveShipCompartmentFromRoom(
            this.roomView,
            this.ambient,
            this.shipTemplate,
          );
          if (resolvedComp !== null) {
            this.serverShipCompartment = resolvedComp;
            if (!this.view3dOpen || !this.physicalLocationKey) {
              this.physicalLocationKey = resolvedComp;
            }
          }
        }
      }
    }
    this.packsRevision += 1;
    this.#schedulePackMaintenance(now);
  }

  requestPortTrade(afterListingId?: number): void {
    if (this.#hooks.hasPanel(PORT_TRADE_FEED)) {
      if (afterListingId && afterListingId > 0) {
        this.#tradePageAskedAfter = Math.max(this.#tradePageAskedAfter, afterListingId);
        this.#hooks.subscribePanel(PORT_TRADE_FEED, { after: afterListingId });
      } else {
        this.#hooks.subscribePanel(PORT_TRADE_FEED);
      }
    } else if (!this.fieldAndRigs.friendlyFireVoidPending) {
      this.#hooks.sendCommand("+market/list");
      this.#hooks.sendCommand("+credit");
      this.#hooks.sendCommand("+ship");
    }
  }

  openModal(kind: TacsimModalKind): void {
    this.activeModal = kind;
    this.modalLog = [];
    this.ensurePacksSynced();
    if (kind === "coop") {
      this.coopSuggestedHull = suggestUniqueHullName();
    } else if (kind === "trade" || kind === "inventory" || kind === "sailing" || kind === "sim") {
      this.requestPortTrade();
      if (kind === "sailing") {
        this.#dispatchUiQuery("+ship/orders");
      }
    } else if (kind === "world") {
      // Review B-26: Query ONLY the default active tab on open instead of flooding 13 commands at once.
      this.refreshWorldAffairs("factions");
    } else if (kind === "squad") {
      // Review B-26: Query ONLY the default active tab on open instead of flooding 17 commands at once.
      this.refreshSquadAndLog("party");
    }
  }

  refreshFieldAndRigs(force = false): void {
    this.#dispatchUiQuery("+field", force);
    this.#dispatchUiQuery("+tv", force);
  }

  refreshTravelSeatsOrders(scope: "all" | "travel" | "command", force = false): void {
    if (scope === "all" || scope === "travel") {
      this.#dispatchUiQuery("+travel/status", force);
      this.#dispatchUiQuery("+travel", force);
      this.#dispatchUiQuery("+stakeout", force);
    }
    if (scope === "all" || scope === "command") {
      this.#dispatchUiQuery("+seat/list", force);
      if (this.#dispatchUiQuery("+orders", force)) {
        this.travelSeatsOrders = prepareFreshOrdersQuery(this.travelSeatsOrders);
      }
    }
  }

  refreshQuartersAndRelay(scope: "all" | "quarters" | "billets" | "relay", force = false): void {
    if (scope === "all" || scope === "quarters") {
      if (this.#dispatchUiQuery("+home", force)) {
        this.quartersAndRelay = prepareFreshHome(this.quartersAndRelay);
      }
    }
    if (scope === "all" || scope === "billets") {
      this.#dispatchUiQuery("+stations", force);
    }
    if (scope === "all" || scope === "relay") {
      if (this.#dispatchUiQuery("+relay", force)) {
        this.quartersAndRelay = prepareFreshRelayReceipts(this.quartersAndRelay);
      }
      this.#dispatchUiQuery("+relay/receipts", force);
      this.#dispatchUiQuery("+relaypair", force);
      this.#dispatchUiQuery("+relayfleet", force);
    }
  }

  inspectOperationMuster(opId: string): void {
    const cmd = buildMusterCommand(opId, false);
    if (!cmd) return;
    this.#dispatchUiQuery(cmd, true);
  }

  refreshSquadAndLog(scope: "all" | "party" | "blackbox" | "law" | "notes", force = false): void {
    if (scope === "all" || scope === "party") {
      this.#dispatchUiQuery("+party", force);
    }
    if (scope === "all" || scope === "law") {
      this.#dispatchUiQuery("+law", force);
    }
    if (scope === "all" || scope === "notes") {
      this.#dispatchUiQuery("+notes", force);
    }
    if (scope === "all" || scope === "blackbox") {
      const boxCmd = buildBlackBoxCommand(this.trade.hullId, 24);
      if (boxCmd && this.#dispatchUiQuery(boxCmd, force)) {
        this.squadAndLog = prepareFreshBlackBox(this.squadAndLog);
      }
    }
  }

  refreshWorldAffairs(scope: "all" | "factions" | "clocks" | "territory" | "chronicle", force = false): void {
    if (scope === "all" || scope === "factions") {
      this.#dispatchUiQuery("+factions", force);
      this.#dispatchUiQuery("+standing", force);
    }
    if (scope === "all" || scope === "clocks") {
      this.#dispatchUiQuery("+clocks", force);
    }
    if (scope === "all" || scope === "territory") {
      this.#dispatchUiQuery("+territory", force);
      this.#dispatchUiQuery("+operation", force);
    }
    if (scope === "all" || scope === "chronicle") {
      this.#dispatchUiQuery("+chronicle", force);
    }
  }

  inspectWorldFaction(factionName: string): void {
    this.worldAffairs = selectWorldFaction(this.worldAffairs, factionName);
    const facCmd = buildFactionInspectCommand(factionName);
    const standCmd = buildStandingInspectCommand(factionName);
    if (facCmd) this.#dispatchUiQuery(facCmd, true);
    if (standCmd) this.#dispatchUiQuery(standCmd, true);
  }

  requestChronicleArchivePage(page: number): void {
    if (!Number.isInteger(page) || page < 0) return;
    this.#dispatchUiQuery(`+chronicle/archive ${page}`, true);
  }

  refreshComplianceAndTickets(force = false): void {
    if (this.#dispatchUiQuery("+record", force)) {
      this.complianceAndTickets = prepareFreshRecord(this.complianceAndTickets);
    }
    this.#dispatchUiQuery("+enduser", force);
    this.#dispatchUiQuery("+jobs", force);
  }

  refreshSceneAndRecap(force = false): void {
    this.#dispatchUiQuery("+scene", force);
    if (this.#dispatchUiQuery("+recap", force)) {
      this.sceneAndNpcIntel = prepareRecapQuery(this.sceneAndNpcIntel, null);
    }
  }

  requestRecapArchivePage(page: number): void {
    const safePage = Math.max(0, Math.floor(page));
    if (this.#dispatchUiQuery(buildRecapCommand(safePage), true)) {
      this.sceneAndNpcIntel = prepareRecapQuery(this.sceneAndNpcIntel, safePage);
    }
  }

  refreshIntelLog(subjectFilter?: string, force = false): void {
    this.#dispatchUiQuery(buildIntelQueryCommand(subjectFilter), force);
  }

  queryNpcRelationship(npcName: string): void {
    const cmd = buildNpcRelationshipCommand(npcName);
    if (!cmd) return;
    this.sceneAndNpcIntel = prepareRelationshipQuery(this.sceneAndNpcIntel, npcName);
    this.#dispatchUiQuery(cmd, true);
  }

  queryNpcLore(npcName: string, topic: string): void {
    const cmd = buildNpcLoreCommand(npcName, topic);
    if (!cmd) return;
    this.sceneAndNpcIntel = prepareLoreQuery(this.sceneAndNpcIntel, npcName, topic);
    this.#dispatchUiQuery(cmd, true);
  }

  refreshWorldgenBuilder(force = false): void {
    this.#dispatchUiQuery("+build/status", force);
  }

  inspectBuildProposal(id: string): void {
    const cmd = buildProposalShowCommand(id);
    if (!cmd) return;
    this.#dispatchUiQuery(cmd, true);
  }

  inspectSupportTicket(jobId: string): void {
    const cmd = buildTicketReadCommand(jobId);
    if (!cmd) return;
    this.#dispatchUiQuery(cmd, true);
  }

  openInventoryModal(goodId?: string): void {
    this.selectedInventoryGood = goodId ?? null;
    this.openModal("inventory");
  }

  openNpcModal(actor: { id: string; name: string; bio: string; isNpc: boolean }): void {
    this.focusedNpc = actor;
    this.modalLog = [];
    this.activeModal = "npc";
  }

  openDetailModal(title: string, body: string, lookCmd?: string): void {
    this.detailModal = { title, body };
    this.modalLog = [];
    this.activeModal = "detail";
    if (lookCmd) {
      this.#hooks.sendCommand(lookCmd);
    }
  }

  openShipHoldManifestModal(): void {
    const hull = this.trade.hullName ?? this.ambient.hullName ?? "Active Vessel";
    const s = this.trade.stowage;
    const cargoT = (s.cargoKg / 1000).toFixed(1);
    const cargoMaxT = Math.round(s.cargoMaxKg / 1000);
    const volM3 = (s.cargoL / 1000).toFixed(1);
    const volMaxM3 = Math.round(s.cargoMaxL / 1000);
    const fuelT = (s.propellantKg / 1000).toFixed(1);
    const fuelMaxT = Math.round(s.propellantMaxKg / 1000);
    const lines: string[] = [
      `${hull.toUpperCase()} — CARGO HOLD MANIFEST`,
      `Cargo Mass: ${cargoT} / ${cargoMaxT} t · Volume: ${volM3} / ${volMaxM3} m³`,
      `Reaction Tank: ${fuelT} / ${fuelMaxT} t · Crew Stores: ${Math.floor(s.provisionsCrewDays)} / ${Math.round(s.provisionsMaxCrewDays)} crew-days`,
    ];
    if (s.cargoLines.length > 0) {
      lines.push("", "Stowed Cargo Lots:");
      for (const lot of s.cargoLines.slice(0, 8)) {
        const massT = (lot.massKg / 1000).toFixed(1);
        lines.push(`• ${lot.label || lot.good}: ${lot.qty} ${lot.unit} (${massT} t)`);
      }
    } else {
      lines.push("", "Cargo hold is currently empty.");
    }
    this.openDetailModal("Cargo Hold Manifest Console", lines.join("\n"), "+ship/hold");
  }

  openCrewShipLogModal(): void {
    const hull = this.trade.hullName ?? this.ambient.hullName ?? "Active Vessel";
    const lines: string[] = [`${hull.toUpperCase()} — CREW QUARTERS LOG & TOURNAMENT JOURNAL`];
    if (this.trade.voyage) {
      const v = this.trade.voyage;
      lines.push(`Voyage Under Way: → ${v.destination} (Leg ${v.leg}/${v.legs} · ETA ${v.etaIcDays || "en route"})`);
    } else if (this.trade.hullDocked || this.ambient.docked) {
      const port = formatArrivalPortDisplayName(this.trade.hullPort ?? this.ambient.port ?? "Port");
      lines.push(`Status: Docked at ${port}`);
    }
    const drills = this.trade.simulator?.tournaments ?? [];
    if (drills.length > 0) {
      lines.push("", "Co-op Async Sim Tournament Standing:");
      for (const d of drills) {
        const pb =
          d.myBestScore !== null && d.myBestRank !== null
            ? `Rank #${d.myBestRank} (${d.myBestScore} pts)`
            : "Not flown";
        lines.push(`• ${d.title || d.id}: ${pb}`);
      }
    } else {
      lines.push("", "Head down to Engineering during transit to post verified Co-op Async Sim Tournament runs.");
    }
    this.openDetailModal("Crew Quarters — Ship Log & Tournament Desk", lines.join("\n"), "+ship/orders");
  }

  closeModal(): void {
    this.activeModal = null;
    this.helpPage = null;
  }

  sitAtBridgeHelm(): void {
    this.seatedAtBridgeHelm = true;
    this.orbitalCruiseView = false;
    this.#hooks.sendCommand("+helm/station command");
    if (this.#hooks.hasPanel("space.cockpit")) {
      this.#hooks.subscribePanel("space.cockpit");
    }
    if (this.#hooks.hasPanel("space.holotank")) {
      this.#hooks.subscribePanel("space.holotank");
    }
  }

  standFromBridgeHelm(): void {
    this.seatedAtBridgeHelm = false;
  }

  setOrbitalCruiseView(enabled: boolean): void {
    this.orbitalCruiseView = enabled;
    this.#playerChoseBridgeInterior = !enabled;
    if (enabled) {
      this.seatedAtBridgeHelm = false;
    }
  }

  dismissRecentArrival(): void {
    this.recentArrivalPort = null;
  }

  dismissTradeDelta(id: string): void {
    this.tradeDeltas = this.tradeDeltas.filter((d) => d.id !== id);
  }

  consumeChatOffer(key: string): void {
    this.chatOffers = consumeChatOfferKey(this.chatOffers, key);
  }

  /** A chip leaves the bar when its own command is sent. */
  chatOfferSent(line: string): void {
    const sent = this.chatOffers.find((o) => o.command === line);
    if (sent) {
      this.consumeChatOffer(sent.key);
    }
  }

  clearChatOffers(): void {
    this.chatOffers = [];
  }

  #handleVoyageTransition(
    wasDocked: boolean,
    nowDocked: boolean,
    hadVoyage: boolean,
    hasVoyage: boolean,
    allowDepartureCinematic: boolean,
  ): void {
    if (!this.isAboardShip) return;
    if (this.trade.voyage?.destination) {
      this.#lastVoyageDestination = this.trade.voyage.destination;
    }
    const launched =
      allowDepartureCinematic &&
      wasDocked &&
      (!nowDocked || (!hadVoyage && hasVoyage));
    const arrived = !hasVoyage && (hadVoyage || (!wasDocked && nowDocked));

    if (launched) {
      this.#playerChoseBridgeInterior = false;
      this.departureStartedAtMs = Date.now();
      this.orbitalCruiseView = true;
      this.seatedAtBridgeHelm = false;
      this.recentArrivalPort = null;
    } else if (arrived) {
      this.#playerChoseBridgeInterior = false;
      this.orbitalCruiseView = false;
      this.departureStartedAtMs = null;
      if (!this.ambient.settledPad) {
        const portName = formatArrivalPortDisplayName(
          this.trade.hullPort ?? this.ambient.port ?? this.#lastVoyageDestination,
        );
        if (portName) {
          this.recentArrivalPort = portName;
        }
      }
    } else if (
      hasVoyage &&
      !nowDocked &&
      !this.#playerChoseBridgeInterior &&
      !this.orbitalCruiseView &&
      !this.seatedAtBridgeHelm
    ) {
      this.orbitalCruiseView = true;
    }
  }

  executeUiOrMushAction(action: string): void {
    if (!action) return;
    if (action === "ui:goto_bridge") {
      const fromComp = this.physicalLocationKey ?? this.serverShipCompartment ?? "airlock";
      const hops = findShipExitPath(this.shipTemplate, fromComp, "bridge");
      this.#hooks.sendCommand(hops[0]?.command ?? "bridge");
      return;
    }
    if (action === "ui:goto_engineering") {
      if (this.seatedAtBridgeHelm) {
        this.standFromBridgeHelm();
      }
      if (this.orbitalCruiseView) {
        this.setOrbitalCruiseView(false);
      }
      const fromComp = this.physicalLocationKey ?? this.serverShipCompartment ?? "bridge";
      if (fromComp === "engineering") {
        this.openModal("sim");
        return;
      }
      const hops = findShipExitPath(this.shipTemplate, fromComp, "engineering");
      this.#hooks.sendCommand(hops[0]?.command ?? "engineering");
      return;
    }
    if (action === "ui:open_ship_hold" || action === "desk:ship_hold") {
      this.openShipHoldManifestModal();
      return;
    }
    if (action === "ui:open_ship_log" || action === "desk:ship_log") {
      this.openCrewShipLogModal();
      return;
    }
    if (action === "ui:open_ship_sim" || action === "desk:ship_sim") {
      this.openModal("sim");
      return;
    }
    if (action === "ui:open_coop") {
      this.openModal("coop");
      return;
    }
    if (action === "ui:open_trade") {
      this.openModal("trade");
      return;
    }
    if (action === "ui:open_inventory") {
      this.openInventoryModal();
      return;
    }
    if (action === "ui:open_sailing") {
      this.openModal("sailing");
      return;
    }
    if (action === "ui:open_sim") {
      this.openModal("sim");
      return;
    }
    if (action === "ui:open_rig") {
      this.openModal("rig");
      return;
    }
    if (action === "ui:sit_helm" || action === "seat:helm") {
      this.sitAtBridgeHelm();
      return;
    }
    if (action === "ui:stand_helm") {
      this.standFromBridgeHelm();
      return;
    }
    if (action === "ui:dock_destination") {
      this.#hooks.sendCommand(`+helm/dock ${this.dockTarget}`);
      return;
    }
    this.#hooks.sendCommand(action);
  }

  buyListing(row: PortListingRow, qty: number): void {
    const started = beginOneClickBuy(row, qty, Date.now(), this.trade.quotes);
    if (!started) return;
    this.#pendingQuote = started.latch;
    this.#pushModalLine(`> ${started.quoteCommand}`);
    this.#hooks.sendCommand(started.quoteCommand);
    this.requestPortTrade();
  }

  buyListingAtomic(row: PortListingRow, qty: number): void {
    const cmd = formatOneClickAtomicBuyCommand(row, qty);
    if (!cmd) return;
    this.#pushModalLine(`> ${cmd}`);
    tacsimAudio.playMarketFillChime();
    this.#hooks.sendCommand(cmd);
    this.requestPortTrade();
  }

  /**
   * Review B-154: Commit-paced batch buy for multi-item Top Up All (fuel + stores),
   * dispatching item 0 immediately and holding items 1..N-1 until each server `"Done."` receipt.
   */
  buyListingsAtomicBatch(items: ReadonlyArray<{ ask: PortListingRow; qty: number }>): void {
    const clean: Array<{ cmd: string; ask: PortListingRow; qty: number }> = [];
    for (const item of items) {
      const cmd = formatOneClickAtomicBuyCommand(item.ask, item.qty);
      if (cmd) clean.push({ cmd, ask: item.ask, qty: item.qty });
    }
    if (clean.length === 0) return;
    if (clean.length === 1) {
      this.buyListingAtomic(clean[0]!.ask, clean[0]!.qty);
      return;
    }
    const byCmd = new Map<string, { ask: PortListingRow; qty: number }>();
    const cmds: string[] = [];
    for (const entry of clean) {
      if (!byCmd.has(entry.cmd)) {
        byCmd.set(entry.cmd, { ask: entry.ask, qty: entry.qty });
        cmds.push(entry.cmd);
      }
    }
    this.batchDispatcher.enqueue(
      cmds,
      (cmd) => {
        this.#pushModalLine(`> ${cmd}`);
        tacsimAudio.playMarketFillChime();
        this.#hooks.sendCommand(cmd);
      },
      () => this.requestPortTrade(),
      (reason, dropped) => {
        this.logStoppedBatch(reason, dropped);
        this.requestPortTrade();
      },
    );
  }

  sellListing(
    row: PortListingRow,
    qty: number,
    sellAll = false,
    fromVaultId?: number | null,
  ): void {
    // Parts sell one at a time: the server refuses a count of them, and `=all` of two or more.
    const part = isPartGood(row.goodId);
    const cmd = formatOneClickSellCommand(row.listingId, part ? 1 : qty, sellAll && !part, fromVaultId);
    this.#pushModalLine(`> ${cmd}`);
    tacsimAudio.playMarketFillChime();
    this.#hooks.sendCommand(cmd);
    this.requestPortTrade();
  }

  /** A dialog's button asks the server something: its line goes in the dialog's log, over the answer. */
  logAsk(cmd: string): void {
    this.#pushModalLine(`> ${cmd.trim()}`);
    this.#askedInLog = cmd.trim();
  }

  /**
   * A run of commands ended early: say why, and how many were not sent. The scrollback has it too, since the
   * run also ends when its dialog closes (53a B-229).
   */
  logStoppedBatch(reason: string, dropped: number): void {
    if (dropped === 0) return;
    const said = `${reason} ${dropped} more ${dropped === 1 ? "command was" : "commands were"} not sent.`;
    this.#pushModalLine(said);
    this.#hooks.notice?.(said);
  }

  #pushModalLine(line: string): void {
    const next = [...this.modalLog, line];
    if (next.length > 64) next.splice(0, next.length - 64);
    this.modalLog = next;
  }

  #maybeAutoRefreshTrade(nowMs: number): void {
    if (this.isAboardShip || !this.#hooks.hasPanel(PORT_TRADE_FEED)) return;
    const entry = (this.serverStationRoomEntry ?? "").toLowerCase();
    const inLiveRoom =
      entry === "room.simulator_lobby" || entry.includes("berth_gallery");
    const modalWantsTrade =
      this.activeModal === "trade" ||
      this.activeModal === "inventory" ||
      this.activeModal === "sailing" ||
      this.activeModal === "sim";
    if ((inLiveRoom || modalWantsTrade) && nowMs - this.#lastAutoTradeRefreshAt >= 650) {
      this.#lastAutoTradeRefreshAt = nowMs;
      this.requestPortTrade();
    }
  }

  #currentSessionScopeKey(): string | null {
    return this.#hooks.sessionScopeKey?.() ?? this.#hooks.selfCharacterId();
  }

  #ensureSessionScope(): void {
    const scope = this.#currentSessionScopeKey();
    if (
      scope !== null &&
      this.#activeSessionScopeKey !== null &&
      scope !== this.#activeSessionScopeKey
    ) {
      this.#resetPackCaches();
      this.syncCharacterAvatarScope();
    }
    if (scope !== null) {
      this.#activeSessionScopeKey = scope;
    }
  }

  #resetPackCaches(): void {
    this.#hasHydratedTrade = false;
    this.tradeDeltas = [];
    if (this.#deltaCleanupTimer !== null) {
      clearTimeout(this.#deltaCleanupTimer);
      this.#deltaCleanupTimer = null;
    }
    this.#rawPacks.clear();
    this.#manifestDigests.clear();
    this.#packsInFlight.clear();
    this.#packsFailed.clear();
    this.#packRetryCounts.clear();
    this.#packRetryAfterMs.clear();
    this.#packQueue = [];
    this.#manifestReceived = false;
    this.#manifestInFlightAtMs = null;
    this.#manifestRetryCount = 0;
    this.#desiredStationPackId = "neighborhood.ceres_freeport";
    this.#desiredShipUnitId = "tacsim.unit.dray";
    this.stationPack = buildFallbackFreeport();
    this.shipTemplate = buildFallbackDray("tacsim.unit.dray");
    this.goodsById = buildFallbackGoodsTable();
    if (this.#packDrainTimer !== null) {
      clearTimeout(this.#packDrainTimer);
      this.#packDrainTimer = null;
    }
    if (this.#packRetryTimer !== null) {
      clearTimeout(this.#packRetryTimer);
      this.#packRetryTimer = null;
    }
    this.packsRevision += 1;
  }

  #evictCachedPack(id: string): void {
    this.#rawPacks.delete(id);
    const normUnit = normalizeUnitId(id);
    this.#rawPacks.delete(normUnit);
    for (const [k, v] of [...this.#rawPacks.entries()]) {
      if (v.canonicalId === id) {
        this.#rawPacks.delete(k);
      }
    }
  }

  #authoritativeStationPackId(): string {
    if (this.ambient.atlasPack) return this.ambient.atlasPack;
    if (this.roomView) {
      const res = resolveStationPackAndEntry(this.roomView, this.ambient, this.stationPack);
      if (res.desiredPackId !== this.stationPack.packId) {
        return res.desiredPackId;
      }
    }
    return this.#desiredStationPackId || this.stationPack.packId;
  }

  #schedulePackRetry(id: string, now: number): void {
    if (this.#rawPacks.has(id) || this.#packsFailed.has(id)) return;
    const attempts = (this.#packRetryCounts.get(id) ?? 0) + 1;
    this.#packRetryCounts.set(id, attempts);
    if (attempts > PACK_MAX_RETRIES) {
      this.#packRetryAfterMs.delete(id);
      return;
    }
    const delayMs = Math.min(16_000, PACK_RETRY_BASE_DELAY_MS * Math.pow(2, attempts - 1));
    this.#packRetryAfterMs.set(id, now + delayMs);
    if (!this.#packQueue.includes(id)) {
      this.#packQueue.push(id);
    }
  }

  #expireTimedOutPacks(now: number): void {
    for (const [id, entry] of [...this.#packsInFlight.entries()]) {
      if (now - entry.sentAtMs < PACK_IN_FLIGHT_TIMEOUT_MS) continue;
      this.#packsInFlight.delete(id);
      this.#schedulePackRetry(id, now);
    }
  }

  #schedulePackMaintenance(now: number): void {
    let nextWakeMs = Infinity;
    for (const entry of this.#packsInFlight.values()) {
      const exp = entry.sentAtMs + PACK_IN_FLIGHT_TIMEOUT_MS;
      if (exp < nextWakeMs) nextWakeMs = exp;
    }
    for (const id of this.#packQueue) {
      const retryAt = this.#packRetryAfterMs.get(id);
      if (retryAt !== undefined && retryAt < nextWakeMs) {
        nextWakeMs = retryAt;
      }
    }
    if (this.#packRetryTimer !== null) {
      clearTimeout(this.#packRetryTimer);
      this.#packRetryTimer = null;
    }
    if (!Number.isFinite(nextWakeMs)) return;
    const delay = Math.max(10, nextWakeMs - now);
    this.#packRetryTimer = unrefTimer(
      setTimeout(() => {
        this.#packRetryTimer = null;
        this.#pumpPackQueue(Date.now());
      }, delay),
    );
  }

  #enqueuePackFetches(ids: string[], now = Date.now()): void {
    for (const id of ids) {
      if ((this.#packRetryCounts.get(id) ?? 0) > PACK_MAX_RETRIES) continue;
      if (
        !this.#packQueue.includes(id) &&
        !this.#rawPacks.has(id) &&
        !this.#packsInFlight.has(id) &&
        !this.#packsFailed.has(id)
      ) {
        this.#packQueue.push(id);
      }
    }
    this.#pumpPackQueue(now);
  }

  #pumpPackQueue(now = Date.now()): void {
    this.#expireTimedOutPacks(now);
    if (this.#packDrainTimer === null && this.#packQueue.length > 0) {
      const readyBatch: string[] = [];
      const deferred: string[] = [];
      for (const id of this.#packQueue) {
        if (this.#rawPacks.has(id) || this.#packsInFlight.has(id) || this.#packsFailed.has(id)) {
          continue;
        }
        const retryAfter = this.#packRetryAfterMs.get(id) ?? 0;
        if (readyBatch.length < 3 && retryAfter <= now) {
          readyBatch.push(id);
        } else {
          deferred.push(id);
        }
      }
      this.#packQueue = deferred;

      for (const id of readyBatch) {
        const sent = this.#hooks.subscribePanel(TACSIM_CONTENT_FEED, { op: "pack", id });
        if (sent) {
          this.#packsInFlight.set(id, {
            sentAtMs: now,
            sha256: this.#manifestDigests.get(id) ?? null,
          });
          this.#packRetryAfterMs.delete(id);
        } else {
          this.#schedulePackRetry(id, now);
        }
      }

      const hasMoreReady = this.#packQueue.some(
        (id) => (this.#packRetryAfterMs.get(id) ?? 0) <= now,
      );
      if (hasMoreReady) {
        this.#packDrainTimer = unrefTimer(
          setTimeout(() => {
            this.#packDrainTimer = null;
            this.#pumpPackQueue(Date.now());
          }, 260),
        );
      }
    }
    this.#schedulePackMaintenance(now);
  }

  refreshAvatars(): void {
    if (!this.#hooks.hasPanel(AVATAR_FEED)) return;
    this.#hooks.subscribePanel(AVATAR_FEED);
  }

  previewSelfAvatar(profile: AvatarProfile): void {
    this.selfAvatar = clampAvatarProfile(profile);
    this.#avatarEdited = true;
  }

  /** The customizer closed: an edit that was not saved goes. */
  discardAvatarEdits(): void {
    this.selfAvatar = this.#savedAvatar;
    this.#avatarEdited = false;
  }

  saveSelfAvatar(profile: AvatarProfile): void {
    const clean = clampAvatarProfile(profile);
    this.#savedAvatar = clean;
    this.discardAvatarEdits();
    saveLocalAvatar(clean, this.#hooks.selfCharacterId());
    // The avatar feed answers a save, and that answer is what sets `avatarSyncedWire` (B-342).
    this.#hooks.sendCommand(`+avatar/set ${encodeAvatarSpec(clean)}`);
  }

  resetSelfAvatar(): void {
    this.#savedAvatar = createDefaultAvatar("trooper_f");
    this.discardAvatarEdits();
    this.avatarSyncedWire = null;
    clearLocalAvatar(this.#hooks.selfCharacterId());
    this.#hooks.sendCommand("+avatar/reset");
  }

  /** Saves the player's own description, on one line. The feed answers with the text as it is stored. */
  saveSelfDescription(text: string): void {
    this.#hooks.sendCommand(`@desc me=${text}`);
  }

  observeAvatarPanel(raw: unknown): void {
    const obj = asObj(raw);
    if (!obj) return;
    const selfId =
      typeof obj["self_id"] === "string" && obj["self_id"].trim()
        ? obj["self_id"].trim()
        : this.#hooks.selfCharacterId();
    if (selfId && selfId !== this.#avatarCharacterKey) this.#scopeAvatars(selfId);
    // A change brings the part that changed, and a keyframe brings both.
    const part = (key: string, held: string | null | undefined): string | null =>
      key in obj ? (typeof obj[key] === "string" ? obj[key] : null) : (held ?? null);
    if ("self_line" in obj || "self_description" in obj) {
      this.lookParts = {
        line: part("self_line", this.lookParts?.line),
        own: part("self_description", this.lookParts?.own),
      };
    }
    const adoptOwn = (look: AvatarProfile | null): void => {
      this.#savedAvatar = look ?? createDefaultAvatar("trooper_f");
      this.avatarSyncedWire = look ? encodeAvatarSpec(look) : null;
      if (look) saveLocalAvatar(look, selfId);
      else clearLocalAvatar(selfId);
      if (!this.#avatarEdited) this.selfAvatar = this.#savedAvatar;
    };

    if (typeof obj["self_avatar"] === "string") {
      const parsed = parseAvatarSpec(obj["self_avatar"]);
      if (parsed) adoptOwn(parsed);
    } else if ("self_avatar" in obj && obj["self_avatar"] === null) {
      // Every look saved here also went to the server, so none there means a reset, perhaps on
      // another device.
      adoptOwn(null);
    }

    const avatarsObj = asObj(obj["avatars"]);
    if (avatarsObj) {
      const nextRemotes: Record<string, AvatarProfile> = {};
      for (const [id, val] of Object.entries(avatarsObj)) {
        if (typeof val !== "string") continue;
        const parsed = parseAvatarSpec(val);
        if (!parsed) continue;
        if (selfId && id === selfId) {
          adoptOwn(parsed);
        } else {
          nextRemotes[id] = parsed;
        }
      }
      this.remoteAvatars = nextRemotes;
    }

    const updatesObj = asObj(obj["updates"]);
    if (updatesObj) {
      let changedRemotes = false;
      const nextRemotes = { ...this.remoteAvatars };
      for (const [id, val] of Object.entries(updatesObj)) {
        const parsed = typeof val === "string" ? parseAvatarSpec(val) : null;
        if (selfId && id === selfId) {
          // Review B-166: Server `+avatar/reset` broadcasts `updates[self] = null`.
          adoptOwn(parsed);
          continue;
        }
        if (parsed) {
          nextRemotes[id] = parsed;
        } else {
          delete nextRemotes[id];
        }
        changedRemotes = true;
      }
      if (changedRemotes) {
        this.remoteAvatars = nextRemotes;
      }
    }
  }

  #rebuildStationPack(packId: string): void {
    const raw = this.#rawPacks.get(packId)?.json;
    const built = raw
      ? parseNeighborhoodPack(raw, packId)
      : packId.includes("ooc")
        ? buildFallbackOocArea()
        : buildFallbackFreeport();

    for (const [k, v] of this.#rawPacks) {
      if (k.startsWith("cast.")) {
        mergeCastPackIntoNeighborhood(built, v.json);
      }
    }
    this.stationPack = built;
  }

  #rebuildShipTemplate(unitId: string): void {
    const norm = normalizeUnitId(unitId);
    const stem = norm.replace("tacsim.unit.", "");
    const raw = this.#rawPacks.get(stem)?.json ?? this.#rawPacks.get(norm)?.json;
    this.shipTemplate = raw ? parseShipUnitJson(raw, norm) : buildFallbackDray(norm);
  }
}
