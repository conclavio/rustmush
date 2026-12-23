// Doc 48 (`EX.1`–`EX.8`, `PL.1`–`PL.9`) Economy, 24-Week Price History, Open Jobs,
// Shipyards, Works, Bay & Parts Market helpers for the Web Corridor Port UI.

import type { QuestRefitHoldReadiness } from "../stores/quests.svelte";
import { buildStationCommand } from "./quartersAndRelay";
import {
  bestPostedAsk,
  BODIES,
  type BodyId,
  CLUSTERS,
  CONSTANTS,
  COOP,
  CORE_FITTING,
  CORE_INTEGRATION,
  CORES,
  CREW,
  type GoodId,
  goodRef,
  GOODS,
  HAULER,
  IMPORT_DUTY,
  inputQty,
  LEASES,
  lockerCrewDays,
  PORT_IDS,
  MARKET_PORT_IDS,
  type PortId,
  portRef,
  PICKETS,
  PORTS,
  postedBid,
  quickestSecs,
  RAIDERS,
  type RecipeId,
  RECIPES,
  RELAYS,
  RELIEF,
  type RouteId,
  ROUTES,
  routeSecs,
  SENSORS,
  SPACE_FITS,
  SPACE_MOUNTS,
  SURVEYS,
  TARIFF,
  TOOLS,
  TRANSIT_DUTY,
  TRAVELERS,
  type UnitId,
  UNITS,
  WEAPONS,
} from "./reference";
import {
  BEFORE_WORKS_FEE,
  bestPaying,
  BULK_MATERIALS_ONLY,
  COOP_DEFAULT_SHARE_PERMILLE,
  deliverableUnits,
  type MillBatch,
  millBatch,
  PERSONAL_SALE_CUT_PERMILLE,
  PERSONAL_SALE_LEVY_PERMILLE,
  formatOneClickSellCommand,
  formatVaultMoveCommand,
  goodCodeNamed,
  isLockerUnread,
  LOCKER_UNREAD,
  lastVenueIn,
  personalListingFeeMinor,
  priceFromBook,
  quotedBid,
  resolveCanonicalVenuePortId,
  resolveGoodReferencePriceMinor,
  sellableUnits,
  venueNamed,
  type GoodItemDef,
  type PricedUnits,
} from "./tradePlans";
import {
  AUTONOMY_BAY_ACCESS_RE,
  AUTONOMY_CAPTIVE_ROW_RE,
  AUTONOMY_NO_CAPTIVES_RE,
  AUTONOMY_NOTICE_RE,
  AUTONOMY_RELEASED_RE,
  AUTONOMY_RIG_CAB_RE,
  AUTONOMY_RIG_HOLD_RE,
  AUTONOMY_RIG_JAMMED_RE,
  AUTONOMY_RIG_LOAN_OFFER_RE,
  AUTONOMY_RIG_LOAN_RE,
  AUTONOMY_RIG_RELAYED_RE,
  AUTONOMY_SHIP_HOLD_RE,
  AUTONOMY_SHIP_STATUS_LINE_RE,
  BAY_ACTION_NOTICE_RE,
  BAY_ALL_QUOTE_RE,
  BAY_AT_RISK_RE,
  BAY_BALE_AFTER_RE,
  BAY_COMP_INDENT_RE,
  BAY_COMP_ROUNDS_RE,
  BAY_CONDITION_RE,
  BAY_ELSEWHERE_RE,
  BAY_FLOOR_QUOTE_RE,
  BAY_HELD_FOR_RE,
  BAY_HOLD_DRAW_RE,
  BAY_JOB_QUOTE_RE,
  BAY_MAG_SPLIT_RE,
  BAY_NO_RIGHT_RE,
  BAY_ORDER_ROW_RE,
  BAY_ORDER_TAKEN_RE,
  BAY_RIGHT_RE,
  BAY_SECTION_COMPACT_RE,
  BAY_SECTION_RE,
  BAY_STANDS_RE,
  BAY_STORE_PART_NONE_RE,
  BAY_STORE_PART_PRICE_RE,
  CAMPAIGN_FORCES_OPS_NOTICE_RE,
  cleanSingleLineToken,
  CONTACTS_TRAFFIC_NOTICE_RE,
  COOP_CASH_RE,
  COOP_CHARTER_RE,
  COOP_NO_ACCT_RE,
  COOP_SALES_RE,
  COOP_STMT_HEAD_RE,
  COOP_TERMS_RE,
  CORE_BUY_PREVIEW_RE,
  CORE_BUY_QUEUED_RE,
  CORE_DELIVERED_RE,
  CORE_FIT_PREVIEW_RE,
  CORE_FIT_QUEUED_RE,
  CORE_IN_HAND_RE,
  CORE_NO_OFFERS_RE,
  CORE_NOTHING_RE,
  CORE_OFFER_POSTED_RE,
  CORE_OFFER_ROW_RE,
  CORE_OFFER_WITHDRAWN_RE,
  CORE_SELL_QUOTE_RE,
  CORE_SELL_SUBMITTED_RE,
  CORE_SHOP_RE,
  CORE_SHOP_WIRE_RE,
  CORE_WORKING_RE,
  CREW_BOARD_CMD_RE,
  CREW_CONTRACT_HEAD_RE,
  CREW_EXTRACT_TAKEN_RE,
  CREW_EXTRACTED_RE,
  CREW_FIT_AGAIN_RE,
  CREW_FIT_CLEAR_RE,
  CREW_HEADER_RE,
  CREW_HIRE_CMD_RE,
  CREW_INCAP_RE,
  CREW_STATUS_RE,
  CREW_STRANDED_RE,
  CREW_TREAT_BEGUN_RE,
  CREW_WAGE_LINE_RE,
  DEBT_ROW_RE,
  DEPTH_HEAD_RE,
  DEPTH_LINE_RE,
  DEPTH_TAPE_RE,
  END_USER_DONE_RE,
  END_USER_LISTED_RE,
  END_USER_PREVIEW_RE,
  END_USER_REQUIRED_RE,
  END_USER_SUSPENDED_RE,
  END_USER_UNLISTED_RE,
  ESCORT_ROW_RE,
  FACILITY_HEAD_RE,
  FINE_ROW_RE,
  FLEET_ASSET_ASSIGNED_RE,
  FLEET_ASSET_ENC_RE,
  FLEET_ASSET_MORE_RE,
  FLEET_ASSET_ROW_RE,
  FLEET_ASSET_SHOW_HEAD_RE,
  FLEET_ASSET_STOLEN_RE,
  FLEET_CUSTODY_NOTICE_RE,
  FLEET_GRANT_MORE_RE,
  FLEET_VAULT_BACKING_RE,
  FLEET_VAULT_HOLDS_RE,
  FLEET_VAULT_ROW_RE,
  FLEET_VAULT_SHOW_HEAD_RE,
  HAUL_ROW_RE,
  INDUSTRY_QUOTE_RE,
  INV_CONT_RES_RE,
  INV_CONT_SHOW_RE,
  INV_LOT_DETAIL_RE,
  INV_LOT_LINEAGE_RE,
  INV_LOT_ROW_RE,
  INV_LOTS_CONT_RE,
  INV_LOTS_HEAD_RE,
  INV_LOTS_NOTICE_RE,
  INV_POOL_ROW_RE,
  INV_QUARANTINE_RE,
  INV_RES_HEAD_RE,
  INV_RES_ROW_RE,
  INV_SHOW_HEAD_RE,
  isPageTo,
  isUnitGrantJsonLine,
  isValidHullDbref,
  JOB_LINE_RE,
  JOB_TAKE_RE,
  MARKET_SHOW_SUPPLY_RE,
  type MarketHistorySource,
  matchBayReasonHead,
  MIND_CHARTER_ACCEPT_HOW_RE,
  MIND_CHARTER_OFFER_RE,
  MIND_DETAIL_RE,
  MIND_HOLD_MORE_RE,
  MIND_HOLD_OWNER_RE,
  MIND_HOLD_PAID_RE,
  MIND_HOLD_WAIT_RE,
  MIND_MARKET_NOTICE_RE,
  MIND_MORE_RE,
  MIND_QUOTE_EXPIRED_RE,
  MIND_RENEW_OFFER_RE,
  MIND_RESALE_ACCEPT_HOW_RE,
  MIND_RESALE_OFFER_RE,
  MIND_ROW_RE,
  MIND_SPLIT_RE,
  MIND_TERMS_LINE_RE,
  MIND_YOUR_ESCROW_RE,
  MIND_YOUR_QUOTE_RE,
  MINE_ASK_ROW_RE,
  MINE_BID_ROW_RE,
  MINE_COUNT_RE,
  NO_PASSAGE_RE,
  normalizeTvSlot,
  OP_BOND_ROW_RE,
  OP_DECLARED_RECEIPT_RE,
  OP_HEAD_ROW_RE,
  OP_LEGAL_TARGETS_ROW_RE,
  OP_NOTICE_ONLY_RE,
  OP_OBJECTIVE_ROW_RE,
  OP_PARTICIPANTS_ROW_RE,
  OP_RESOLVING_ROW_RE,
  OP_STAKES_ROW_RE,
  OP_STATE_ROW_RE,
  OPEN_QUOTE_ROW_RE,
  ORDER_LINE_RE,
  parseCreditsMinor,
  type ParsedClaimsPortfolio,
  type ParsedJourneyAndMindWorkshopDesk,
  type ParsedMiningClaim,
  type ParsedPriceHistory,
  PASSAGE_ROW_RE,
  PERSONAL_MARKET_NOTICE_RE,
  PRIVATE_ASK_LISTED_RE,
  PROP_ENVELOPE_ROW_RE,
  PROP_OLDER_HIDDEN_RE,
  resolveGroundSiteVenueKey,
  RETRIEVAL_ROW_RE,
  SAILING_HEADER_RE,
  SAILING_ORDER_ROW_RE,
  SAILING_RESUMED_RE,
  SALVAGE_BUY_FILED_RE,
  SALVAGE_BUY_PREVIEW_RE,
  SALVAGE_CLAIM_ROW_RE,
  SALVAGE_FORSALE_HEAD_RE,
  SALVAGE_FORSALE_ROW_RE,
  SALVAGE_INSPECTED_RE,
  SALVAGE_NO_CLAIMS_RE,
  SALVAGE_NONE_FORSALE_RE,
  SALVAGE_NOTICE_RE,
  SENSOR_CONTACT_ROW_RE,
  SHIP_MIND_ABOARD_RE,
  SHIP_MIND_ADMITTING_RE,
  SHIP_MIND_CLOSING_RE,
  SHIP_MIND_HOLDS_HER_RE,
  SHIP_MIND_NO_CORE_RE,
  SHIP_MIND_NONE_RE,
  SHIP_MIND_REFUSED_RE,
  SHIP_MIND_SEALED_RE,
  SHIP_MIND_UNFIT_RE,
  SHIP_MIND_UNSEALED_RE,
  STATION_BILLET_ROW_RE,
  STATION_DRIVING_RE,
  STATION_NOTICE_RE,
  SURVEY_ROW_RE,
  TREASURY_ACCOUNT_ROW_RE,
  TREASURY_APPROVAL_ROW_RE,
  TREASURY_CONTRACT_ROW_RE,
  TREASURY_CUT_RE,
  TREASURY_EMPTY_OR_NOTICE_RE,
  TREASURY_HOLD_ROW_RE,
  TREASURY_OBLIGATION_ROW_RE,
  WRECK_LEDGER_NOTICE_RE,
  WRECK_SITE_RE,
  WRECK_TRUNC_RE,
  YARD_COMMISSION_RE,
} from "./economyLines";

export * from "./economyLines";

export interface EconomyGoodOption {
  code: GoodId;
  label: string;
}

export type IndustryRecipeCategory =
  | "refining"
  | "munitions"
  | "parts"
  | "modules"
  | "light_yard"
  | "heavy_yard";

export interface IndustryRecipeOption {
  id: string;
  label: string;
  inputsSummary: string;
  outputSummary: string;
  category: IndustryRecipeCategory;
  workUnits: number;
  heavyYardOnly?: boolean;
}

/** Tonnes, from kilograms. */
const tonnes = (kg: number): number => kg / 1000;

/** What one hull takes in bulk goods, and its time in the yard. */
const yardBill = (hull: RecipeId): { alloysQty: number; partsQty: number; workUnits: number } => ({
  alloysQty: inputQty(hull, "structural_alloys"),
  partsQty: inputQty(hull, "industrial_parts"),
  workUnits: RECIPES[hull].work_units,
});

/** The part that a recipe makes: its catalog row, and what a dockmaster posts for one. Both ports post the same. */
function partMade(recipeId: RecipeId): { partId: GoodId; massKg: number; volumeL: number; referenceMinor: number; buybackMinor: number; outputQty: number; workUnits: number } {
  const { output, output_qty, work_units } = RECIPES[recipeId];
  const partId = output as GoodId;
  const good = GOODS[partId];
  return {
    partId,
    massKg: good.mass_kg,
    volumeL: good.volume_l,
    referenceMinor: good.reference_minor,
    buybackMinor: postedBid("ceres", partId)?.price_minor ?? 0,
    outputQty: output_qty,
    workUnits: work_units,
  };
}

/** A port's bid for each kind of part takes this many, then one more an IC day. */
const PART_BUYBACK_CAP = postedBid("ceres", "tacsim.part.weapon.cannon_105")!.cap;

export const HISTORY_GOODS: readonly EconomyGoodOption[] = [
  { code: "volatiles", label: "Volatiles & Ice" },
  { code: "metals", label: "Refined Metals" },
  { code: "structural_alloys", label: "Structural Alloys" },
  { code: "industrial_parts", label: "Industrial Parts" },
  { code: "carbon_feedstock", label: "Carbon Feedstock" },
  { code: "instrument_boards", label: "Instrument Boards" },
  { code: "propellant", label: "Reaction Mass" },
  { code: "provisions", label: "Crew Provisions" },
  { code: "metal_ore", label: "Metal Ore" },
  { code: "ice_ore", label: "Ice Ore" },
  { code: "carbon_ore", label: "Carbon Ore" },
  { code: "strategic_ore", label: "Strategic Ore" },
  { code: "ammo_ap_30", label: "30 mm AP" },
  { code: "ammo_he_105", label: "105 mm HE" },
  { code: "ammo_ball_762", label: "7.62 mm Ball" },
  { code: "ammo_missile", label: "AT Missiles" },
  { code: "pd_box", label: "PD Boxes" },
  { code: "spinal_round", label: "Spinal Rounds" },
  { code: "torpedo", label: "Space Torpedoes" },
];

export const JOB_BOARD_FILTERS: readonly { id: string; label: string; cmd: string }[] = [
  { id: "all", label: "All Port Jobs", cmd: "+market/jobs" },
  { id: "haul", label: "Haulage", cmd: "+market/jobs haul" },
  { id: "escort", label: "Armed Escort", cmd: "+market/jobs escort" },
  { id: "survey", label: "Survey", cmd: "+market/jobs survey" },
  { id: "retrieval", label: "Salvage Retrieval", cmd: "+market/jobs retrieval" },
  { id: "passage", label: "Passenger", cmd: "+market/jobs passage" },
  { id: "crew", label: "Crew Hiring", cmd: "+market/jobs crew" },
];

/** One recipe as the desks show it. A works recipe says what it makes, and a hull recipe says where it is built. */
function recipeOption(id: RecipeId): IndustryRecipeOption {
  const { label, shop, inputs, output, output_qty, work_units } = RECIPES[id];
  const made = goodRef(output);
  const works = shop === "works";
  const category: IndustryRecipeCategory = !works
    ? shop === "heavy_yard" ? "heavy_yard" : "light_yard"
    : output.startsWith("tacsim.part.core.")
      ? "modules"
      : made?.class === "part"
        ? "parts"
        : made?.rounds_per_unit
          ? "munitions"
          : "refining";
  return {
    id,
    label,
    inputsSummary: inputs.map((input) => `${input.qty} ${input.good}`).join(" + "),
    outputSummary: !works
      ? shop === "heavy_yard" ? "Stickney Heavy Yard" : "Ceres & Stickney Yards"
      : made?.class === "part"
        ? `${output_qty} \u00d7 ${label}`
        : `${output_qty} ${output}`,
    category,
    workUnits: work_units,
    ...(shop === "heavy_yard" && { heavyYardOnly: true }),
  };
}

const recipesOf = (...shops: string[]): IndustryRecipeOption[] =>
  shops.flatMap((shop) => (Object.keys(RECIPES) as RecipeId[]).filter((id) => RECIPES[id].shop === shop).map(recipeOption));

/** Every works recipe. */
export const WORKS_RECIPES: readonly IndustryRecipeOption[] = recipesOf("works");

/** Wave NV: Every hull recipe, the light yards' first. */
export const YARD_RECIPES: readonly IndustryRecipeOption[] = recipesOf("yard", "heavy_yard");

/**
 * The chassis the simulator lobby's `SIM UNIT` takes (48e L8, clients:G8): unit
 * type ids under `crates/tacsim/content/units/`, the same list Unity offers
 * (`TacSimMissionOverlays.cs`). `scout`, `missile_carrier` and `heavy_mech`
 * name no unit and the lobby refused them.
 */
export const SIM_UNIT_CHASSIS: ReadonlyArray<{ id: string; label: string }> = [
  { id: "line_tank", label: "Line Tank" },
  { id: "line_tank_laser", label: "Laser Tank" },
  { id: "heavy_mk1", label: "Heavy Mk1" },
  { id: "biped_mk1", label: "Biped Mk1" },
  { id: "biped_mk2", label: "Biped Mk2" },
  { id: "scout_mk1", label: "Scout Mk1" },
];

/**
 * A job line on the id the player typed (48e L8, clients:G6): `verb id` or
 * `verb id go`. With no id there is no line: the old placeholder `1` named no
 * job, so the server only answered with its usage line.
 */
export function formatJobCommand(verb: string, jobId: string, go: boolean): string | null {
  const id = jobId.trim();
  if (!/^\S+$/.test(id)) return null;
  return go ? `${verb} ${id} go` : `${verb} ${id}`;
}

export function formatMarketHistoryCommand(goodCode: string, venueId?: string | null): string {
  const clean = goodCode.trim().replace(/^tacsim:/i, "") || "volatiles";
  const ven = (venueId ?? "").trim().toLowerCase().replace(/[^a-z0-9_-]/g, "");
  return ven ? `+market/history tacsim:${clean} market=${ven}` : `+market/history tacsim:${clean}`;
}

export function formatMarketDepthCommand(goodCode: string, venueId?: string | null): string {
  const clean = goodCode.trim().replace(/^tacsim:/i, "") || "volatiles";
  const ven = (venueId ?? "").trim().toLowerCase().replace(/[^a-z0-9_-]/g, "");
  return ven ? `+market/depth tacsim:${clean} market=${ven}` : `+market/depth tacsim:${clean}`;
}

/**
 * Wave NY: Formats `+market/jobs [kind] [market=<venue>]` matching `crates/mush-market/src/services.rs:119-136`.
 */
export function formatMarketJobsCommand(kind?: string | null, venueId?: string | null): string {
  const k = (kind ?? "").trim().toLowerCase();
  const validKind =
    k === "haul" || k === "escort" || k === "survey" || k === "retrieval" || k === "passage" || k === "crew"
      ? k
      : "";
  const ven = (venueId ?? "").trim().toLowerCase().replace(/[^a-z0-9_-]/g, "");
  const parts = ["+market/jobs"];
  if (validKind) parts.push(validKind);
  if (ven) parts.push(`market=${ven}`);
  return parts.join(" ");
}

/**
 * Wave NY: Formats `+market/quote <listing>[=<qty>] [remote]` matching `crates/mush-market/src/commands.rs:709-742`.
 */
export function formatMarketQuoteCommand(
  listingId: number,
  quantity?: number | null,
  remote = false,
): string | null {
  if (!Number.isFinite(listingId) || Math.trunc(listingId) <= 0) return null;
  const id = Math.trunc(listingId);
  const qty =
    typeof quantity === "number" && Number.isFinite(quantity) && Math.trunc(quantity) > 0
      ? Math.trunc(quantity)
      : null;
  const head = qty !== null ? `+market/quote ${id}=${qty}` : `+market/quote ${id}`;
  return remote ? `${head} remote` : head;
}

// ── Wave NL: Public Market Depth Order-Book Ladder (`+market/depth`) ────────

export interface ParsedMarketDepthLevel {
  priceText: string;
  priceMinor: number;
  quantity: number;
  cumulativeQty: number;
  sharePct: number;
}

export interface ParsedMarketDepthBook {
  hasData: boolean;
  goodCode: string;
  venue: string;
  lastTradeText: string;
  bandLoText: string;
  bandHiText: string;
  windowDays: number;
  volumeText: string;
  emptyDepth: boolean;
  totalDepthQty: number;
  weightedAvgMinor: number;
  levels: ParsedMarketDepthLevel[];
}
const DEPTH_BUCKET_RE = /([^\s×x]+)[×x](\d+)/g;

function parseDepthPriceMinor(text: string): number {
  const cleaned = text.replace(/,/g, "");
  const m = /(\d+(?:\.\d+)?)/.exec(cleaned);
  if (!m || !m[1]) return 0;
  const v = Number.parseFloat(m[1]);
  return Number.isFinite(v) && v > 0 ? Math.round(v * 100) : 0;
}

/**
 * Wave NL: Parses `+market/depth` output (`<ns>:<code> in <venue>`, trade tape, and depth ladder).
 */
export function parseMarketDepthLines(rawLines: readonly string[]): ParsedMarketDepthBook {
  let book: ParsedMarketDepthBook = {
    hasData: false,
    goodCode: "",
    venue: "",
    lastTradeText: "—",
    bandLoText: "—",
    bandHiText: "—",
    windowDays: 7,
    volumeText: "0.00cr",
    emptyDepth: false,
    totalDepthQty: 0,
    weightedAvgMinor: 0,
    levels: [],
  };

  for (const rawBlock of rawLines) {
    for (const rawLine of rawBlock.replace(/\r\n/g, "\n").split("\n")) {
      const line = rawLine.trim();
      if (!line) continue;

      const hm = DEPTH_HEAD_RE.exec(line);
      if (hm && hm[2] && hm[3]) {
        book = {
          hasData: true,
          goodCode: hm[2].trim().toLowerCase(),
          venue: hm[3].trim().toLowerCase(),
          lastTradeText: "—",
          bandLoText: "—",
          bandHiText: "—",
          windowDays: 7,
          volumeText: "0.00cr",
          emptyDepth: false,
          totalDepthQty: 0,
          weightedAvgMinor: 0,
          levels: [],
        };
        continue;
      }

      if (!book.hasData) continue;

      const tm = DEPTH_TAPE_RE.exec(line);
      if (tm && tm[1] && tm[2] && tm[3] && tm[4] && tm[5]) {
        book.lastTradeText = tm[1].trim();
        book.bandLoText = tm[2].trim();
        book.bandHiText = tm[3].trim();
        const wDays = Number.parseInt(tm[4], 10);
        book.windowDays = Number.isFinite(wDays) && wDays > 0 ? wDays : 7;
        book.volumeText = tm[5].trim();
        continue;
      }

      const dm = DEPTH_LINE_RE.exec(line);
      if (dm && dm[1]) {
        const rest = dm[1].trim();
        book.levels = [];
        book.totalDepthQty = 0;
        book.weightedAvgMinor = 0;
        if (rest === "—" || rest === "-" || rest.toLowerCase() === "none") {
          book.emptyDepth = true;
          continue;
        }
        book.emptyDepth = false;
        DEPTH_BUCKET_RE.lastIndex = 0;
        let bm: RegExpExecArray | null;
        let maxQty = 0;
        let cumQty = 0;
        let weightedSum = 0;
        while ((bm = DEPTH_BUCKET_RE.exec(rest)) !== null) {
          const priceText = (bm[1] ?? "").trim();
          const qty = Number.parseInt(bm[2] ?? "0", 10) || 0;
          if (!priceText || qty <= 0) continue;
          const priceMinor = parseDepthPriceMinor(priceText);
          cumQty += qty;
          if (qty > maxQty) maxQty = qty;
          if (priceMinor > 0) weightedSum += priceMinor * qty;
          book.levels.push({
            priceText,
            priceMinor,
            quantity: qty,
            cumulativeQty: cumQty,
            sharePct: 100,
          });
        }
        book.totalDepthQty = cumQty;
        book.weightedAvgMinor = cumQty > 0 ? Math.round(weightedSum / cumQty) : 0;
        for (const lv of book.levels) {
          lv.sharePct = maxQty > 0 ? Math.max(8, Math.round((lv.quantity * 100) / maxQty)) : 100;
        }
        if (book.levels.length === 0) {
          book.emptyDepth = true;
        }
      }
    }
  }

  return book;
}

export interface HaulPostOptions {
  /** Declared cargo value in whole credits (`value=<cr>`), driving the 25% hauler bond. */
  valueCredits?: number | null;
  /** Organization token (`as=<org>`) posting from an org port vault and org treasury. */
  asOrg?: string | null;
  /** Destination recipient organization vault (`into=<org>`), valid only alongside `as=<org>`. */
  intoOrg?: string | null;
}

/**
 * An option's value as the one word that the server reads: `""` when the box is empty, and null when
 * it holds more than one. A command is never sent without an option that the player filled in.
 */
export function optionWord(raw: string | null | undefined): string | null {
  const clean = (raw ?? "").trim();
  return /\s/.test(clean) ? null : clean;
}

/** Why no command can be built from `boxes` (label, value, what to type), or null when one can. */
export function optionWordProblem(...boxes: readonly (readonly [string, string, string])[]): string | null {
  const bad = boxes.find(([, value]) => optionWord(value) === null);
  return bad ? `${bad[0]} takes one word: ${bad[2]}.` : null;
}

export const ORG_WORD_HINT = "the organization's alias or its #id";
export const PLAYER_WORD_HINT = "the player's name or their #id";
export const VENUE_WORD_HINT = "the port's id, such as stickney";

/** Computes the 25% hauler bond (in minor centicredits) for a declared whole-credit haul value. */
export function computeDeclaredHaulBondMinor(valueCredits: number): number {
  if (!Number.isFinite(valueCredits) || valueCredits <= 0) return 0;
  return Math.round(Math.trunc(valueCredits) * 100 * 0.25);
}

export function formatHaulPostCommand(
  qty: number,
  goodCode: string,
  destPort: string,
  feeCredits: number,
  commit = true,
  options?: HaulPostOptions,
): string | null {
  const q = Math.max(1, Math.trunc(qty));
  const g = goodCode.trim() || "volatiles";
  const p = destPort.trim() || "stickney";
  const f = Math.max(1, Math.trunc(feeCredits));
  let cmd = `+haul/post ${q} ${g} to=${p} fee=${f}`;
  const declared =
    typeof options?.valueCredits === "number" && Number.isFinite(options.valueCredits)
      ? Math.trunc(options.valueCredits)
      : 0;
  if (declared > 0) {
    cmd += ` value=${declared}`;
  }
  const asOrg = optionWord(options?.asOrg);
  if (asOrg === null) return null;
  if (asOrg) {
    cmd += ` as=${asOrg}`;
    const intoOrg = optionWord(options?.intoOrg);
    if (intoOrg === null) return null;
    if (intoOrg) {
      cmd += ` into=${intoOrg}`;
    }
  }
  return commit ? `${cmd} go` : cmd;
}

/** Wave OD: Formats `+haul/accept #<job> [as=<org>] [go]`. */
export function formatHaulAcceptCommand(
  jobId: string | number | null | undefined,
  commit = true,
  asOrg?: string | null,
): string | null {
  const digits = String(jobId ?? "").trim().replace(/^#/, "");
  if (!/^\d+$/.test(digits) || Number(digits) <= 0) return null;
  const org = optionWord(asOrg);
  if (org === null) return null;
  const tail = org ? ` as=${org}` : "";
  return commit ? `+haul/accept #${digits}${tail} go` : `+haul/accept #${digits}${tail}`;
}

export const SURVEY_OFFERS: readonly { id: string; label: string }[] = SURVEYS.map((survey) => ({
  id: survey.id,
  label: `${survey.site_name} · Block ${String.fromCharCode(65 + survey.block)} (${survey.id})`,
}));

export function formatSurveyAcceptCommand(surveyId: string, commit = true): string {
  const clean = surveyId.trim() || SURVEY_OFFERS[0]!.id;
  return commit ? `+survey/accept ${clean} go` : `+survey/accept ${clean}`;
}

/** Wave OD: The mining sites, each with a field pad, which `+escort/post <hull> field=<site>` accepts. */
export const ESCORT_FIELD_SITES: readonly { id: string; label: string }[] = PORT_IDS.filter((id) => PORTS[id].site).map(
  (id) => ({ id, label: `${PORTS[id].name} (${id})` }),
);

export type EscortPostMode = "passage" | "haul" | "field";

export interface EscortPostDraft {
  mode: EscortPostMode;
  hullDbref?: string | null;
  destPort?: string | null;
  fieldSite?: string | null;
  haulJobId?: string | number | null;
  feeCredits: number;
  asOrg?: string | null;
  commit?: boolean;
}

/**
 * `+escort/post` takes the hull as one word, its dbref (`#123`): never a name
 * or `ship` (48e L8, clients:G4; `tacsim::services::escort::hull_word`).
 * Returns `null` when `hullDbref` is not a dbref, so the caller disables the
 * button rather than send a line the server can only refuse.
 */
export function formatEscortPostCommand(
  hullDbref: string | null | undefined,
  destPort: string,
  feeCredits: number,
  commit = true,
  asOrg?: string | null,
): string | null {
  return formatEscortPostByModeCommand({
    mode: "passage",
    hullDbref,
    destPort,
    feeCredits,
    asOrg,
    commit,
  });
}

/**
 * Wave OD: Formats all 3 server-verified `+escort/post` modes:
 * - `passage`: `+escort/post #<hull> to=<port> fee=<cr> [as=<org>] [go]`
 * - `field`:   `+escort/post #<hull> field=<site> fee=<cr> [as=<org>] [go]`
 * - `haul`:    `+escort/post haul=#<job> fee=<cr> [as=<org>] [go]`
 */
export function formatEscortPostByModeCommand(draft: EscortPostDraft): string | null {
  const f = Math.trunc(draft.feeCredits);
  if (!Number.isFinite(f) || f <= 0) return null;
  const org = optionWord(draft.asOrg);
  if (org === null) return null;
  const orgTok = org ? ` as=${org}` : "";
  const goTok = draft.commit !== false ? " go" : "";

  if (draft.mode === "haul") {
    const digits = String(draft.haulJobId ?? "").trim().replace(/^#/, "");
    if (!/^\d+$/.test(digits) || Number(digits) <= 0) return null;
    return `+escort/post haul=#${digits} fee=${f}${orgTok}${goTok}`;
  }

  const h = (draft.hullDbref ?? "").trim();
  if (!isValidHullDbref(h)) return null;

  if (draft.mode === "field") {
    const site = optionWord(draft.fieldSite)?.toLowerCase();
    if (!site) return null;
    return `+escort/post ${h} field=${site} fee=${f}${orgTok}${goTok}`;
  }

  const p = (draft.destPort ?? "").trim() || "stickney";
  return `+escort/post ${h} to=${p} fee=${f}${orgTok}${goTok}`;
}

/** Wave OD: Formats `+escort/accept #<job> with=#<hull> [as=<org>] [go]`. */
export function formatEscortAcceptCommand(
  jobId: string | number | null | undefined,
  hullDbref: string | null | undefined,
  commit = true,
  asOrg?: string | null,
): string | null {
  const digits = String(jobId ?? "").trim().replace(/^#/, "");
  if (!/^\d+$/.test(digits) || Number(digits) <= 0) return null;
  const h = (hullDbref ?? "").trim();
  if (!isValidHullDbref(h)) return null;
  const org = optionWord(asOrg);
  if (org === null) return null;
  const orgTok = org ? ` as=${org}` : "";
  return commit
    ? `+escort/accept #${digits} with=${h}${orgTok} go`
    : `+escort/accept #${digits} with=${h}${orgTok}`;
}

// ---- Wave B (P0): Interactive Jobs, Industry, Debts & Graphical Chart Parsers ----

export interface ParsedJobBoardCard {
  id: string;
  kind: string;
  subject: string;
  payText: string;
  bondText: string | null;
  termText: string;
  poster: string;
  takeCommand: string;
  primaryLabel: string;
  primaryCommand: string;
  previewCommand: string | null;
}

export interface IndustryOrderShortfall {
  goodSlug: string;
  requiredQty: number;
}

export interface ParsedIndustryOrderCard {
  orderId: string;
  facility: "works" | "yard";
  recipe: string;
  quantity: number;
  stateText: string;
  phase: "needs_bill" | "queued" | "running" | "ready" | "closed";
  progressDone: number | null;
  progressTotal: number | null;
  buyCommand: string;
  collectCommand: string;
  cancelCommand: string;
  shortfalls: IndustryOrderShortfall[];
}

export interface ParsedIndustryQuoteBillItem {
  goodSlug: string;
  requiredQty: number;
  isPart: boolean;
}

export interface ParsedIndustryQuote {
  recipe: string;
  quantity: number;
  facility: "works" | "yard";
  billText: string;
  billItems: ParsedIndustryQuoteBillItem[];
  icDaysText: string;
  workUnits: number;
  feeText: string;
  bookingFeeText: string;
}

export interface ParsedCommissionedHull {
  orderId: string;
  mark: string;
}

export interface ParsedPrivateAskNotice {
  orderId: string;
  seller: string;
  quantity: number;
  goodSlug: string;
  priceText: string;
}

export interface ParsedIndustryBoard {
  facilityKind: "works" | "yard";
  slotsSummary: string | null;
  orders: ParsedIndustryOrderCard[];
  latestQuote: ParsedIndustryQuote | null;
  commissionedHull: ParsedCommissionedHull | null;
  privateAskNotice: ParsedPrivateAskNotice | null;
}

export interface ParsedDebtCard {
  id: string;
  amountText: string;
  creditor: string;
  state: "due" | "delinquent";
  payCommand: string;
}

export interface ParsedDebtLedger {
  settledEmpty: boolean;
  debts: ParsedDebtCard[];
}

export interface PriceChartSeriesPoint {
  x: number;
  y: number;
  value: number;
  when: string;
  text: string;
}

export interface PriceChartGeometry {
  width: number;
  height: number;
  minVal: number;
  maxVal: number;
  askPolyline: string;
  bidPolyline: string;
  askPoints: PriceChartSeriesPoint[];
  bidPoints: PriceChartSeriesPoint[];
  oldestLabel: string;
  newestLabel: string;
}
/** Whether a job's command binds the player: it commits, or it hires. The others only ask or board. */
export const bindsPlayer = (command: string): boolean => /\sgo$|^\+sortie\/hire\s/i.test(command);

/**
 * Review B-14: Substitutes the server's `<hull>` placeholder (`+escort/accept N with=<hull>`,
 * `crates/tacsim/src/services/escort.rs:1619`) with the player's actual hull ref and refuses
 * any command that still contains literal `<` or `>` placeholders.
 */
const VALID_HULL_DBREF_RE = /^#\d+$/;

export function resolveJobCommandWithHull(
  rawCmd: string | null | undefined,
  activeHullRef: string | null | undefined,
): string | null {
  const cmd = (rawCmd ?? "").trim();
  if (!cmd) return null;
  let resolved = cmd;
  if (/<hull>/i.test(resolved)) {
    const hull = (activeHullRef ?? "").trim();
    // Review B-158: Server escort accept (`crates/tacsim/src/services/escort.rs:1221-1227`)
    // strictly parses `#<u32>` dbrefs; never substitute a hull name or placeholder.
    if (!VALID_HULL_DBREF_RE.test(hull)) return null;
    resolved = resolved.replace(/<hull>/gi, hull);
  }
  if (/[<>]/.test(resolved)) return null;
  return resolved;
}

function resolveJobActionButtons(
  kind: string,
  takeCmd: string,
): { primaryLabel: string; primaryCommand: string; previewCommand: string | null } {
  const trimmed = takeCmd.trim();
  const low = trimmed.toLowerCase();
  const needsGo =
    (low.startsWith("+haul/accept ") ||
      low.startsWith("+escort/accept ") ||
      low.startsWith("+survey/accept ") ||
      low.startsWith("+salvage/accept ")) &&
    !/\s+go$/i.test(trimmed);

  if (isPageTo(trimmed)) {
    return { primaryLabel: "Page", primaryCommand: `${trimmed}=`, previewCommand: null };
  }
  const primaryCommand = needsGo ? `${trimmed} go` : trimmed;
  const previewCommand = needsGo ? trimmed : null;
  if (low.startsWith("+haul/accept")) {
    return { primaryLabel: "Accept Haul", primaryCommand, previewCommand };
  }
  if (low.startsWith("+escort/accept")) {
    return { primaryLabel: "Accept Escort", primaryCommand, previewCommand };
  }
  if (low.startsWith("+survey/accept")) {
    return { primaryLabel: "Accept Survey", primaryCommand, previewCommand };
  }
  if (low.startsWith("+salvage/accept")) {
    return { primaryLabel: "Accept Retrieval", primaryCommand, previewCommand };
  }
  if (low.startsWith("+passage/offer")) {
    return { primaryLabel: "Ask for Quote", primaryCommand, previewCommand: null };
  }
  if (low.startsWith("+sortie/hire")) {
    return { primaryLabel: "Hire Crew", primaryCommand, previewCommand: null };
  }
  if (low.startsWith("+sortie/board")) {
    return { primaryLabel: "Board Crew", primaryCommand, previewCommand: null };
  }
  return {
    primaryLabel: `Accept ${kind}`,
    primaryCommand,
    previewCommand,
  };
}

/**
 * Parses live `+market/jobs` and `+sortie/crew` output into interactive Job Board cards
 * with 1-click Accept / Hire / Offer actions (Wave B, P0).
 */
export function parseJobBoardLines(lines: readonly string[]): ParsedJobBoardCard[] {
  const out: ParsedJobBoardCard[] = [];
  const seenCommands = new Set<string>();
  let pendingJob: { kind: string; subject: string; payText: string; bondText: string | null } | null =
    null;
  let pendingCrew: { name: string; npcId: string; desc: string } | null = null;

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      const jobMatch = JOB_LINE_RE.exec(line);
      if (jobMatch && jobMatch[1] && jobMatch[2] && jobMatch[3]) {
        pendingJob = {
          kind: jobMatch[1].trim(),
          subject: jobMatch[2].trim(),
          payText: jobMatch[3].trim(),
          bondText: jobMatch[4]?.trim() || null,
        };
        pendingCrew = null;
        continue;
      }

      const takeMatch = JOB_TAKE_RE.exec(line);
      if (takeMatch && takeMatch[1] && takeMatch[2] && takeMatch[3] && pendingJob) {
        const takeCommand = takeMatch[3].trim();
        if (!seenCommands.has(takeCommand)) {
          seenCommands.add(takeCommand);
          const { primaryLabel, primaryCommand, previewCommand } = resolveJobActionButtons(
            pendingJob.kind,
            takeCommand,
          );
          const idTok = isPageTo(takeCommand) ? takeCommand : takeCommand.split(/\s+/)[1] ?? String(out.length + 1);
          out.push({
            id: `${pendingJob.kind.toLowerCase()}-${idTok}`,
            kind: pendingJob.kind,
            subject: pendingJob.subject,
            payText: pendingJob.payText,
            bondText: pendingJob.bondText,
            termText: takeMatch[1].trim(),
            poster: takeMatch[2].trim(),
            takeCommand,
            primaryLabel,
            primaryCommand,
            previewCommand,
          });
        }
        pendingJob = null;
        continue;
      }

      const crewHdr = CREW_HEADER_RE.exec(line);
      if (crewHdr && crewHdr[1] && crewHdr[2] && crewHdr[3]) {
        pendingCrew = {
          name: crewHdr[1].trim(),
          npcId: `#${crewHdr[2]}`,
          desc: crewHdr[3].trim(),
        };
        pendingJob = null;
        continue;
      }

      const crewHire = CREW_HIRE_CMD_RE.exec(line) ?? CREW_BOARD_CMD_RE.exec(line);
      if (crewHire && crewHire[1]) {
        const takeCommand = crewHire[1].trim();
        if (!seenCommands.has(takeCommand)) {
          seenCommands.add(takeCommand);
          const isBoard = takeCommand.toLowerCase().startsWith("+sortie/board");
          out.push({
            id: `crew-${pendingCrew?.npcId ?? out.length + 1}`,
            kind: "Crew",
            subject: pendingCrew ? `${pendingCrew.name} — ${pendingCrew.desc}` : takeCommand,
            payText: isBoard ? "Contract active" : "Daily wage",
            bondText: null,
            termText: isBoard ? "Ready to board" : "Port hiring terms",
            poster: pendingCrew?.name ?? "Port Roster",
            takeCommand,
            primaryLabel: isBoard ? "Board Crew" : "Hire Crew",
            primaryCommand: takeCommand,
            previewCommand: null,
          });
        }
        pendingCrew = null;
      }
    }
  }
  return out;
}

// ── Wave MG: Jobs Route Synergy, Profit-per-Tonne Yield & Hold Fit ───────────

export interface JobCardEconomics {
  payMajor: number;
  bondMinor: number;
  bondRoiPct: number;
  haulTonnes: number;
  payPerTonneCr: number;
  destinationPortId: string | null;
  destinationPortLabel: string | null;
  isRouteSynergy: boolean;
  synergyReason: string | null;
  hasHoldCheck: boolean;
  fitsHold: boolean;
  holdDeficitTonnes: number;
  holdFitText: string | null;
  hasBondCheck: boolean;
  affordsBond: boolean;
  bondDeficitMinor: number;
  bondFitText: string | null;
  missingHull: boolean;
  isTakeable: boolean;
}

export interface RankedJobBoardCard {
  card: ParsedJobBoardCard;
  economics: JobCardEconomics;
  originalIndex: number;
}

export interface JobBoardRankingResult {
  cards: RankedJobBoardCard[];
  takeableCount: number;
  synergyCount: number;
  synergyPayTotalCr: number;
  synergyPortLabel: string | null;
  synergySummary: string | null;
}

const JOB_PAY_NUMBER_RE = /([\d,]+(?:\.\d+)?)/;
// Review B-66: Real server haul subject (`crates/tacsim/src/services/haul.rs:1611-1615`):
// `carry {qty} {label} to {venue_name}[ (duty ...)][ [OP]]`
const HAUL_CARRY_SUBJECT_RE = /\bcarry\s+(\d+)\s+(.+?)\s+to\s+([^([]+)/i;
const HAUL_TONNES_EXPLICIT_RE = /\b(\d+)\s*(?:t\b|tonnes?\b)/i;
const HAUL_TONNES_LEADING_RE = /^\s*(\d+)\s+[a-z]/i;

/**
 * Review B-66, B-176: the goods by id, by label, and by the label without its packing ("yard fittings" of "yard fittings,
 * crated"). It sizes a haul (`carry {qty} {label} to {port}`) while the server's own table is not there.
 */
const GOOD_BY_NAME: ReadonlyMap<string, (typeof GOODS)[GoodId]> = new Map(
  Object.entries(GOODS).flatMap(([id, good]) => {
    const label = good.label.toLowerCase();
    return [
      [label.replace(/,.*$/, ""), good],
      [label, good],
      [id, good],
    ] as const;
  }),
);

type JobBoardGoodMassRef = {
  id?: string;
  label?: string;
  massKgPerUnit?: number;
  massKg?: number;
  volumeLPerUnit?: number;
  volumeL?: number;
  stowage?: string;
};

function extractGoodMassKg(def: JobBoardGoodMassRef | undefined): number {
  if (!def) return 0;
  const val =
    typeof def.massKgPerUnit === "number" && Number.isFinite(def.massKgPerUnit) && def.massKgPerUnit > 0
      ? def.massKgPerUnit
      : typeof def.massKg === "number" && Number.isFinite(def.massKg) && def.massKg > 0
        ? def.massKg
        : 0;
  return val;
}

function extractGoodVolumeL(def: JobBoardGoodMassRef | undefined): number {
  if (!def) return 0;
  return typeof def.volumeLPerUnit === "number" && Number.isFinite(def.volumeLPerUnit) && def.volumeLPerUnit > 0
    ? def.volumeLPerUnit
    : typeof def.volumeL === "number" && Number.isFinite(def.volumeL) && def.volumeL > 0
      ? def.volumeL
      : 0;
}

/** A good's size and stowage. The mass and the volume are 0 when neither the goods feed nor the table has the good. */
function resolveHaulGoodSpec(
  rawGoodText: string,
  goodsById?: ReadonlyMap<string, JobBoardGoodMassRef>,
): { massKg: number; volumeL: number; stowage: string } {
  const clean = rawGoodText.trim().toLowerCase().replace(/^tacsim:/, "");
  if (!clean) return { massKg: 0, volumeL: 0, stowage: "stow.bulk" };
  const slugGuess = clean.replace(/,.*$/, "").replace(/[\s-]+/g, "_");
  let matchedDef: JobBoardGoodMassRef | undefined;
  if (goodsById) {
    matchedDef = goodsById.get(clean) ?? goodsById.get(slugGuess);
    if (!matchedDef) {
      for (const def of goodsById.values()) {
        const lbl = (def.label ?? "").trim().toLowerCase();
        const id = (def.id ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
        if (lbl === clean || id === clean || id === slugGuess) {
          matchedDef = def;
          break;
        }
      }
    }
  }
  const shipped = GOOD_BY_NAME.get(clean) ?? GOOD_BY_NAME.get(slugGuess);
  const massKg = extractGoodMassKg(matchedDef) || (shipped?.mass_kg ?? 0);
  const volumeL = extractGoodVolumeL(matchedDef) || (shipped?.volume_l ?? 0);
  const stowage = matchedDef?.stowage?.trim().toLowerCase() || shipped?.stowage || "stow.bulk";
  return { massKg, volumeL, stowage };
}

function formatTonnesCompact(tonnes: number): string {
  if (!Number.isFinite(tonnes) || tonnes <= 0) return "0";
  if (tonnes < 1) {
    const fixed = tonnes.toFixed(2).replace(/0+$/, "").replace(/\.$/, "");
    return fixed || "0.01";
  }
  const rounded = Math.round(tonnes * 10) / 10;
  return Number.isInteger(rounded) ? String(rounded) : rounded.toFixed(1);
}

function hullClassRejectsOreStowage(hullClass?: string | null, hullUnit?: string | null): boolean {
  const cls = (hullClass ?? "").trim().toLowerCase();
  const unit = (hullUnit ?? "").trim().toLowerCase();
  if (!cls && !unit) return false;
  if (cls.includes("dray-p") || cls.includes("prospector") || cls.includes("lifter") || unit.includes("dray_p") || unit.includes("lifter")) {
    return false;
  }
  // Standard Dray, Corvette, Halcyon, and Raider holds accept only `stow.bulk` (`units/*.json`).
  return true;
}

/**
 * Review B-66: Canonical venue table built directly from shipped server ports and sites
 * (`crates/tacsim/content/lane/ceres_phobos.json`).
 */
export function normalizeJobPortToken(raw: string | null | undefined): { id: string; label: string } | null {
  const venue = venueNamed(raw);
  return venue ? { id: venue.id, label: venue.label } : null;
}

/**
 * Wave MG: Evaluates job contract unit yield (`cr/t`), route synergy against the captain's
 * planned route or stowed cargo destination, and ship hold capacity fit, ranking route-synergy
 * contracts first and summarizing stackable payout.
 */
export function evaluateAndRankJobBoardCards(params: {
  cards: readonly ParsedJobBoardCard[];
  selectedDestPort?: string | null;
  bestCargoDestPort?: string | null;
  freeHoldTonnes?: number | null;
  freeHoldKg?: number | null;
  freeHoldL?: number | null;
  freeTankKg?: number | null;
  freeStoresDays?: number | null;
  hasHoldCapacity?: boolean;
  hullClass?: string | null;
  hullUnit?: string | null;
  activeHullRef?: string | null;
  availCreditsMinor?: number | null;
  hasKnownBalance?: boolean;
  goodsById?: ReadonlyMap<string, JobBoardGoodMassRef>;
}): JobBoardRankingResult {
  const {
    cards,
    selectedDestPort,
    bestCargoDestPort,
    freeHoldTonnes,
    freeHoldKg,
    freeHoldL,
    freeTankKg,
    freeStoresDays,
    hasHoldCapacity,
    hullClass,
    hullUnit,
    activeHullRef,
    availCreditsMinor,
    hasKnownBalance,
    goodsById,
  } = params;
  // Review B-157: Distinguish known 0.00cr balance (cannot afford any bond) from unhydrated/unknown balance.
  const balanceIsKnown =
    typeof hasKnownBalance === "boolean"
      ? hasKnownBalance
      : typeof availCreditsMinor === "number" && Number.isFinite(availCreditsMinor) && availCreditsMinor >= 0;
  const safeAvailCredits =
    typeof availCreditsMinor === "number" && Number.isFinite(availCreditsMinor) && availCreditsMinor > 0
      ? Math.trunc(availCreditsMinor)
      : 0;
  if (!cards || cards.length === 0) {
    return {
      cards: [],
      takeableCount: 0,
      synergyCount: 0,
      synergyPayTotalCr: 0,
      synergyPortLabel: null,
      synergySummary: null,
    };
  }

  const selPort = normalizeJobPortToken(selectedDestPort);
  const cargoPort = normalizeJobPortToken(bestCargoDestPort);
  const safeFreeHold = Math.max(0, Math.floor(freeHoldTonnes ?? 0));
  const safeFreeHoldKg =
    typeof freeHoldKg === "number" && Number.isFinite(freeHoldKg) && freeHoldKg >= 0
      ? Math.trunc(freeHoldKg)
      : safeFreeHold * 1000;
  const hasVolumeCheck = typeof freeHoldL === "number" && Number.isFinite(freeHoldL) && freeHoldL >= 0;
  const safeFreeHoldL = hasVolumeCheck ? Math.trunc(freeHoldL!) : 0;
  const hasTankCheck = typeof freeTankKg === "number" && Number.isFinite(freeTankKg) && freeTankKg >= 0;
  const safeFreeTankKg = hasTankCheck ? Math.trunc(freeTankKg!) : 0;
  const hasStoresCheck = typeof freeStoresDays === "number" && Number.isFinite(freeStoresDays) && freeStoresDays >= 0;
  const safeFreeStoresDays = hasStoresCheck ? Math.trunc(freeStoresDays!) : 0;
  const rejectsOre = hullClassRejectsOreStowage(hullClass, hullUnit);

  let synergyCount = 0;
  let synergyPayTotal = 0;
  let synergyPortLabel: string | null = cargoPort?.label ?? selPort?.label ?? null;

  const ranked: RankedJobBoardCard[] = cards.map((card, originalIndex) => {
    const pm = JOB_PAY_NUMBER_RE.exec(card.payText || "");
    const parsedPay = pm ? Number(pm[1]!.replaceAll(",", "")) : 0;
    const payMajor = Number.isFinite(parsedPay) && parsedPay > 0 ? parsedPay : 0;

    const isHaul = (card.kind || "").toLowerCase().includes("haul");
    let haulTonnes = 0;
    let haulMassKgExact = 0;
    let haulMassTonnesExact = 0;
    let haulVolumeLExact = 0;
    let haulQtyUnits = 0;
    let haulStowage = "stow.bulk";
    if (isHaul && card.subject) {
      const cm = HAUL_CARRY_SUBJECT_RE.exec(card.subject);
      if (cm && cm[1] && cm[2]) {
        const qtyUnits = Number(cm[1]);
        const spec = resolveHaulGoodSpec(cm[2], goodsById);
        if (Number.isFinite(qtyUnits) && qtyUnits > 0 && spec.massKg > 0) {
          haulQtyUnits = Math.trunc(qtyUnits);
          haulMassKgExact = qtyUnits * spec.massKg;
          haulMassTonnesExact = haulMassKgExact / 1000;
          haulVolumeLExact = qtyUnits * spec.volumeL;
          haulStowage = spec.stowage;
          haulTonnes = haulMassTonnesExact >= 1 ? Math.ceil(haulMassTonnesExact) : 1;
        }
      } else {
        const tm = HAUL_TONNES_EXPLICIT_RE.exec(card.subject) ?? HAUL_TONNES_LEADING_RE.exec(card.subject);
        const parsedT = tm ? Number(tm[1]) : 0;
        if (Number.isFinite(parsedT) && parsedT > 0) {
          haulTonnes = Math.trunc(parsedT);
          haulMassTonnesExact = haulTonnes;
          haulMassKgExact = haulTonnes * 1000;
          haulQtyUnits = haulTonnes;
          // Try inferring stowage & volume from explicit subject text (e.g. `30 t volatiles` or `15 t alloys`)
          const goodHint = card.subject
            .replace(/^\s*\d+\s*(?:t\b|tonnes?\b)?\s*/i, "")
            .replace(/\s+to\s+.*$/i, "")
            .trim();
          const spec = resolveHaulGoodSpec(goodHint, goodsById);
          haulVolumeLExact = haulTonnes * spec.volumeL;
          haulStowage = spec.stowage;
        }
      }
    }

    const payPerTonneCr =
      payMajor > 0 && haulMassTonnesExact > 0
        ? Math.max(1, Math.round(payMajor / haulMassTonnesExact))
        : 0;

    const dest = lastVenueIn(card.subject);

    let isRouteSynergy = false;
    let synergyReason: string | null = null;
    if (dest) {
      const matchesCargo = Boolean(cargoPort && dest.id === cargoPort.id);
      const matchesSelected = Boolean(selPort && dest.id === selPort.id);
      if (matchesCargo || matchesSelected) {
        isRouteSynergy = true;
        synergyReason = matchesCargo
          ? `Stacks with hold cargo → ${dest.label}`
          : `Matches planned route → ${dest.label}`;
        synergyCount++;
        synergyPayTotal += payMajor;
        if (!synergyPortLabel) synergyPortLabel = dest.label;
      }
    }

    let hasHoldCheck = false;
    let fitsHold = true;
    let holdDeficitTonnes = 0;
    let holdFitText: string | null = null;
    // Review B-176: Mirror server `PortCapacity::plan_check` (`market.rs:1030-1060`):
    // check compartment stowage tag, exact mass (kg), and exact packed volume (L).
    if (isHaul && haulVolumeLExact <= 0 && hasHoldCapacity) {
      holdFitText = "Fit not known";
    } else if (isHaul && haulMassKgExact > 0 && hasHoldCapacity) {
      hasHoldCheck = true;
      if (haulStowage === "stow.provisions") {
        if (hasStoresCheck) {
          if (haulQtyUnits <= safeFreeStoresDays) {
            fitsHold = true;
            holdFitText = `Fits locker (${haulQtyUnits}/${safeFreeStoresDays}d free)`;
          } else {
            fitsHold = false;
            holdDeficitTonnes = Math.max(1, Math.ceil(((haulQtyUnits - safeFreeStoresDays) * 4) / 1000));
            holdFitText = `Over locker (+${haulQtyUnits - safeFreeStoresDays}d short)`;
          }
        } else if (haulMassKgExact <= safeFreeHoldKg) {
          fitsHold = true;
          holdFitText = `Fits hold (${formatTonnesCompact(haulMassTonnesExact)}/${formatTonnesCompact(safeFreeHoldKg / 1000)}t free)`;
        } else {
          fitsHold = false;
          holdDeficitTonnes = Math.max(1, Math.ceil((haulMassKgExact - safeFreeHoldKg) / 1000));
          holdFitText = `Over hold (+${holdDeficitTonnes}t short)`;
        }
      } else if (haulStowage === "stow.propellant") {
        if (hasTankCheck) {
          const tankFreeT = safeFreeTankKg / 1000;
          if (haulMassKgExact <= safeFreeTankKg) {
            fitsHold = true;
            holdFitText = `Fits tank (${formatTonnesCompact(haulMassTonnesExact)}/${formatTonnesCompact(tankFreeT)}t free)`;
          } else {
            fitsHold = false;
            holdDeficitTonnes = Math.max(1, Math.ceil((haulMassKgExact - safeFreeTankKg) / 1000));
            holdFitText = `Over tank (+${holdDeficitTonnes}t short)`;
          }
        } else if (haulMassKgExact <= safeFreeHoldKg) {
          fitsHold = true;
          holdFitText = `Fits hold (${formatTonnesCompact(haulMassTonnesExact)}/${formatTonnesCompact(safeFreeHoldKg / 1000)}t free)`;
        } else {
          fitsHold = false;
          holdDeficitTonnes = Math.max(1, Math.ceil((haulMassKgExact - safeFreeHoldKg) / 1000));
          holdFitText = `Over hold (+${holdDeficitTonnes}t short)`;
        }
      } else if (haulStowage === "stow.ore" && rejectsOre) {
        fitsHold = false;
        holdDeficitTonnes = Math.max(1, Math.ceil(haulMassTonnesExact));
        holdFitText = "Ore hold required (Dray-P)";
      } else {
        const massFits = haulMassKgExact <= safeFreeHoldKg;
        const volumeFits = !hasVolumeCheck || haulVolumeLExact <= safeFreeHoldL;
        if (massFits && volumeFits) {
          fitsHold = true;
          holdFitText = `Fits hold (${formatTonnesCompact(haulMassTonnesExact)}/${formatTonnesCompact(safeFreeHoldKg / 1000)}t free)`;
        } else if (!massFits) {
          fitsHold = false;
          holdDeficitTonnes = Math.max(1, Math.ceil((haulMassKgExact - safeFreeHoldKg) / 1000));
          holdFitText = `Over hold (+${holdDeficitTonnes}t short)`;
        } else {
          fitsHold = false;
          const volShortM3 = Math.max(0.1, (haulVolumeLExact - safeFreeHoldL) / 1000);
          holdDeficitTonnes = Math.max(1, Math.ceil(volShortM3));
          holdFitText = `Over volume (+${volShortM3.toFixed(1)} m³ short)`;
        }
      }
    }

    let bondMinor = 0;
    let bondRoiPct = 0;
    let hasBondCheck = false;
    let affordsBond = true;
    let bondDeficitMinor = 0;
    let bondFitText: string | null = null;
    if (card.bondText) {
      const bm = JOB_PAY_NUMBER_RE.exec(card.bondText);
      const parsedBond = bm && bm[1] ? Number(bm[1].replaceAll(",", "")) : 0;
      if (Number.isFinite(parsedBond) && parsedBond > 0) {
        bondMinor = Math.round(parsedBond * 100);
        if (payMajor > 0) bondRoiPct = Math.round((payMajor * 100) / parsedBond);
        if (balanceIsKnown) {
          hasBondCheck = true;
          if (bondMinor <= safeAvailCredits) {
            affordsBond = true;
            bondFitText = bondRoiPct > 0 ? `Bond OK (${bondRoiPct}% ROI)` : "Bond OK";
          } else {
            affordsBond = false;
            bondDeficitMinor = bondMinor - safeAvailCredits;
            bondFitText = `Short Bond (-${(bondDeficitMinor / 100).toFixed(2)}cr)`;
          }
        }
      }
    }
    // Review B-175: Escort jobs missing a valid `#<u32>` hull are NOT takeable and must be excluded by Takeable Only.
    const requiresHull = /<hull>/i.test(card.primaryCommand || "");
    const missingHull =
      requiresHull && activeHullRef !== undefined && resolveJobCommandWithHull(card.primaryCommand, activeHullRef) === null;
    const isTakeable = (!hasHoldCheck || fitsHold) && (!hasBondCheck || affordsBond) && !missingHull;

    return {
      card,
      economics: {
        payMajor,
        bondMinor,
        bondRoiPct,
        haulTonnes,
        payPerTonneCr,
        destinationPortId: dest?.id ?? null,
        destinationPortLabel: dest?.label ?? null,
        isRouteSynergy,
        synergyReason,
        hasHoldCheck,
        fitsHold,
        holdDeficitTonnes,
        holdFitText,
        hasBondCheck,
        affordsBond,
        bondDeficitMinor,
        bondFitText,
        missingHull,
        isTakeable,
      },
      originalIndex,
    };
  });

  ranked.sort((a, b) => {
    const aTier = a.economics.isRouteSynergy
      ? (a.economics.isTakeable ? 3 : 2)
      : (a.economics.isTakeable ? 1 : 0);
    const bTier = b.economics.isRouteSynergy
      ? (b.economics.isTakeable ? 3 : 2)
      : (b.economics.isTakeable ? 1 : 0);
    if (bTier !== aTier) return bTier - aTier;
    if (b.economics.payPerTonneCr !== a.economics.payPerTonneCr) {
      return b.economics.payPerTonneCr - a.economics.payPerTonneCr;
    }
    if (b.economics.payMajor !== a.economics.payMajor) {
      return b.economics.payMajor - a.economics.payMajor;
    }
    return a.originalIndex - b.originalIndex;
  });

  const takeableCount = ranked.filter((r) => r.economics.isTakeable).length;
  const roundedSynergyCr = Math.round(synergyPayTotal);
  const synergySummary =
    synergyCount > 0
      ? `Route Synergy · ${synergyCount} ${synergyCount === 1 ? "contract" : "contracts"}${synergyPortLabel ? ` → ${synergyPortLabel}` : ""}${roundedSynergyCr > 0 ? ` (+${roundedSynergyCr}cr stackable)` : ""}`
      : null;

  return {
    cards: ranked,
    takeableCount,
    synergyCount,
    synergyPayTotalCr: roundedSynergyCr,
    synergyPortLabel,
    synergySummary,
  };
}
const ORDER_PROGRESS_RE = /running,\s*(\d+)\s+of\s+(\d+)\s+work units/i;
const YARD_RECIPE_ID_SET = new Set(YARD_RECIPES.map((r) => r.id.toLowerCase()));

function sanitizeIndustryToken(raw: string): string {
  return raw.trim().replace(/[^A-Za-z0-9_.:#-]/g, "");
}

function sanitizeOrgName(raw: string): string {
  return raw
    .trim()
    .replace(/[\r\n;=]+/g, "")
    .replace(/\s+/g, " ")
    .slice(0, 48)
    .trim();
}

export function buildWorksOrderCommand(recipeId: string, quantity = 1, orgName?: string): string {
  const safeId = sanitizeIndustryToken(recipeId);
  const qty = Math.max(1, Math.min(99, Math.trunc(Number(quantity) || 1)));
  const org = orgName ? sanitizeOrgName(orgName) : "";
  const base = qty > 1 ? `+works/order ${safeId} ${qty}` : `+works/order ${safeId}`;
  return org ? `${base}=${org}` : base;
}

export function buildWorksQuoteCommand(recipeId: string, quantity = 1): string {
  const safeId = sanitizeIndustryToken(recipeId);
  const qty = Math.max(1, Math.min(99, Math.trunc(Number(quantity) || 1)));
  return qty > 1 ? `+works/quote ${safeId} ${qty}` : `+works/quote ${safeId}`;
}

export function buildYardOrderCommand(recipeId: string, orgName?: string): string {
  const safeId = sanitizeIndustryToken(recipeId);
  const org = orgName ? sanitizeOrgName(orgName) : "";
  return org ? `+yard/order ${safeId}=${org}` : `+yard/order ${safeId}`;
}

export function buildYardFundCommand(recipeId: string, orgName: string): string | null {
  const safeId = sanitizeIndustryToken(recipeId);
  const org = sanitizeOrgName(orgName);
  if (!safeId || !org) return null;
  return `+yard/fund ${safeId}=${org}`;
}

export function buildIndustryBuyShortfallCommand(
  facility: "works" | "yard",
  orderId: string,
  goodSlug: string,
): string | null {
  const safeOrd = orderId.trim().replace(/[^0-9]/g, "");
  const safeGood = sanitizeIndustryToken(goodSlug).toLowerCase().replace(/^tacsim:/, "");
  if (!safeOrd || !safeGood) return null;
  return `${facility === "yard" ? "+yard" : "+works"}/buy ${safeOrd}=${safeGood}`;
}

export function buildBayStowCommand(hullMark: string, carrierHullId?: string | null): string | null {
  const safeHull = hullMark.trim().replace(/[\r\n;=]+/g, "").trim();
  if (!safeHull) return null;
  const safeCarrier = (carrierHullId ?? "").trim().replace(/[\r\n;=]+/g, "").trim();
  return safeCarrier ? `+bay/stow ${safeHull}=${safeCarrier}` : `+bay/stow ${safeHull}`;
}

export function parseIndustryQuoteLine(rawLine: string): ParsedIndustryQuote | null {
  const m = INDUSTRY_QUOTE_RE.exec((rawLine ?? "").trim());
  if (!m || !m[1] || !m[2] || !m[3] || !m[4] || !m[5] || !m[6] || !m[7]) return null;
  const recipe = m[1].trim();
  const quantity = Math.max(1, Number.parseInt(m[2], 10) || 1);
  const billText = m[3].trim();
  const billItems: ParsedIndustryQuoteBillItem[] = [];
  for (const part of billText.split(",")) {
    const im = /^\s*(\d+)\s+([A-Za-z0-9_.:-]+)/.exec(part);
    if (!im || !im[1] || !im[2]) continue;
    const requiredQty = Number.parseInt(im[1], 10);
    if (!Number.isFinite(requiredQty) || requiredQty <= 0) continue;
    const goodSlug = im[2].trim().replace(/\.+$/, "").toLowerCase().replace(/^tacsim:/, "");
    if (!goodSlug) continue;
    billItems.push({
      goodSlug,
      requiredQty,
      isPart: goodSlug.includes("part."),
    });
  }
  const facility: "works" | "yard" = YARD_RECIPE_ID_SET.has(recipe.toLowerCase()) ? "yard" : "works";
  return {
    recipe,
    quantity,
    facility,
    billText,
    billItems,
    icDaysText: m[4].trim(),
    workUnits: Math.max(0, Number.parseInt(m[5], 10) || 0),
    feeText: m[6].trim(),
    bookingFeeText: m[7].trim(),
  };
}

/**
 * Parses `+works` and `+yard` facility status, active order lines, BoM quotes,
 * private-ask listings, and hull commission notices into interactive cards.
 */
export function parseIndustryOrderLines(lines: readonly string[]): ParsedIndustryBoard {
  let facilityKind: "works" | "yard" = "works";
  let slotsSummary: string | null = null;
  const orders: ParsedIndustryOrderCard[] = [];
  const indexByKey = new Map<string, number>();
  let latestQuote: ParsedIndustryQuote | null = null;
  let commissionedHull: ParsedCommissionedHull | null = null;
  let privateAskNotice: ParsedPrivateAskNotice | null = null;

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      const head = FACILITY_HEAD_RE.exec(line);
      if (head && head[1] && head[2]) {
        // Review B-179: Fresh facility header starts a new board snapshot so stale progress/shortfalls never stick.
        facilityKind = head[1].toLowerCase() === "yard" ? "yard" : "works";
        slotsSummary = `${facilityKind === "yard" ? "Shipyard" : "Works"}: ${head[2].trim()}`;
        orders.length = 0;
        indexByKey.clear();
        continue;
      }

      const qParsed = parseIndustryQuoteLine(line);
      if (qParsed) {
        latestQuote = qParsed;
        continue;
      }

      const comm = YARD_COMMISSION_RE.exec(line);
      if (comm && comm[1] && comm[2]) {
        commissionedHull = {
          orderId: comm[1].trim(),
          mark: comm[2].trim(),
        };
        continue;
      }

      const listed = PRIVATE_ASK_LISTED_RE.exec(line);
      if (listed && listed[1] && listed[2] && listed[3] && listed[4] && listed[5]) {
        privateAskNotice = {
          seller: listed[1].trim(),
          quantity: Math.max(1, Number.parseInt(listed[2], 10) || 1),
          goodSlug: listed[3].trim().toLowerCase().replace(/^tacsim:/, ""),
          priceText: listed[4].trim(),
          orderId: listed[5].trim(),
        };
        continue;
      }

      const ord = ORDER_LINE_RE.exec(line);
      if (ord && ord[1] && ord[2] && ord[3] && ord[4]) {
        const orderId = ord[1];
        const key = `${facilityKind}:${orderId}`;

        const recipe = ord[2];
        const quantity = Math.max(1, Number.parseInt(ord[3], 10) || 1);
        const stateText = ord[4].trim();
        const low = stateText.toLowerCase();
        const prog = ORDER_PROGRESS_RE.exec(stateText);
        const progressDone = prog ? Number.parseInt(prog[1]!, 10) : null;
        const progressTotal = prog ? Number.parseInt(prog[2]!, 10) : null;

        let phase: ParsedIndustryOrderCard["phase"] = "queued";
        if (low.includes("ready to collect") || low.includes("delivered")) {
          phase = "ready";
        } else if (low.includes("short") || low === "booked") {
          phase = "needs_bill";
        } else if (low.includes("running") || low.includes("delivering")) {
          phase = "running";
        } else if (low.includes("cancelled") || low.includes("canceled") || low.includes("failed")) {
          phase = "closed";
        }

        const prefix = facilityKind === "yard" ? "+yard" : "+works";
        const card: ParsedIndustryOrderCard = {
          orderId,
          facility: facilityKind,
          recipe,
          quantity,
          stateText,
          phase,
          progressDone: Number.isFinite(progressDone) ? progressDone : null,
          progressTotal: Number.isFinite(progressTotal) ? progressTotal : null,
          buyCommand: `${prefix}/buy ${orderId}`,
          collectCommand: `${prefix}/collect ${orderId}`,
          cancelCommand: `${prefix}/cancel ${orderId}`,
          shortfalls: parseIndustryOrderShortfalls(stateText),
        };
        const existingIdx = indexByKey.get(key);
        if (existingIdx !== undefined) {
          orders[existingIdx] = card;
        } else {
          indexByKey.set(key, orders.length);
          orders.push(card);
        }
      }
    }
  }

  return { facilityKind, slotsSummary, orders, latestQuote, commissionedHull, privateAskNotice };
}

const ORDER_SHORT_TAIL_RE = /\bshort\s+(.+)$/i;
// Review B-156: Include `.` so canonical Shipyard part slugs (`tacsim.part.plant.hauler_mk1`) are not truncated to `tacsim`.
const ORDER_SHORT_ITEM_RE = /^\s*(\d+)\s+([a-z0-9_.:-]+)/i;

export function parseIndustryOrderShortfalls(stateText: string): IndustryOrderShortfall[] {
  const tm = ORDER_SHORT_TAIL_RE.exec(stateText ?? "");
  if (!tm || !tm[1]) return [];
  const out: IndustryOrderShortfall[] = [];
  for (const part of tm[1].split(",")) {
    const im = ORDER_SHORT_ITEM_RE.exec(part);
    if (!im || !im[1] || !im[2]) continue;
    const requiredQty = Number.parseInt(im[1], 10);
    if (!Number.isFinite(requiredQty) || requiredQty <= 0) continue;
    const goodSlug = im[2].trim().replace(/\.+$/, "").toLowerCase().replace(/^tacsim:/, "");
    if (!goodSlug) continue;
    out.push({ goodSlug, requiredQty });
  }
  return out;
}

export interface IndustryHoldDeliveryAction {
  goodSlug: string;
  deliverQty: number;
  requiredQty: number;
  label: string;
  command: string;
}

export interface IndustryOrderBillAudit {
  deliveries: IndustryHoldDeliveryAction[];
  deliverAllLabel: string | null;
  deliverAllCommands: string[];
  fullBillAskMinor: number;
  holdSavingsMinor: number;
  nextLineAskMinor: number;
  hasPricedShortfall: boolean;
  canAffordNextLine: boolean;
  nextLineShortfallMinor: number;
  fullBillShortfallMinor: number;
  isCancelPastHalf: boolean;
  summaryBadge: string | null;
}

/**
 * Wave NU / Review B-173: Mirrors `crates/mush-industry/src/provider.rs::cancel_cutoff`
 * (`progress_units * 2 > total_units`) and `WorkOrderState::AwaitingDelivery` (`"done, delivering"`,
 * which refuses cancel with `CANCEL_DONE`).
 */
export function isIndustryOrderCancelPastHalf(order: ParsedIndustryOrderCard): boolean {
  if (order.phase !== "running") return false;
  if ((order.stateText ?? "").toLowerCase().includes("delivering")) return true;
  return (
    order.progressTotal !== null &&
    order.progressTotal > 0 &&
    order.progressDone !== null &&
    order.progressDone * 2 > order.progressTotal
  );
}

/**
 * Wave NU / Review B-178, B-180: Audits an active Works/Shipyard order for multi-input hold deliveries,
 * live local ask buy-in cost (strictly pricing `shortfalls[0]` capped by ask `available_qty` for `+works/buy`),
 * hold savings, credit affordability, and the server's past-half / delivering cancel cutoff.
 * `deskLines` is the stock that a delivery takes from (`deskStockLines`).
 */
export function auditIndustryOrder(
  order: ParsedIndustryOrderCard,
  deskLines: readonly TradeAnalyzerCargoLike[] | null | undefined,
  asks: readonly { goodId?: string; good?: string; goodCode?: string; unitPriceMinor?: number; quantity?: number; availableQty?: number; qty?: number }[] | null | undefined,
  availableCreditsMinor: number | null | undefined,
  hasKnownBalanceOverride?: boolean,
): IndustryOrderBillAudit {
  const deliveries: IndustryHoldDeliveryAction[] = [];
  const deliverAllCommands: string[] = [];
  let fullBillAskMinor = 0;
  let holdSavingsMinor = 0;
  let nextLineAskMinor = 0;
  const isCancelPastHalf = isIndustryOrderCancelPastHalf(order);

  if (order.phase === "needs_bill" && order.shortfalls && order.shortfalls.length > 0) {
    const heldBySlug = unitsByGood(deskLines, deliverableUnits);

    const asksBySlug = new Map<string, Array<{ price: number; qty: number }>>();
    if (asks) {
      for (const ask of asks) {
        if (!ask) continue;
        const qty = ask.quantity ?? ask.availableQty ?? ask.qty ?? 0;
        const price = ask.unitPriceMinor ?? 0;
        if (qty <= 0 || price <= 0) continue;
        const slug = (ask.goodId ?? ask.good ?? ask.goodCode ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
        if (!slug) continue;
        let arr = asksBySlug.get(slug);
        if (!arr) {
          arr = [];
          asksBySlug.set(slug, arr);
        }
        arr.push({ price, qty: Math.trunc(qty) });
      }
      for (const arr of asksBySlug.values()) {
        arr.sort((a, b) => a.price - b.price);
      }
    }

    const prefix = order.facility === "yard" ? "+yard" : "+works";
    let firstValidShortfall = true;
    for (const sf of order.shortfalls) {
      if (sf.requiredQty <= 0 || !sf.goodSlug) continue;
      const isFirstLine = firstValidShortfall;
      firstValidShortfall = false;

      const held = heldBySlug.get(sf.goodSlug) ?? 0;
      const deliverQty = Math.min(sf.requiredQty, held);
      if (deliverQty > 0) {
        const label =
          deliverQty >= sf.requiredQty
            ? `Deliver ${deliverQty} ${sf.goodSlug}`
            : `Deliver ${deliverQty}/${sf.requiredQty} ${sf.goodSlug}`;
        const command = `${prefix}/deliver ${order.orderId}=${sf.goodSlug} ${deliverQty}`;
        deliveries.push({
          goodSlug: sf.goodSlug,
          deliverQty,
          requiredQty: sf.requiredQty,
          label,
          command,
        });
        deliverAllCommands.push(command);
      }

      const book = asksBySlug.get(sf.goodSlug);
      if (book && book.length > 0) {
        const cheapest = book[0]!;
        // Review B-178: `+works/buy` buys ONLY `shortfalls[0]` (`pools.rs:1857-1895`) and takes at most
        // one standing ask's `available_qty`. Never steal `shortfalls[1]`'s price or multiply past ask depth.
        if (isFirstLine) {
          const buyableNow = Math.min(sf.requiredQty, cheapest.qty);
          nextLineAskMinor = cheapest.price * buyableNow;
        }
        let rem = sf.requiredQty;
        let lineAsk = 0;
        for (const level of book) {
          if (rem <= 0) break;
          const take = Math.min(rem, level.qty);
          lineAsk += level.price * take;
          rem -= take;
        }
        fullBillAskMinor += lineAsk;
        if (deliverQty > 0) holdSavingsMinor += cheapest.price * deliverQty;
      }
    }
    // Review B-153: Multi-item works/yard delivery uses the atomic `=all` server verb
    // (`crates/tacsim/src/port/works.rs`) so all held shortfalls land in one WorksAct
    // without hitting the 5-second `c.owed` settling lock between inputs.
    if (deliveries.length >= 2) {
      deliverAllCommands.length = 0;
      deliverAllCommands.push(`${prefix}/deliver ${order.orderId}=all`);
    }
  }

  const deliverAllLabel =
    deliveries.length === 1
      ? deliveries[0]!.label
      : deliveries.length >= 2
        ? `Deliver All Held (${deliveries.length})`
        : null;

  const hasPricedShortfall = fullBillAskMinor > 0 || nextLineAskMinor > 0;
  const hasKnownBalance =
    typeof hasKnownBalanceOverride === "boolean"
      ? hasKnownBalanceOverride
      : typeof availableCreditsMinor === "number" &&
        Number.isFinite(availableCreditsMinor) &&
        availableCreditsMinor >= 0;

  let canAffordNextLine = true;
  let nextLineShortfallMinor = 0;
  let fullBillShortfallMinor = 0;
  if (hasPricedShortfall && hasKnownBalance) {
    const avail = Math.max(0, Math.trunc(availableCreditsMinor ?? 0));
    if (nextLineAskMinor > 0 && avail < nextLineAskMinor) {
      canAffordNextLine = false;
      nextLineShortfallMinor = nextLineAskMinor - avail;
    }
    if (fullBillAskMinor > avail) {
      fullBillShortfallMinor = fullBillAskMinor - avail;
    }
  }

  let summaryBadge: string | null = null;
  if (isCancelPastHalf) {
    summaryBadge = (order.stateText ?? "").toLowerCase().includes("delivering")
      ? "Done · Delivering (Cancel Locked)"
      : "Past 50% (Cancel Locked)";
  } else if (hasPricedShortfall) {
    const parts: string[] = [`Bill ~${(fullBillAskMinor / 100).toFixed(2)}cr`];
    if (holdSavingsMinor > 0) {
      parts.push(`Hold saves ~${(holdSavingsMinor / 100).toFixed(2)}cr`);
    }
    if (!canAffordNextLine && nextLineShortfallMinor > 0) {
      parts.push(`Short ${(nextLineShortfallMinor / 100).toFixed(2)}cr`);
    } else if (fullBillShortfallMinor > 0) {
      parts.push(`Full bill short ${(fullBillShortfallMinor / 100).toFixed(2)}cr`);
    }
    summaryBadge = parts.join(" · ");
  }

  return {
    deliveries,
    deliverAllLabel,
    deliverAllCommands,
    fullBillAskMinor,
    holdSavingsMinor,
    nextLineAskMinor,
    hasPricedShortfall,
    canAffordNextLine,
    nextLineShortfallMinor,
    fullBillShortfallMinor,
    isCancelPastHalf,
    summaryBadge,
  };
}

/**
 * Parses `+debts` and fine notices into interactive 1-click Pay cards.
 */
export function parseDebtLines(lines: readonly string[]): ParsedDebtLedger {
  let settledEmpty = false;
  const debts: ParsedDebtCard[] = [];
  const seen = new Set<string>();

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;
      if (/^You owe nothing\.?$/i.test(line)) {
        settledEmpty = true;
        continue;
      }
      const dm = DEBT_ROW_RE.exec(line);
      if (dm && dm[1] && dm[2] && dm[3] && dm[4]) {
        const id = dm[1];
        if (!seen.has(id)) {
          seen.add(id);
          settledEmpty = false;
          debts.push({
            id,
            amountText: dm[2].trim(),
            creditor: dm[3].trim(),
            state: dm[4].toLowerCase() === "delinquent" ? "delinquent" : "due",
            payCommand: `+debts/pay ${id}`,
          });
        }
        continue;
      }
      const fm = FINE_ROW_RE.exec(line);
      if (fm && fm[1] && fm[2] && fm[3]) {
        const id = fm[1];
        if (!seen.has(id)) {
          seen.add(id);
          settledEmpty = false;
          debts.push({
            id,
            amountText: fm[2].trim(),
            creditor: "Port Registry Fine",
            state: fm[3].toLowerCase().includes("past") ? "delinquent" : "due",
            payCommand: `+debts/pay ${id}`,
          });
        }
      }
    }
  }
  return { settledEmpty: settledEmpty && debts.length === 0, debts };
}

/**
 * Computes SVG polyline and marker coordinates for the graphical 24-week Ask & Bid chart.
 */
export function buildPriceChartGeometry(
  parsed: ParsedPriceHistory,
  width = 380,
  height = 108,
): PriceChartGeometry | null {
  if (!parsed || parsed.rowsNewestFirst.length === 0) return null;
  const oldest = [...parsed.rowsNewestFirst].reverse();
  const vals: number[] = [];
  for (const r of oldest) {
    if (r.askMajor !== null) vals.push(r.askMajor);
    if (r.bidMajor !== null) vals.push(r.bidMajor);
  }
  if (vals.length === 0) return null;

  const rawMin = Math.min(...vals);
  const rawMax = Math.max(...vals);
  const pad = rawMax > rawMin ? (rawMax - rawMin) * 0.12 : Math.max(1, rawMax * 0.1);
  const minVal = Math.max(0, rawMin - pad);
  const maxVal = rawMax + pad;
  const span = Math.max(0.01, maxVal - minVal);

  const padX = 12;
  const padY = 10;
  const plotW = Math.max(10, width - padX * 2);
  const plotH = Math.max(10, height - padY * 2);
  const n = oldest.length;
  const xFor = (idx: number) =>
    n === 1 ? padX + plotW * 0.5 : padX + (idx / (n - 1)) * plotW;
  const yFor = (v: number) => padY + plotH - ((v - minVal) / span) * plotH;

  const askPoints: PriceChartSeriesPoint[] = [];
  const bidPoints: PriceChartSeriesPoint[] = [];
  for (let i = 0; i < n; i++) {
    const row = oldest[i]!;
    const x = Math.round(xFor(i) * 10) / 10;
    if (row.askMajor !== null) {
      askPoints.push({
        x,
        y: Math.round(yFor(row.askMajor) * 10) / 10,
        value: row.askMajor,
        when: row.when,
        text: row.askText,
      });
    }
    if (row.bidMajor !== null) {
      bidPoints.push({
        x,
        y: Math.round(yFor(row.bidMajor) * 10) / 10,
        value: row.bidMajor,
        when: row.when,
        text: row.bidText,
      });
    }
  }

  return {
    width,
    height,
    minVal,
    maxVal,
    askPolyline: askPoints.map((p) => `${p.x},${p.y}`).join(" "),
    bidPolyline: bidPoints.map((p) => `${p.x},${p.y}`).join(" "),
    askPoints,
    bidPoints,
    oldestLabel: oldest[0]?.when ?? "",
    newestLabel: oldest[n - 1]?.when ?? "",
  };
}

export const MAX_SAILING_PLAN_ORDERS = CONSTANTS.max_sailing_orders;
export const MAX_BAY_RIG_SLOTS = CONSTANTS.max_rig_slots;
export const MAX_AWAIT_RIG_IC_HOURS = CONSTANTS.max_await_rig_ic_hours;

export interface ParsedSailingOrderCard {
  orderId: number;
  queuePosition: number;
  summary: string;
  status: "next" | "pending" | "at the counter" | "done" | "skipped" | "held" | "filed";
  portLabel: string | null;
  isNext: boolean;
  isInflight: boolean;
  isTerminal: boolean;
  canMoveUp: boolean;
  canMoveDown: boolean;
  skipCommand: string;
  strikeCommand: string;
  moveUpCommand: string | null;
  moveDownCommand: string | null;
}

export interface ParsedSailingPlan {
  hullLabel: string | null;
  revision: number;
  planState: "running" | "paused" | "held" | "empty";
  nextDue: string | null;
  holdReason: string | null;
  orders: ParsedSailingOrderCard[];
  /** Review B-159: Count of unfinished (`!isTerminal`) orders that actually occupy the 16-order cap. */
  activeOrderCount: number;
  remainingSlots: number;
  isQueueFull: boolean;
}
// Fallback: `1: buy metals 10` or `Order 2 filed: depart stickney`
const SAILING_ORDER_SIMPLE_RE = /^(?:Order\s+)?(\d+)(?:[.:]\s+|\s+filed:\s+)(.+)$/i;

/**
 * Wave E: Parses `+ship/orders` & `+ship/order` server output into interactive Sailing Plan
 * itinerary order cards with 1-click Skip (`+ship/order skip N`) & Strike (`+ship/order del N`).
 */
export function parseSailingPlanLines(lines: readonly string[]): ParsedSailingPlan {
  let hullLabel: string | null = null;
  let revision = 0;
  let planState: ParsedSailingPlan["planState"] = "empty";
  let nextDue: string | null = null;
  let holdReason: string | null = null;
  const byId = new Map<number, ParsedSailingOrderCard>();

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      const hm = SAILING_HEADER_RE.exec(line);
      if (hm && hm[1] && hm[2] && hm[3]) {
        byId.clear();
        nextDue = null;
        holdReason = null;
        hullLabel = hm[1].trim();
        revision = Number.parseInt(hm[2], 10) || 0;
        const st = hm[3].trim().toLowerCase();
        planState = st === "paused" ? "paused" : st === "held" ? "held" : "running";
        continue;
      }
      if (/^The\s+sailing\s+plan\s+is\s+paused/i.test(line)) {
        planState = "paused";
        continue;
      }
      if (SAILING_RESUMED_RE.test(line)) {
        planState = "running";
        holdReason = null;
        continue;
      }
      if (/^Next due:/i.test(line)) {
        nextDue = line.slice(9).trim();
        continue;
      }
      if (/^Waiting:/i.test(line) || /^Held:/i.test(line)) {
        holdReason = line;
        if (/^Held:/i.test(line)) planState = "held";
        continue;
      }

      const om = SAILING_ORDER_ROW_RE.exec(line);
      if (om && om[1] && om[2] && om[3]) {
        const id = Number.parseInt(om[1], 10);
        if (!Number.isFinite(id) || id <= 0) continue;
        const statusRaw = om[3].trim().toLowerCase() as ParsedSailingOrderCard["status"];
        byId.set(id, {
          orderId: id,
          queuePosition: 0,
          summary: om[2].trim(),
          status: statusRaw,
          portLabel: om[4] ? om[4].trim() : null,
          isNext: statusRaw === "next" || statusRaw === "at the counter",
          isInflight: statusRaw === "at the counter",
          isTerminal: statusRaw === "done" || statusRaw === "skipped",
          canMoveUp: false,
          canMoveDown: false,
          skipCommand: `+ship/order skip ${id}`,
          strikeCommand: `+ship/order del ${id}`,
          moveUpCommand: null,
          moveDownCommand: null,
        });
        continue;
      }

      const sm = SAILING_ORDER_SIMPLE_RE.exec(line);
      if (sm && sm[1] && sm[2]) {
        const id = Number.parseInt(sm[1], 10);
        if (!Number.isFinite(id) || id <= 0 || byId.has(id)) continue;
        byId.set(id, {
          orderId: id,
          queuePosition: 0,
          summary: sm[2].trim(),
          status: "filed",
          portLabel: null,
          isNext: false,
          isInflight: false,
          isTerminal: false,
          canMoveUp: false,
          canMoveDown: false,
          skipCommand: `+ship/order skip ${id}`,
          strikeCommand: `+ship/order del ${id}`,
          moveUpCommand: null,
          moveDownCommand: null,
        });
      }
    }
  }

  // Wave NT: Preserve server queue execution order (required after `+ship/order move <id>=<pos>`)
  // and compute exact server-valid reorder bounds respecting any inflight (`at the counter`) order.
  const orders = [...byId.values()];
  const inflightIdx = orders.findIndex((o) => o.isInflight);
  for (let idx = 0; idx < orders.length; idx++) {
    const ord = orders[idx]!;
    const pos = idx + 1;
    ord.queuePosition = pos;
    const movable = !ord.isTerminal && !ord.isInflight;
    ord.canMoveUp = movable && idx > 0 && (inflightIdx < 0 || pos - 1 > inflightIdx + 1);
    ord.canMoveDown = movable && idx + 1 < orders.length;
    ord.moveUpCommand = ord.canMoveUp ? `+ship/order move ${ord.orderId}=${pos - 1}` : null;
    ord.moveDownCommand = ord.canMoveDown ? `+ship/order move ${ord.orderId}=${pos + 1}` : null;
  }
  if (orders.length > 0 && planState === "empty") {
    planState = "running";
  }
  // Review B-159: Server `orders.rs:1668-1676` auto-evicts oldest `Done | Skipped` rows when filing at 16,
  // refusing (`ORDERS_FULL`) only when all 16 orders are unfinished (`!isTerminal`).
  const activeOrderCount = orders.filter((o) => !o.isTerminal).length;
  const remainingSlots = Math.max(0, MAX_SAILING_PLAN_ORDERS - activeOrderCount);
  const isQueueFull = activeOrderCount >= MAX_SAILING_PLAN_ORDERS;
  return { hullLabel, revision, planState, nextDue, holdReason, orders, activeOrderCount, remainingSlots, isQueueFull };
}

export interface ParsedCoopStatement {
  hasStatement: boolean;
  noCharter: boolean;
  hullName: string | null;
  mark: string | null;
  stakeText: string | null;
  sharePermille: number;
  buyoutText: string | null;
  buyoutMinor: number;
  salesCount: number;
  marginText: string | null;
  sharePaidText: string | null;
  cashAvailableText: string | null;
  cashAvailableMinor: number;
  hasCashAccount: boolean;
  charterStatus: "in_force" | "bought_out" | "buyout_pending" | "ended" | "none";
  charterStatusLabel: string;
  progressPct: number;
  canBuyout: boolean;
  shortfallMinor: number;
}

/**
 * Wave F: Parses verbatim `+coop/statement` lines into visual buyout progress telemetry.
 */
export function parseCoopStatementLines(lines: readonly string[]): ParsedCoopStatement {
  const empty = (): ParsedCoopStatement => ({
    hasStatement: false,
    noCharter: false,
    hullName: null,
    mark: null,
    stakeText: null,
    sharePermille: 0,
    buyoutText: null,
    buyoutMinor: 0,
    salesCount: 0,
    marginText: null,
    sharePaidText: null,
    cashAvailableText: null,
    cashAvailableMinor: 0,
    hasCashAccount: true,
    charterStatus: "none",
    charterStatusLabel: "No Charter",
    progressPct: 0,
    canBuyout: false,
    shortfallMinor: 0,
  });

  let st = empty();
  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;
      if (/^You hold no charter\.?$/i.test(line)) {
        st = { ...empty(), noCharter: true };
        continue;
      }
      const hm = COOP_STMT_HEAD_RE.exec(line);
      if (hm && hm[1] && hm[2]) {
        st = { ...empty(), hasStatement: true, hullName: hm[1].trim(), mark: hm[2].trim() };
        continue;
      }
      const tm = COOP_TERMS_RE.exec(line);
      if (tm && tm[1] && tm[2] && tm[3]) {
        st.hasStatement = true;
        st.stakeText = tm[1].trim();
        st.sharePermille = Number.parseInt(tm[2], 10) || 0;
        st.buyoutText = tm[3].trim();
        st.buyoutMinor = parseCreditsMinor(st.buyoutText);
        continue;
      }
      const sm = COOP_SALES_RE.exec(line);
      if (sm && sm[1] && sm[2] && sm[3]) {
        st.hasStatement = true;
        st.salesCount = Number.parseInt(sm[1], 10) || 0;
        st.marginText = sm[2].trim();
        st.sharePaidText = sm[3].trim();
        continue;
      }
      const cm = COOP_CASH_RE.exec(line);
      if (cm && cm[1] && cm[2]) {
        st.hasStatement = true;
        st.hasCashAccount = true;
        st.cashAvailableText = cm[1].trim();
        st.cashAvailableMinor = parseCreditsMinor(st.cashAvailableText);
        st.buyoutText = cm[2].trim();
        st.buyoutMinor = parseCreditsMinor(st.buyoutText);
        continue;
      }
      const nm = COOP_NO_ACCT_RE.exec(line);
      if (nm && nm[1]) {
        st.hasStatement = true;
        st.hasCashAccount = false;
        st.cashAvailableText = "0.00cr";
        st.cashAvailableMinor = 0;
        st.buyoutText = nm[1].trim();
        st.buyoutMinor = parseCreditsMinor(st.buyoutText);
        continue;
      }
      const chm = COOP_CHARTER_RE.exec(line);
      if (chm && chm[1]) {
        st.hasStatement = true;
        const low = chm[1].trim().toLowerCase();
        if (low.startsWith("in force")) {
          st.charterStatus = "in_force";
          st.charterStatusLabel = "In Force";
        } else if (low.startsWith("bought out; the hull is yours")) {
          st.charterStatus = "bought_out";
          st.charterStatusLabel = "Bought Out — Hull Owned";
        } else if (low.startsWith("bought out")) {
          st.charterStatus = "bought_out";
          st.charterStatusLabel = "Bought Out";
        } else if (low.includes("buyout being entered")) {
          st.charterStatus = "buyout_pending";
          st.charterStatusLabel = "Buyout Pending";
        } else if (low.startsWith("ended")) {
          st.charterStatus = "ended";
          st.charterStatusLabel = "Ended";
        } else {
          st.charterStatus = "none";
          st.charterStatusLabel = "Not In Force";
        }
      }
    }
  }

  if (st.hasStatement) {
    if (st.charterStatus === "bought_out") {
      st.progressPct = 100;
      st.shortfallMinor = 0;
      st.canBuyout = false;
    } else if (st.buyoutMinor > 0) {
      const pct = Math.round((Math.max(0, st.cashAvailableMinor) * 100) / st.buyoutMinor);
      st.progressPct = Math.max(0, Math.min(100, pct));
      st.shortfallMinor = Math.max(0, st.buyoutMinor - st.cashAvailableMinor);
      st.canBuyout =
        st.charterStatus === "in_force" &&
        st.hasCashAccount &&
        st.cashAvailableMinor >= st.buyoutMinor;
    }
  }
  return st;
}

export interface ParsedActiveCrewCard {
  npcId: string;
  employerId: string;
  roleSummary: string;
  wageSummary: string | null;
  boardCommand: string;
  unseatCommand: string;
  dischargeCommand: string;
}

export interface ParsedPassageCard {
  travelerName: string;
  targetRef: string;
  destination: string;
  hullName: string;
  fareText: string;
  phase: "ready_to_board" | "awaiting_funds" | "aboard" | "delivered" | "canceled";
  statusText: string;
  canBoard: boolean;
  canCancel: boolean;
  boardCommand: string;
  cancelCommand: string;
}

export interface ParsedActiveRoster {
  crew: ParsedActiveCrewCard[];
  passengers: ParsedPassageCard[];
  noPassages: boolean;
}

/**
 * Wave F: Parses `+sortie/contract` & `+passage` lines into interactive Active Crew & Passenger Roster cards.
 */
export function parseActiveRosterLines(lines: readonly string[]): ParsedActiveRoster {
  const crewById = new Map<string, ParsedActiveCrewCard>();
  const passByName = new Map<string, ParsedPassageCard>();
  let noPassages = false;
  let lastCrew: ParsedActiveCrewCard | null = null;

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      if (NO_PASSAGE_RE.test(line)) {
        noPassages = true;
        continue;
      }

      const cm = CREW_CONTRACT_HEAD_RE.exec(line);
      if (cm && cm[1] && cm[2] && cm[3]) {
        const npcId = `#${cm[1]}`;
        const card: ParsedActiveCrewCard = {
          npcId,
          employerId: `#${cm[2]}`,
          roleSummary: cm[3].trim(),
          wageSummary: null,
          boardCommand: `+sortie/board ${npcId}`,
          unseatCommand: `+sortie/unseat ${npcId}`,
          dischargeCommand: `+sortie/discharge ${npcId}`,
        };
        crewById.set(npcId, card);
        lastCrew = card;
        continue;
      }

      if (lastCrew && CREW_WAGE_LINE_RE.test(line)) {
        lastCrew.wageSummary = line;
        continue;
      }

      const pm = PASSAGE_ROW_RE.exec(line);
      if (pm && pm[1] && pm[2] && pm[3] && pm[4] && pm[5]) {
        const travelerName = pm[1].trim();
        const statusText = pm[2].trim();
        const low = statusText.toLowerCase();
        let phase: ParsedPassageCard["phase"] = "awaiting_funds";
        if (low.includes("ready to board")) phase = "ready_to_board";
        else if (low === "aboard") phase = "aboard";
        else if (low.startsWith("arrived")) phase = "delivered";
        else if (low.startsWith("canceled")) phase = "canceled";

        noPassages = false;
        passByName.set(travelerName.toLowerCase(), {
          travelerName,
          targetRef: travelerName,
          destination: pm[3].trim(),
          hullName: pm[4].trim(),
          fareText: pm[5].trim(),
          phase,
          statusText,
          canBoard: phase === "ready_to_board",
          canCancel: phase === "ready_to_board" || phase === "awaiting_funds",
          boardCommand: `+passage/board ${travelerName}`,
          cancelCommand: `+passage/cancel ${travelerName}`,
        });
        lastCrew = null;
      }
    }
  }

  return {
    crew: [...crewById.values()],
    passengers: [...passByName.values()],
    noPassages: noPassages && passByName.size === 0,
  };
}

export interface ParsedActiveContractCard {
  kind: "Haul" | "Escort" | "Survey" | "Retrieval";
  contractId: string;
  title: string;
  stage: string;
  destinationPort: string | null;
  destinationPortId: string | null;
  primaryLabel: string | null;
  primaryCommand: string | null;
  isUrgentOrActive: boolean;
}

export interface ParsedActiveContractsPortfolio {
  contracts: ParsedActiveContractCard[];
  emptyNotice: string | null;
}

/**
 * Wave G: Parses `+haul`, `+escort`, `+survey`, and `+salvage/jobs` into interactive contract cards.
 */
export function parseActiveContractsLines(
  lines: readonly string[],
): ParsedActiveContractsPortfolio {
  const byKey = new Map<string, ParsedActiveContractCard>();
  let emptyNotice: string | null = null;

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      if (
        /^You have no hauls\.?$/i.test(line) ||
        /^You have no escorts\.?$/i.test(line) ||
        /^No retrieval jobs are open\.?$/i.test(line)
      ) {
        emptyNotice = line;
        continue;
      }

      const hm = HAUL_ROW_RE.exec(line);
      if (hm && hm[1] && hm[2] && hm[3] && hm[4] && hm[5] && hm[6]) {
        const id = hm[1].trim();
        const dest = hm[5].trim();
        const stage = hm[6].trim();
        const low = stage.toLowerCase();
        byKey.set(`haul:${id}`, {
          kind: "Haul",
          contractId: id,
          title: `${hm[2].trim()} ${hm[3].trim()} (${hm[4].trim()} → ${dest})`,
          stage,
          destinationPort: dest,
          destinationPortId: venueNamed(dest)?.id ?? null,
          primaryLabel: low.includes("aboard")
            ? "Deliver Haul"
            : low.startsWith("posted")
              ? "Withdraw Haul"
              : null,
          primaryCommand: low.includes("aboard")
            ? `+haul/deliver ${id} go`
            : low.startsWith("posted")
              ? `+haul/withdraw ${id} go`
              : null,
          isUrgentOrActive: low.includes("aboard") || low.includes("taken"),
        });
        continue;
      }

      const em = ESCORT_ROW_RE.exec(line);
      if (em && em[1] && em[2] && em[3] && em[4]) {
        const id = em[1].trim();
        const stage = em[4].trim();
        const low = stage.toLowerCase();
        byKey.set(`escort:${id}`, {
          kind: "Escort",
          contractId: id,
          title: `Escort ${em[2].trim()} (${em[3].trim()})`,
          stage,
          destinationPort: null,
          destinationPortId: null,
          primaryLabel: low.startsWith("posted") ? "Withdraw Escort" : null,
          primaryCommand: low.startsWith("posted") ? `+escort/withdraw ${id} go` : null,
          isUrgentOrActive: low.includes("under way") || low.includes("taken"),
        });
        continue;
      }

      const sm = SURVEY_ROW_RE.exec(line);
      if (sm && sm[1] && sm[2] && sm[3] && sm[4] && sm[5] && sm[6]) {
        const id = sm[1].trim();
        const state = sm[6].trim();
        const low = state.toLowerCase();
        byKey.set(`survey:${id}`, {
          kind: "Survey",
          contractId: id,
          title: `${sm[2].trim()} Block ${sm[3].trim()} (${sm[4].trim()} · ${sm[5].trim()}d)`,
          stage: state,
          destinationPort: null,
          destinationPortId: null,
          primaryLabel: low.startsWith("yours:")
            ? "Cancel Survey"
            : low === "open"
              ? "Accept Survey"
              : null,
          primaryCommand: low.startsWith("yours:")
            ? `+survey/cancel ${id} go`
            : low === "open"
              ? `+survey/accept ${id} go`
              : null,
          isUrgentOrActive: low.startsWith("yours:"),
        });
        continue;
      }

      const rm = RETRIEVAL_ROW_RE.exec(line);
      if (rm && rm[1] && rm[2] && rm[3] && rm[4] && rm[5] && rm[6]) {
        const id = rm[1].trim();
        const port = rm[4].trim();
        const tail = (rm[7] ?? "").trim();
        const taken = tail.toLowerCase().includes("taken");
        byKey.set(`retrieval:${id}`, {
          kind: "Retrieval",
          contractId: id,
          title: `Retrieve ${rm[2].trim()} (${rm[3].trim()} → ${port}) · ${rm[5].trim()}`,
          stage: `${rm[6].trim()} IC days left${tail ? ` ${tail}` : ""}`,
          destinationPort: port,
          destinationPortId: venueNamed(port)?.id ?? null,
          primaryLabel: taken ? null : "Accept Retrieval",
          primaryCommand: taken ? null : `+salvage/accept ${id} go`,
          isUrgentOrActive: !taken,
        });
      }
    }
  }

  const contracts = [...byKey.values()];
  return {
    contracts,
    emptyNotice: contracts.length === 0 ? emptyNotice : null,
  };
}

export interface ParsedPersonalListingCard {
  listingId: string;
  side: "ask" | "bid";
  itemName: string;
  quantityText: string;
  unitPriceText: string;
  venue: string;
  withdrawCommand: string;
  inspectCommand: string;
  isPrivate?: boolean;
  orgLabel?: string | null;
}

export interface ParsedOpenQuoteCard {
  quoteId: string;
  summary: string;
  stateText: string;
  isOpen: boolean;
  quantity: number;
  totalMinor: number;
  acceptCommand: string;
}

export interface ParsedPersonalMarketDesk {
  slotSummary: string | null;
  notice?: string | null;
  emptyListings: boolean;
  emptyOrders: boolean;
  listings: ParsedPersonalListingCard[];
  quotes: ParsedOpenQuoteCard[];
}
// Review B-58: Server `+market/post` (`crates/mush-market/src/commands.rs:1258-1266`,
// `crates/mush-inventory/src/record.rs:231-240`) accepts ONLY a 16-hex lot id (`lot#<16hex>` or `<16hex>`)
// or a titled `#<object>` id — never a bare commodity slug such as `metals`.
const VALID_PERSONAL_POST_TARGET_RE = /^(?:(?:lot#)?[0-9a-f]{16}|#\d+)$/i;

export function isValidPersonalPostTarget(targetLotOrHull: string | null | undefined): boolean {
  const clean = (targetLotOrHull ?? "").trim();
  return clean.length > 0 && VALID_PERSONAL_POST_TARGET_RE.test(clean);
}

/**
 * Formats `+market/post <lot|#object> price=<minor>` converting human-readable credits into
 * server minor units (e.g. 250.00 -> price=25000). Rejects bare goods slugs (Review B-58).
 * Wave NX: Supports optional `to=<player>`, `as=<org>`, and `market=<venue>`.
 */
export function formatPersonalPostCommand(
  targetLotOrHull: string,
  priceCredits: number,
  days = 0,
  privateTo?: string | null,
  asOrg?: string | null,
  marketVenue?: string | null,
): string | null {
  const cleanTarget = (targetLotOrHull ?? "").trim();
  if (!isValidPersonalPostTarget(cleanTarget) || !Number.isFinite(priceCredits) || priceCredits <= 0) return null;
  const minor = Math.round(priceCredits * 100);
  if (minor <= 0) return null;
  let cmd = `+market/post ${cleanTarget} price=${minor}`;
  if (Number.isFinite(days) && Math.trunc(days) > 0) cmd += ` days=${Math.trunc(days)}`;
  const cleanTo = optionWord(privateTo);
  const cleanOrg = optionWord(asOrg);
  const cleanVenue = optionWord(marketVenue);
  if (cleanTo === null || cleanOrg === null || cleanVenue === null) return null;
  if (cleanTo) cmd += ` to=${cleanTo}`;
  if (cleanOrg) cmd += ` as=${cleanOrg}`;
  if (cleanVenue) cmd += ` market=${cleanVenue.toLowerCase()}`;
  return cmd;
}

/**
 * Wave NX: Commodities selectable in the player `+market/bid` composer & crystallizer.
 */
export const BID_COMMODITY_GOODS: readonly EconomyGoodOption[] = [
  { code: "metals", label: "Refined Metals" },
  { code: "volatiles", label: "Volatiles & Ice" },
  { code: "structural_alloys", label: "Structural Alloys" },
  { code: "industrial_parts", label: "Industrial Parts" },
  { code: "carbon_feedstock", label: "Carbon Feedstock" },
  { code: "instrument_boards", label: "Instrument Boards" },
  { code: "metal_ore", label: "Metal Ore" },
  { code: "ice_ore", label: "Ice Ore" },
  { code: "carbon_ore", label: "Carbon Ore" },
  { code: "strategic_ore", label: "Strategic Ore" },
  { code: "propellant", label: "Reaction Mass" },
  { code: "provisions", label: "Crew Provisions" },
];

/**
 * Wave NX: Formats `+market/bid tacsim:<good> qty=<n> price=<minor> into=<vault> [days=<d>] [to=<player>] [market=<venue>]`
 * matching `crates/mush-market/src/commands.rs:1402-1466` (note: server rejects `as=<org>` on bids).
 */
export function formatPersonalBidCommand(
  goodSlug: string,
  qty: number,
  priceCredits: number,
  intoVaultId: number | null | undefined,
  days = 0,
  privateTo?: string | null,
  marketVenue?: string | null,
): string | null {
  const cleanGood = (goodSlug ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
  if (!cleanGood || !/^[a-z0-9_]+$/.test(cleanGood)) return null;
  if (!Number.isFinite(qty) || Math.trunc(qty) < 1) return null;
  if (!Number.isFinite(priceCredits) || priceCredits <= 0) return null;
  if (typeof intoVaultId !== "number" || !Number.isFinite(intoVaultId) || Math.trunc(intoVaultId) <= 0) {
    return null;
  }
  const minor = Math.round(priceCredits * 100);
  if (minor <= 0) return null;
  let cmd = `+market/bid tacsim:${cleanGood} qty=${Math.trunc(qty)} price=${minor} into=${Math.trunc(intoVaultId)}`;
  if (Number.isFinite(days) && Math.trunc(days) > 0) cmd += ` days=${Math.trunc(days)}`;
  const cleanTo = optionWord(privateTo);
  const cleanVenue = optionWord(marketVenue);
  if (cleanTo === null || cleanVenue === null) return null;
  if (cleanTo) cmd += ` to=${cleanTo}`;
  if (cleanVenue) cmd += ` market=${cleanVenue.toLowerCase()}`;
  return cmd;
}

const VALID_LOT_ID_RE = /^(?:lot#)?[0-9a-f]{16}$/i;

export function normalizeLotIdToken(lotId: string | null | undefined): string | null {
  const clean = (lotId ?? "").trim();
  if (!VALID_LOT_ID_RE.test(clean)) return null;
  const hex = clean.toLowerCase().replace(/^lot#/, "");
  return `lot#${hex}`;
}

export function formatInvLotsCommand(
  vaultId: number | null | undefined,
  commodityFilter?: string | null,
  afterCursor?: string | null,
): string | null {
  if (typeof vaultId !== "number" || !Number.isFinite(vaultId) || Math.trunc(vaultId) <= 0) {
    return null;
  }
  let cmd = `@inv/lots ${Math.trunc(vaultId)}`;
  const cleanFilter = (optionWord(commodityFilter) ?? "").replace(/^tacsim:/i, "");
  if (cleanFilter) cmd += ` ${cleanFilter}`;
  const cleanAfter = optionWord(afterCursor);
  if (cleanAfter) cmd += ` after=${cleanAfter}`;
  return cmd;
}

export function formatInvLotInspectCommand(lotId: string): string | null {
  const norm = normalizeLotIdToken(lotId);
  return norm ? `@inv/lot ${norm}` : null;
}

export function formatInvSplitCommand(lotId: string, splitQty: number): string | null {
  const norm = normalizeLotIdToken(lotId);
  if (!norm || !Number.isFinite(splitQty) || Math.trunc(splitQty) < 1) return null;
  return `@inv/split ${norm}=${Math.trunc(splitQty)}`;
}

export function formatInvMergeCommand(lotIds: readonly string[]): string | null {
  const norms: string[] = [];
  const seen = new Set<string>();
  for (const raw of lotIds) {
    const norm = normalizeLotIdToken(raw);
    if (!norm) return null;
    if (!seen.has(norm)) {
      seen.add(norm);
      norms.push(norm);
    }
  }
  if (norms.length < 2) return null;
  return `@inv/merge ${norms.join(",")}`;
}

export function formatInvDissolveCommand(lotId: string): string | null {
  const norm = normalizeLotIdToken(lotId);
  return norm ? `@inv/dissolve ${norm}` : null;
}

export function formatInvCrystallizeCommand(
  vaultId: number | null | undefined,
  goodSlug: string,
  qty: number,
  grade?: number | null,
): string | null {
  if (typeof vaultId !== "number" || !Number.isFinite(vaultId) || Math.trunc(vaultId) <= 0) {
    return null;
  }
  const cleanGood = (goodSlug ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
  if (!cleanGood || !/^[a-z0-9_]+$/.test(cleanGood)) return null;
  if (!Number.isFinite(qty) || Math.trunc(qty) < 1) return null;
  const g =
    typeof grade === "number" && Number.isFinite(grade)
      ? Math.max(0, Math.min(100, Math.trunc(grade)))
      : null;
  const base = `@inv/crystallize ${Math.trunc(vaultId)}/${cleanGood}=${Math.trunc(qty)}`;
  return g !== null && g > 0 ? `${base}/${g}` : base;
}

export interface ParsedInventoryLot {
  lotId: string;
  quantity: number;
  commodity: string;
  grade: number;
  vaultId: number | null;
}

export interface ParsedInventoryLotDetail {
  lotId: string;
  quantity: number;
  commodity: string;
  grade: number;
  endpointText: string;
  lineageDepth: number;
  lineageLines: string[];
}

export interface ParsedInventoryLotsView {
  vaultId: number | null;
  endpointLabel: string | null;
  lots: ParsedInventoryLot[];
  empty: boolean;
  continuationCmd: string | null;
  inspectedDetail: ParsedInventoryLotDetail | null;
  notice: string | null;
}

export function parseInventoryLotsLines(lines: readonly string[]): ParsedInventoryLotsView {
  let vaultId: number | null = null;
  let endpointLabel: string | null = null;
  const lotsById = new Map<string, ParsedInventoryLot>();
  let empty = false;
  let continuationCmd: string | null = null;
  let inspectedDetail: ParsedInventoryLotDetail | null = null;
  let notice: string | null = null;

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      const hm = INV_LOTS_HEAD_RE.exec(line);
      if (hm && hm[1]) {
        endpointLabel = hm[1].trim();
        vaultId = hm[2] ? Number.parseInt(hm[2], 10) : null;
        lotsById.clear();
        empty = false;
        continuationCmd = null;
        continue;
      }
      if (/^\(none\)$/i.test(line)) {
        empty = true;
        lotsById.clear();
        continue;
      }
      const cm = INV_LOTS_CONT_RE.exec(line);
      if (cm && cm[1]) {
        continuationCmd = cm[1].trim();
        continue;
      }
      const dm = INV_LOT_DETAIL_RE.exec(line);
      if (dm && dm[1] && dm[2] && dm[3] && dm[4] && dm[5] && dm[6]) {
        inspectedDetail = {
          lotId: dm[1].toLowerCase(),
          quantity: Number.parseInt(dm[2], 10),
          commodity: dm[3].trim(),
          grade: Number.parseInt(dm[4], 10),
          endpointText: dm[5].trim(),
          lineageDepth: Number.parseInt(dm[6], 10),
          lineageLines: [],
        };
        continue;
      }
      if (inspectedDetail && INV_LOT_LINEAGE_RE.test(line)) {
        inspectedDetail.lineageLines.push(line);
        continue;
      }
      const rm = INV_LOT_ROW_RE.exec(line);
      if (rm && rm[1] && rm[2] && rm[3] && rm[4]) {
        const id = rm[1].toLowerCase();
        lotsById.set(id, {
          lotId: id,
          quantity: Number.parseInt(rm[2], 10),
          commodity: rm[3].trim(),
          grade: Number.parseInt(rm[4], 10),
          vaultId,
        });
        empty = false;
        continue;
      }
      if (INV_LOTS_NOTICE_RE.test(line)) {
        notice = line;
      }
    }
  }

  return {
    vaultId,
    endpointLabel,
    lots: [...lotsById.values()],
    empty: empty && lotsById.size === 0,
    continuationCmd,
    inspectedDetail,
    notice,
  };
}

export interface ParsedListingShowDetail {
  listingId: string;
  side: "ask" | "bid";
  itemName: string;
  quantityText: string;
  unitPriceText: string;
  venue: string;
  shopName: string | null;
  isPrivate: boolean;
  supplyText: string;
}

export interface ParsedMarketDirectoryView {
  listingDetail: ParsedListingShowDetail | null;
  notice: string | null;
}

export function parseMarketDirectoryLines(lines: readonly string[]): ParsedMarketDirectoryView {
  let listingDetail: ParsedListingShowDetail | null = null;
  let pendingShow: ParsedListingShowDetail | null = null;
  let notice: string | null = null;

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      if (/^No such listing\.?$/i.test(line)) {
        notice = line;
        pendingShow = null;
        continue;
      }
      const sm = MARKET_SHOW_SUPPLY_RE.exec(line);
      if (sm && sm[1] && pendingShow) {
        listingDetail = { ...pendingShow, supplyText: sm[1].trim() };
        pendingShow = null;
        continue;
      }
      const bm = MINE_BID_ROW_RE.exec(line);
      if (bm && bm[1] && bm[2] && bm[3] && bm[4] && bm[5]) {
        const tail = (bm[6] ?? "").trim();
        const atM = /\bat\s+([^(]+?)(?:\s*\(|$)/i.exec(tail);
        pendingShow = {
          listingId: bm[1],
          side: "bid",
          itemName: bm[2].trim(),
          quantityText: bm[3].trim(),
          unitPriceText: bm[4].trim(),
          venue: bm[5].trim(),
          shopName: atM && atM[1] ? atM[1].trim() : null,
          isPrivate: /\(private offer\)/i.test(tail),
          supplyText: "",
        };
        continue;
      }
      const am = MINE_ASK_ROW_RE.exec(line);
      if (am && am[1] && am[2] && am[3] && am[4] && am[5]) {
        const tail = (am[6] ?? "").trim();
        const atM = /\bat\s+([^(]+?)(?:\s*\(|$)/i.exec(tail);
        pendingShow = {
          listingId: am[1],
          side: "ask",
          itemName: am[2].trim(),
          quantityText: am[3].trim(),
          unitPriceText: am[4].trim(),
          venue: am[5].trim(),
          shopName: atM && atM[1] ? atM[1].trim() : null,
          isPrivate: /\(private offer\)/i.test(tail),
          supplyText: "",
        };
      }
    }
  }

  return {
    listingDetail,
    notice,
  };
}

/**
 * Wave G: Parses `+market/mine` & `+market/orders` lines into interactive cards.
 */
export function parsePersonalMarketLines(lines: readonly string[]): ParsedPersonalMarketDesk {
  const listingsById = new Map<string, ParsedPersonalListingCard>();
  const quotesById = new Map<string, ParsedOpenQuoteCard>();
  let slotSummary: string | null = null;
  let notice: string | null = null;
  let emptyListings = false;
  let emptyOrders = false;
  // Review B-20: Only accept listing rows inside an active `"Your listings:"` or `"Listed as <org>:"` block.
  let inPersonalListings = false;
  let activeOrgLabel: string | null = null;

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      if (/^Your listings:?$/i.test(line)) {
        inPersonalListings = true;
        activeOrgLabel = null;
        listingsById.clear();
        emptyListings = false;
        continue;
      }
      const orgHeadM = /^Listed as\s+(.+):$/i.exec(line);
      if (orgHeadM && orgHeadM[1]) {
        inPersonalListings = true;
        activeOrgLabel = orgHeadM[1].trim();
        continue;
      }

      if (/^You have nothing listed\.?$/i.test(line)) {
        inPersonalListings = false;
        emptyListings = true;
        listingsById.clear();
        continue;
      }
      if (/^You have no orders\.?$/i.test(line)) {
        inPersonalListings = false;
        emptyOrders = true;
        quotesById.clear();
        continue;
      }
      if (PERSONAL_MARKET_NOTICE_RE.test(line)) {
        inPersonalListings = false;
        notice = line;
        continue;
      }

      const cm = MINE_COUNT_RE.exec(line);
      if (cm && cm[1] && cm[2]) {
        inPersonalListings = false;
        slotSummary = `${cm[1]}/${cm[2]} listings`;
        continue;
      }

      const bm = inPersonalListings ? MINE_BID_ROW_RE.exec(line) : null;
      if (bm && bm[1] && bm[2] && bm[3] && bm[4] && bm[5]) {
        const id = bm[1];
        const tail = (bm[6] ?? "").trim();
        listingsById.set(id, {
          listingId: id,
          side: "bid",
          itemName: bm[2].trim(),
          quantityText: bm[3].trim(),
          unitPriceText: bm[4].trim(),
          venue: bm[5].trim(),
          withdrawCommand: `+market/withdraw ${id}`,
          inspectCommand: `+market/show ${id}`,
          isPrivate: /\(private offer\)/i.test(tail),
          orgLabel: activeOrgLabel,
        });
        emptyListings = false;
        continue;
      }

      const am = inPersonalListings ? MINE_ASK_ROW_RE.exec(line) : null;
      if (am && am[1] && am[2] && am[3] && am[4] && am[5]) {
        const id = am[1];
        const tail = (am[6] ?? "").trim();
        listingsById.set(id, {
          listingId: id,
          side: "ask",
          itemName: am[2].trim(),
          quantityText: am[3].trim(),
          unitPriceText: am[4].trim(),
          venue: am[5].trim(),
          withdrawCommand: `+market/withdraw ${id}`,
          inspectCommand: `+market/show ${id}`,
          isPrivate: /\(private offer\)/i.test(tail),
          orgLabel: activeOrgLabel,
        });
        emptyListings = false;
        continue;
      }

      inPersonalListings = false;
      const qm = OPEN_QUOTE_ROW_RE.exec(line);
      if (qm && qm[1] && qm[2] && qm[3]) {
        const id = qm[1];
        const summary = qm[2].trim();
        const stateText = qm[3].trim();
        const qtyM = /^(\d+)/.exec(summary);
        const quantity = qtyM && qtyM[1] ? Number.parseInt(qtyM[1], 10) : 0;
        const eqM = /=\s*([0-9,]+(?:\.[0-9]+)?)/.exec(summary);
        let totalMinor = 0;
        if (eqM && eqM[1]) {
          const parsedCr = Number.parseFloat(eqM[1].replace(/,/g, ""));
          if (Number.isFinite(parsedCr) && parsedCr > 0) {
            totalMinor = Math.round(parsedCr * 100);
          }
        }
        quotesById.set(id, {
          quoteId: id,
          summary,
          stateText,
          isOpen: stateText.toLowerCase().startsWith("open"),
          quantity: Number.isFinite(quantity) ? quantity : 0,
          totalMinor,
          acceptCommand: `+market/accept #${id}`,
        });
        emptyOrders = false;
      }
    }
  }

  return {
    slotSummary,
    notice,
    emptyListings: emptyListings && listingsById.size === 0,
    emptyOrders: emptyOrders && quotesById.size === 0,
    listings: [...listingsById.values()],
    quotes: [...quotesById.values()],
  };
}

export type SailingOrderLegAction = "buy" | "sell" | "depart" | "stop" | "await";
export type SailingOrderQtyMode = "count" | "all" | "fill";
export type SailingOrderShortPolicy = "partial" | "skip" | "hold" | "";

export const MIN_DEPART_THROTTLE_PERMILLE = CONSTANTS.min_throttle_permille;
export const MAX_DEPART_THROTTLE_PERMILLE = CONSTANTS.max_throttle_permille;

export const DEPART_AT_PRESETS: readonly { value: string; label: string }[] = [
  { value: "", label: "Now (Immediate)" },
  { value: "+15m", label: "In +15m" },
  { value: "+1h", label: "In +1h" },
  { value: "+4h", label: "In +4h" },
  { value: "daily 08:00", label: "Daily 08:00 UTC" },
  { value: "daily 20:00", label: "Daily 20:00 UTC" },
];

export const DEPART_UNTIL_PRESETS: readonly { value: string; label: string }[] = [
  { value: "", label: "No expiry" },
  { value: "+1h", label: "Window +1h" },
  { value: "+4h", label: "Window +4h" },
  { value: "+12h", label: "Window +12h" },
  { value: "+24h", label: "Window +24h" },
];

export const DEPART_THROTTLE_PRESETS: readonly { permille: number; label: string }[] = [
  { permille: MAX_DEPART_THROTTLE_PERMILLE, label: `100% Full (${MAX_DEPART_THROTTLE_PERMILLE}‰)` },
  { permille: 750, label: "75% Brisk (750‰)" },
  { permille: 500, label: "50% Eco (500‰)" },
  { permille: MIN_DEPART_THROTTLE_PERMILLE, label: `${MIN_DEPART_THROTTLE_PERMILLE / 10}% Min-Fuel (${MIN_DEPART_THROTTLE_PERMILLE}‰)` },
];

/**
 * Wave OD: Validates a `+ship/order depart ... at=...` schedule expression against
 * `crates/tacsim/src/port/orders.rs` (`now`, `HH:MM`, `daily HH:MM`, `+Nh`, `+Nm`).
 * Returns `""` when empty/`now`, normalized token when valid, or `null` when invalid.
 */
export function normalizeDepartAtToken(raw: string | null | undefined): string | null {
  const s = (raw ?? "").trim().toLowerCase().replace(/\s+/g, " ");
  if (!s || s === "now") return "";
  const rel = s.match(/^\+([1-9]\d*)([hm])$/);
  if (rel) {
    const n = Number(rel[1]);
    const unit = rel[2];
    if ((unit === "h" && n >= 1 && n <= 24) || (unit === "m" && n >= 1 && n <= 1440)) {
      return `+${n}${unit}`;
    }
    return null;
  }
  const daily = s.match(/^daily\s+(\d{2}):(\d{2})$/);
  if (daily) {
    const hh = Number(daily[1]);
    const mm = Number(daily[2]);
    if (hh <= 23 && mm <= 59) return `daily ${daily[1]}:${daily[2]}`;
    return null;
  }
  const hhmm = s.match(/^(\d{2}):(\d{2})$/);
  if (hhmm) {
    const hh = Number(hhmm[1]);
    const mm = Number(hhmm[2]);
    if (hh <= 23 && mm <= 59) return `${hhmm[1]}:${hhmm[2]}`;
    return null;
  }
  return null;
}

/**
 * Wave OD: Validates a `+ship/order depart ... until=+Nh|+Nm` departure window (`<= 24h`).
 * Returns `""` when empty, normalized token when valid, or `null` when invalid.
 */
export function normalizeDepartUntilToken(raw: string | null | undefined): string | null {
  const s = (raw ?? "").trim().toLowerCase();
  if (!s) return "";
  const rel = s.match(/^\+([1-9]\d*)([hm])$/);
  if (!rel) return null;
  const n = Number(rel[1]);
  const unit = rel[2];
  if ((unit === "h" && n >= 1 && n <= 24) || (unit === "m" && n >= 1 && n <= 1440)) {
    return `+${n}${unit}`;
  }
  return null;
}

export interface SailingOrderLegDraft {
  action: SailingOrderLegAction;
  goodSlug?: string;
  quantity?: number;
  qtyMode?: SailingOrderQtyMode;
  priceLimitMajor?: number | null;
  shortPolicy?: SailingOrderShortPolicy;
  destPortId?: string;
  viaKirkwood?: boolean;
  /** Wave OD: Scheduled earliest departure (`now`, `HH:MM`, `daily HH:MM`, `+Nh`, `+Nm`). */
  departAt?: string | null;
  /** Wave OD: Maximum departure window (`+Nh` / `+Nm`, <= 24h). */
  departUntil?: string | null;
  /** Wave OD: Passage drive throttle in permille (`250..=1000`; omitted at full `1000`). */
  throttlePermille?: number | null;
  awaitRigSlot?: number | null;
  awaitUntilIcHours?: number | null;
}

/**
 * Wave I / NT / OD: Formats a canonical `+ship/order` leg matching `crates/tacsim/src/port/orders.rs`
 * (`buy`, `sell`, `depart` with `at=`/`until=`/`via=`/`throttle=`, `stop`, and `await tv`).
 */
export function formatSailingOrderLegCommand(draft: SailingOrderLegDraft): string | null {
  if (draft.action === "stop") return "+ship/order stop";
  if (draft.action === "await") {
    const slotNum =
      typeof draft.awaitRigSlot === "number" && Number.isFinite(draft.awaitRigSlot)
        ? Math.trunc(draft.awaitRigSlot)
        : 0;
    const slotTok =
      slotNum >= 1 && slotNum <= MAX_BAY_RIG_SLOTS ? String(slotNum) : "all";
    const rawHours =
      typeof draft.awaitUntilIcHours === "number" && Number.isFinite(draft.awaitUntilIcHours)
        ? Math.trunc(draft.awaitUntilIcHours)
        : 0;
    const untilTok =
      rawHours > 0
        ? ` until=${Math.min(rawHours, MAX_AWAIT_RIG_IC_HOURS)}h`
        : "";
    return `+ship/order await tv ${slotTok}${untilTok}`;
  }
  if (draft.action === "depart") {
    const port = (draft.destPortId ?? "").trim().toLowerCase();
    if (!port) return null;
    const atTok = normalizeDepartAtToken(draft.departAt);
    if (atTok === null) return null;
    const untilTok = normalizeDepartUntilToken(draft.departUntil);
    if (untilTok === null) return null;
    let cmd = `+ship/order depart ${port}`;
    if (atTok) cmd += ` at=${atTok}`;
    if (untilTok) cmd += ` until=${untilTok}`;
    if (draft.viaKirkwood) cmd += " via=kirkwood";
    if (
      typeof draft.throttlePermille === "number" &&
      Number.isFinite(draft.throttlePermille)
    ) {
      const th = Math.trunc(draft.throttlePermille);
      if (th < MIN_DEPART_THROTTLE_PERMILLE || th > MAX_DEPART_THROTTLE_PERMILLE) {
        return null;
      }
      if (th < MAX_DEPART_THROTTLE_PERMILLE) {
        cmd += ` throttle=${th}`;
      }
    }
    return cmd;
  }
  const good = (draft.goodSlug ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
  if (!good) return null;

  const isConsumable = good === "propellant" || good === "provisions";
  const mode = draft.qtyMode ?? "count";
  let qtyTok: string;
  if (draft.action === "buy" && mode === "fill") {
    if (!isConsumable) return null;
    qtyTok = "fill";
  } else if (draft.action === "sell" && mode === "all") {
    qtyTok = "all";
  } else {
    const qty = Math.trunc(draft.quantity ?? 0);
    if (!Number.isFinite(qty) || qty <= 0) return null;
    qtyTok = String(qty);
  }

  let cmd = `+ship/order ${draft.action} ${good} ${qtyTok}`;
  if (
    typeof draft.priceLimitMajor === "number" &&
    Number.isFinite(draft.priceLimitMajor) &&
    Math.trunc(draft.priceLimitMajor) > 0
  ) {
    cmd += `${draft.action === "buy" ? " max=" : " min="}${Math.trunc(draft.priceLimitMajor)}`;
  }
  const sp = (draft.shortPolicy ?? "").trim().toLowerCase();
  if (sp === "partial" || sp === "skip" || sp === "hold") {
    cmd += ` short=${sp}`;
  }
  return cmd;
}

/**
 * Wave I: Builds a full multi-leg trade loop (`buy -> [fill consumables] -> depart -> sell all`)
 * from a Daily Bulletin Arbitrage opportunity with a +5% buy cap & -10% sell floor.
 */
export function isStandingOrderEligibleGood(goodSlug: string | null | undefined): boolean {
  const g = (goodSlug ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
  if (!g) return false;
  // Review B-64: Server standing orders refuse Parts and Hull Kits (`crates/tacsim/src/port/orders.rs:1256-1263`).
  if (g.startsWith("tacsim.part.") || g.startsWith("part.") || g.startsWith("tacsim.hull_kit.") || g.startsWith("hull_kit.")) {
    return false;
  }
  return true;
}

export function buildArbitrageLoopCommands(opts: {
  goodSlug: string;
  quantity: number;
  askUnitPriceMinor: number;
  destPortId: string;
  remoteUnitBidMinor: number;
  includeConsumableFill?: boolean;
  viaKirkwood?: boolean;
  /** Review B-64: Optional port to depart to BEFORE executing the buy leg (e.g. Backhaul from destination). */
  preDepartPortId?: string | null;
  preDepartViaKirkwood?: boolean;
}): string[] {
  const good = (opts.goodSlug ?? "").trim().toLowerCase().replace(/^tacsim:/, "");
  const dest = (opts.destPortId ?? "").trim().toLowerCase();
  const qty = Math.trunc(opts.quantity);
  if (!good || !dest || !Number.isFinite(qty) || qty <= 0 || !isStandingOrderEligibleGood(good)) return [];

  const maxMajor =
    opts.askUnitPriceMinor > 0 ? Math.max(1, Math.ceil((opts.askUnitPriceMinor / 100) * 1.05)) : null;
  const minMajor =
    opts.remoteUnitBidMinor > 0
      ? Math.max(1, Math.floor((opts.remoteUnitBidMinor / 100) * 0.9))
      : null;

  const out: string[] = [];
  const preDepart = (opts.preDepartPortId ?? "").trim().toLowerCase();
  if (preDepart) {
    const preCmd = formatSailingOrderLegCommand({
      action: "depart",
      destPortId: preDepart,
      viaKirkwood: Boolean(opts.preDepartViaKirkwood),
    });
    if (preCmd) out.push(preCmd);
  }
  // Review B-171: Use `short=hold` on buy legs so a 0-fill buy safely pauses the plan
  // instead of skipping straight to `depart` and deadheading empty (`executor.rs:2368-2388`).
  const buyCmd = formatSailingOrderLegCommand({
    action: "buy",
    goodSlug: good,
    quantity: qty,
    qtyMode: "count",
    priceLimitMajor: maxMajor,
    shortPolicy: "hold",
  });
  if (buyCmd) out.push(buyCmd);
  if (opts.includeConsumableFill) {
    out.push("+ship/order buy propellant fill short=partial");
    out.push("+ship/order buy provisions fill short=partial");
  }
  const depCmd = formatSailingOrderLegCommand({
    action: "depart",
    destPortId: dest,
    viaKirkwood: opts.viaKirkwood,
  });
  if (depCmd) out.push(depCmd);
  const sellCmd = formatSailingOrderLegCommand({
    action: "sell",
    goodSlug: good,
    quantity: qty,
    qtyMode: "all",
    priceLimitMajor: minMajor,
    shortPolicy: "partial",
  });
  if (sellCmd) out.push(sellCmd);
  return out;
}

// ── Wave J: Visual Ship Bay & Ordnance (`+bay`), Core Shop (`+core`), Credit & License (`+credit`, `+license`) ──

export interface ParsedBaySection {
  name: string;
  condition: string;
  current: number;
  max: number;
  pct: number;
}

export interface ParsedBayComponent {
  section: string | null;
  name: string;
  condition: string;
  ammoCurrent: number | null;
  ammoMax: number | null;
  ammoPct: number | null;
}

export interface ParsedBayQuotedJob {
  description: string;
  kind: string;
  target: string;
  orderToken: string;
  costText: string;
  hoursText: string;
  storePartCostText: string | null;
  storePartUnavailable: string | null;
}

export interface ParsedBayReport {
  hasReport: boolean;
  hullName: string | null;
  hullRef: string | null;
  facilitySummary: string | null;
  inWorkshop: boolean;
  inCarrierBay: boolean;
  awayFromPort: boolean;
  conditionState: string | null;
  nothingNeedsDoing: boolean;
  allQuoteCost: string | null;
  allQuoteHours: string | null;
  floorCostText: string | null;
  holdDrawSummary: string | null;
  magazineSplitSummary: string | null;
  baleAlloysKg: number | null;
  baleFittingsKg: number | null;
  salvorAtRisk: boolean;
  heldForOwner: string | null;
  berthState: "none" | "workshop" | "yard_floor";
  isScrapped: boolean;
  isSettling: boolean;
  rightSummary: string | null;
  hasTitleRight: boolean;
  activeOrderSeq: number | null;
  activeOrderStatus: "open" | "done" | "canceled" | null;
  activeOrderSummary: string | null;
  sections: ParsedBaySection[];
  components: ParsedBayComponent[];
  quotedJobs: ParsedBayQuotedJob[];
  elsewhereNotices: string[];
  actionNotice: string | null;
  hasDamage: boolean;
  hasShortAmmo: boolean;
}

export interface CoopDrydockCheck {
  label: string;
  ok: boolean;
  detail: string;
}

export interface CoopDrydockReadiness {
  currentVariant: "prospector" | "standard" | "other" | "unknown";
  canRefitProspector: boolean;
  canRefitStandard: boolean;
  allChecksGreen: boolean;
  checks: CoopDrydockCheck[];
}
/** `SHORT_OF_ROUNDS` in `port/bay_work/magazines.rs`, which `show` prints in the place of the line above. */
const BAY_ROUNDS_SHORT_RE = /^The\s+rearm\s+needs\s+.+?:\s+her\s+hold\s+carries\s/i;

function sanitizeBayWord(raw: string): string {
  return raw.trim().replace(/[\r\n;=]+/g, "").trim();
}

export function buildBaySelectiveOrderCommand(hullRef: string, workTokens: readonly string[]): string | null {
  const safeHull = sanitizeBayWord(hullRef);
  if (!safeHull) return null;
  const clean: string[] = [];
  const seen = new Set<string>();
  for (const tok of workTokens) {
    const safe = tok.trim().replace(/[^A-Za-z0-9_.:-]/g, "");
    if (!safe) continue;
    const key = safe.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    clean.push(safe);
  }
  if (clean.length === 0) return null;
  return `+bay/order ${safeHull}=${clean.join(",")}`;
}

export function buildBayBerthCommand(hullRef: string): string | null {
  const safeHull = sanitizeBayWord(hullRef);
  return safeHull ? `+bay/berth ${safeHull}` : null;
}

export function buildBayFitCommand(hullRef: string, slot: string, partOrLot: string): string | null {
  const safeHull = sanitizeBayWord(hullRef);
  const safeSlot = slot.trim().replace(/[^A-Za-z0-9_.:-]/g, "");
  const safePart = partOrLot.trim().replace(/[^A-Za-z0-9_.:#-]/g, "");
  if (!safeHull || !safeSlot || !safePart) return null;
  return `+bay/fit ${safeHull}=${safeSlot} ${safePart}`;
}

export function buildBayStripCommand(hullRef: string, part: string): string | null {
  const safeHull = sanitizeBayWord(hullRef);
  const safePart = part.trim().replace(/[^A-Za-z0-9_.:-]/g, "");
  if (!safeHull || !safePart) return null;
  return `+bay/strip ${safeHull}=${safePart}`;
}

export function buildBayScrapCommand(hullRef: string): string | null {
  const safeHull = sanitizeBayWord(hullRef);
  return safeHull ? `+bay/scrap ${safeHull}` : null;
}

export function buildBayReturnBaleCommand(hullRef: string): string | null {
  const safeHull = sanitizeBayWord(hullRef);
  return safeHull ? `+bay/return ${safeHull}` : null;
}

export function buildCoopRefitCommand(variant: "prospector" | "standard"): string {
  return `+coop/refit ${variant}`;
}

/**
 * Wave NW: Evaluates the server's preflight checklist from `crates/tacsim/src/port/refit.rs`
 * for permanent in-place Dray ↔ Dray-P re-dressing at the Co-op yard.
 */
export function evaluateCoopDrydockReadiness(params: {
  hullClass?: string | null;
  hullUnit?: string | null;
  hullDocked: boolean;
  voyageUnderWay: boolean;
  /** The quest strip's own reading of the hold. */
  hold: Pick<QuestRefitHoldReadiness, "cargoEmpty" | "cargoKg"> | null;
  bayReport?: ParsedBayReport | null;
}): CoopDrydockReadiness {
  const cls = `${params.hullClass ?? ""} ${params.hullUnit ?? ""}`.trim().toLowerCase();
  let currentVariant: CoopDrydockReadiness["currentVariant"] = "unknown";
  if (cls.includes("dray_p") || cls.includes("dray-p") || cls.includes("prospector")) {
    currentVariant = "prospector";
  } else if (cls.includes("dray")) {
    currentVariant = "standard";
  } else if (cls.length > 0) {
    currentVariant = "other";
  }

  const dockedOk = params.hullDocked && !params.voyageUnderWay;
  const cargoOk = params.hold?.cargoEmpty ?? true;
  const noOpenOrder = params.bayReport?.activeOrderStatus !== "open";
  const undamaged = !params.bayReport?.hasDamage;
  const checks: CoopDrydockCheck[] = [
    {
      label: "Docked at Co-op Port",
      ok: dockedOk,
      detail: dockedOk ? "Ship berthed & stationary" : "Must be docked (not under way)",
    },
    {
      label: "Cargo Hold Empty",
      ok: cargoOk,
      detail: cargoOk ? "0 t cargo (tank and stores stay aboard)" : `${((params.hold?.cargoKg ?? 0) / 1000).toFixed(1)} t cargo must be cleared`,
    },
    {
      label: "Bay Clear & Sound",
      ok: noOpenOrder && undamaged,
      detail: !noOpenOrder
        ? "Open bay order in progress"
        : !undamaged
          ? "Repair hull damage before refit"
          : "No open bay work or damage",
    },
  ];
  const allChecksGreen = checks.every((c) => c.ok) && currentVariant !== "other";
  return {
    currentVariant,
    canRefitProspector: allChecksGreen && currentVariant !== "prospector",
    canRefitStandard: allChecksGreen && currentVariant !== "standard",
    allChecksGreen,
    checks,
  };
}

/** The server calls a sound section or component `intact`. */
export function isSoundCondition(condition: string): boolean {
  return condition === "intact" || condition === "nominal";
}

/**
 * Wave J + Wave NW: Parses verbatim `+bay` output from `crates/tacsim/src/port/bay_work/command.rs`.
 */
export function parseBayLines(lines: readonly string[]): ParsedBayReport {
  const rep: ParsedBayReport = {
    hasReport: false,
    hullName: null,
    hullRef: null,
    facilitySummary: null,
    inWorkshop: false,
    inCarrierBay: false,
    awayFromPort: false,
    conditionState: null,
    nothingNeedsDoing: false,
    allQuoteCost: null,
    allQuoteHours: null,
    floorCostText: null,
    holdDrawSummary: null,
    magazineSplitSummary: null,
    baleAlloysKg: null,
    baleFittingsKg: null,
    salvorAtRisk: false,
    heldForOwner: null,
    berthState: "none",
    isScrapped: false,
    isSettling: false,
    rightSummary: null,
    hasTitleRight: false,
    activeOrderSeq: null,
    activeOrderStatus: null,
    activeOrderSummary: null,
    sections: [],
    components: [],
    quotedJobs: [],
    elsewhereNotices: [],
    actionNotice: null,
    hasDamage: false,
    hasShortAmmo: false,
  };
  let lastSection: string | null = null;
  // The replace job of the line above: `show` prints its part's line directly under it.
  let partLineOf: ParsedBayQuotedJob | null = null;

  for (const rawBlock of lines) {
    const block = rawBlock.split(/\r?\n/).filter((l) => l.trim().length > 0);
    for (const [at, raw] of block.entries()) {
      const line = raw.trim();
      const lineAbove: ParsedBayQuotedJob | null = partLineOf;
      partLineOf = null;

      if (BAY_AT_RISK_RE.test(line)) {
        rep.hasReport = true;
        rep.salvorAtRisk = true;
        continue;
      }

      const heldM = BAY_HELD_FOR_RE.exec(line);
      if (heldM && heldM[2]) {
        rep.hasReport = true;
        rep.heldForOwner = heldM[2].trim();
        continue;
      }

      if (BAY_ACTION_NOTICE_RE.test(line)) {
        rep.hasReport = true;
        rep.actionNotice = line;
        if (/berthed\s+in\s+the\s+workshop/i.test(line)) rep.berthState = "workshop";
        else if (/stowed\s+(?:back\s+)?in/i.test(line)) rep.berthState = "none";
        else if (/is\s+broken\s+up:/i.test(line)) rep.isScrapped = true;
        continue;
      }

      const sm = BAY_STANDS_RE.exec(line);
      if (sm && sm[1] && sm[2] && sm[3]) {
        rep.hasReport = true;
        rep.hullName = sm[1].trim();
        rep.hullRef = sm[2].trim();
        rep.facilitySummary = sm[3].trim();
        // The words after a carrier bay compare its time with a workshop's, so only the first word counts.
        const fLow = rep.facilitySummary.toLowerCase();
        rep.inWorkshop = fLow.startsWith("workshop");
        rep.inCarrierBay = fLow.startsWith("carrier bay");
        rep.awayFromPort = fLow.includes("away from port");
        continue;
      }

      const om = matchBayReasonHead(line, block[at + 1]);
      if (om && om[1] && om[2] && om[3]) {
        rep.hasReport = true;
        rep.hullName = om[1].trim();
        rep.hullRef = om[2].trim();
        rep.facilitySummary = om[3].trim();
        continue;
      }

      const cm = BAY_CONDITION_RE.exec(line);
      if (cm && cm[1]) {
        rep.hasReport = true;
        rep.conditionState = cm[1].trim().toLowerCase();
        continue;
      }

      if (/^Nothing\s+needs\s+doing\.?$/i.test(line)) {
        rep.hasReport = true;
        rep.nothingNeedsDoing = true;
        continue;
      }

      const am = BAY_ALL_QUOTE_RE.exec(line);
      if (am && am[1] && am[2]) {
        rep.hasReport = true;
        rep.allQuoteCost = am[1].trim();
        rep.allQuoteHours = am[2].trim();
        continue;
      }

      const fm = BAY_FLOOR_QUOTE_RE.exec(line);
      if (fm && fm[1]) {
        rep.hasReport = true;
        rep.floorCostText = fm[1].trim();
        continue;
      }

      const jm = BAY_JOB_QUOTE_RE.exec(line);
      if (jm && jm[1] && jm[2] && jm[3] && jm[4]) {
        rep.hasReport = true;
        const kind = jm[1].trim().toLowerCase();
        const targetRaw = jm[2].trim();
        const targetWord = targetRaw.split(/\s+/)[0] ?? targetRaw;
        rep.quotedJobs.push({
          description: `${kind} ${targetRaw}`,
          kind,
          target: targetWord,
          // The word `rearm` picks every reload on the hull; the part's own id picks this one.
          orderToken: targetWord,
          costText: jm[3].trim(),
          hoursText: jm[4].trim(),
          storePartCostText: null,
          storePartUnavailable: null,
        });
        if (kind === "replace") partLineOf = rep.quotedJobs[rep.quotedJobs.length - 1]!;
        continue;
      }

      const spm = BAY_STORE_PART_PRICE_RE.exec(line);
      if (spm && spm[1] && rep.quotedJobs.length > 0) {
        rep.quotedJobs[rep.quotedJobs.length - 1]!.storePartCostText = spm[1].trim();
        continue;
      }
      // An order that is refused for the same part says the same sentence.
      if (BAY_STORE_PART_NONE_RE.test(line)) {
        if (lineAbove) lineAbove.storePartUnavailable = line;
        continue;
      }

      const hdm = BAY_HOLD_DRAW_RE.exec(line);
      if (hdm && hdm[1]) {
        rep.hasReport = true;
        rep.holdDrawSummary = hdm[1].trim();
        continue;
      }

      if (BAY_MAG_SPLIT_RE.test(line) || BAY_ROUNDS_SHORT_RE.test(line)) {
        rep.hasReport = true;
        rep.magazineSplitSummary = line;
        continue;
      }

      const baleM = BAY_BALE_AFTER_RE.exec(line);
      if (baleM && baleM[1] && baleM[2]) {
        rep.hasReport = true;
        rep.baleAlloysKg = Number.parseInt(baleM[1], 10) || 0;
        rep.baleFittingsKg = Number.parseInt(baleM[2], 10) || 0;
        continue;
      }

      if (BAY_ELSEWHERE_RE.test(line)) {
        rep.hasReport = true;
        rep.elsewhereNotices.push(line);
        continue;
      }

      if (/^Built\s+on\s+this\s+floor;/i.test(line)) {
        rep.hasReport = true;
        rep.berthState = "yard_floor";
        continue;
      }
      if (/^Berthed\s+in\s+this\s+workshop;/i.test(line)) {
        rep.hasReport = true;
        rep.berthState = "workshop";
        continue;
      }
      if (/^Scrapped:/i.test(line)) {
        rep.hasReport = true;
        rep.isScrapped = true;
        continue;
      }
      if (/^The\s+bay's\s+stores\s+are\s+still\s+settling/i.test(line)) {
        rep.hasReport = true;
        rep.isSettling = true;
        continue;
      }

      const rm = BAY_RIGHT_RE.exec(line);
      if (rm && rm[1]) {
        rep.hasReport = true;
        rep.rightSummary = rm[1].trim();
        rep.hasTitleRight = rep.rightSummary.toLowerCase().startsWith("title");
        continue;
      }
      if (BAY_NO_RIGHT_RE.test(line)) {
        rep.hasReport = true;
        rep.rightSummary = "No bay right";
        rep.hasTitleRight = false;
        continue;
      }

      const ordM = BAY_ORDER_ROW_RE.exec(line);
      if (ordM && ordM[1] && ordM[2] && ordM[3] && ordM[4]) {
        rep.hasReport = true;
        rep.activeOrderSeq = Number.parseInt(ordM[1], 10) || null;
        const stTxt = ordM[4].trim();
        const lowSt = stTxt.toLowerCase();
        rep.activeOrderStatus = lowSt.startsWith("open")
          ? "open"
          : lowSt.startsWith("done")
            ? "done"
            : lowSt.startsWith("cancel")
              ? "canceled"
              : null;
        rep.activeOrderSummary = `Order #${ordM[1]} (${ordM[2].trim()}, ${ordM[3].trim()}): ${stTxt}`;
        continue;
      }

      const takenM = BAY_ORDER_TAKEN_RE.exec(line);
      if (takenM && takenM[1] && takenM[2] && takenM[3]) {
        rep.hasReport = true;
        rep.activeOrderSeq = Number.parseInt(takenM[1], 10) || null;
        rep.activeOrderStatus = "open";
        rep.activeOrderSummary = `Order #${takenM[1]} (${takenM[2].trim()}): ${takenM[3].trim()}`;
        continue;
      }

      const compRoundsM = BAY_COMP_ROUNDS_RE.exec(line);
      if (compRoundsM && compRoundsM[1] && compRoundsM[2] && compRoundsM[3] && compRoundsM[4]) {
        rep.hasReport = true;
        const cur = Number.parseInt(compRoundsM[3], 10) || 0;
        const max = Math.max(1, Number.parseInt(compRoundsM[4], 10) || 1);
        const pct = Math.max(0, Math.min(100, Math.round((cur * 100) / max)));
        rep.components.push({
          section: lastSection,
          name: compRoundsM[1].trim(),
          condition: compRoundsM[2].trim().toLowerCase(),
          ammoCurrent: cur,
          ammoMax: max,
          ammoPct: pct,
        });
        continue;
      }

      const secM = BAY_SECTION_RE.exec(line) ?? BAY_SECTION_COMPACT_RE.exec(line);
      if (secM && secM[1] && secM[2] && secM[3] && secM[4]) {
        rep.hasReport = true;
        const name = secM[1].trim();
        const cond = secM[2].trim().toLowerCase();
        const cur = Number.parseInt(secM[3], 10) || 0;
        const max = Math.max(1, Number.parseInt(secM[4], 10) || 1);
        const pct = Math.max(0, Math.min(100, Math.round((cur * 100) / max)));
        lastSection = name;
        rep.sections.push({ name, condition: cond, current: cur, max, pct });
        continue;
      }

      const compIndM = BAY_COMP_INDENT_RE.exec(raw);
      if (compIndM && compIndM[1] && compIndM[2]) {
        rep.hasReport = true;
        const cur = compIndM[3] ? Number.parseInt(compIndM[3], 10) : null;
        const max = compIndM[4] ? Math.max(1, Number.parseInt(compIndM[4], 10)) : null;
        const pct =
          cur !== null && max !== null ? Math.max(0, Math.min(100, Math.round((cur * 100) / max))) : null;
        rep.components.push({
          section: lastSection,
          name: compIndM[1].trim(),
          condition: compIndM[2].trim().toLowerCase(),
          ammoCurrent: cur,
          ammoMax: max,
          ammoPct: pct,
        });
      }
    }
  }

  // The refit's own test reads sections, parts and repairs. The condition word says what the hull can do.
  rep.hasDamage =
    rep.sections.some((s) => s.current < s.max || !isSoundCondition(s.condition)) ||
    rep.components.some((c) => !isSoundCondition(c.condition)) ||
    rep.quotedJobs.some((j) => j.kind !== "rearm" && j.kind !== "recharge");
  rep.hasShortAmmo =
    rep.components.some((c) => c.ammoCurrent !== null && c.ammoMax !== null && c.ammoCurrent < c.ammoMax) ||
    rep.quotedJobs.some((j) => j.kind === "rearm" || j.kind === "recharge");
  return rep;
}

export interface CoreCatalogueTier {
  coreClass: "I" | "II" | "III";
  title: string;
  roleSummary: string;
  requiresEndUser: boolean;
}

export const CORE_CATALOGUE_TIERS: readonly CoreCatalogueTier[] = [
  {
    coreClass: "I",
    title: "Class I · Doctrine Core",
    roleSummary: "Certified utility & hauler governor core",
    requiresEndUser: false,
  },
  {
    coreClass: "II",
    title: "Class II · Line Core",
    roleSummary: "Upgraded line-rated tactical & convoy core",
    requiresEndUser: false,
  },
  {
    coreClass: "III",
    title: "Class III · Command Core",
    roleSummary: "Command-grade governed core (requires end-user registration)",
    requiresEndUser: true,
  },
];

export interface ParsedCoreInHand {
  label: string;
  coreRef: string;
  coreClass: string;
}

export interface ParsedCoreOffer {
  coreId: string;
  withHull: string | null;
  seller: string;
  buyer: string;
  priceText: string;
  daysLeft: number;
  inspectCommand: string;
  acceptCommand: string;
  /** Wave NZ: Withdraw command (`+core/offer #<coreId>=withdraw`) for seller's standing offers. */
  withdrawCommand?: string;
}

export interface ParsedCoreBuyPreview {
  coreClass: string;
  priceText: string;
  hoursText: string;
}

export interface ParsedCoreSellQuote {
  coreId: string;
  priceText: string;
  confirmCommand: string;
}

export type EndUserStandingState = "unlisted" | "preview" | "registered" | "suspended";

export interface ParsedEndUserStatus {
  state: EndUserStandingState;
  accountId: string | null;
  feeText: string | null;
  detailText: string;
}

export interface ParsedCoreDesk {
  hasData: boolean;
  shopName: string | null;
  shopLocation: string | null;
  counterStatus: string | null;
  emptyDesk: boolean;
  noOffers: boolean;
  buyPreview: ParsedCoreBuyPreview | null;
  fitPreviewText: string | null;
  /** Wave NZ: Latest `+core/sell <core>` buy-back quote ready for `=go` confirmation. */
  sellQuote?: ParsedCoreSellQuote | null;
  /** Wave NZ: Latest `+enduser` / `+enduser/apply` Class III end-user registry status. */
  endUserStatus?: ParsedEndUserStatus | null;
  /** Wave NZ: Latest `+core/offer` posted / withdrawn confirmation prose. */
  offerStatusNotice?: string | null;
  coresInHand: ParsedCoreInHand[];
  offers: ParsedCoreOffer[];
}

/** Wave NZ: Formats `+core/sell <core>` (quote) or `+core/sell <core>=go` (execute buy-back). */
export function formatCoreSellCommand(coreRef: string, confirm: boolean): string {
  const clean = coreRef.trim();
  if (!clean) return "";
  return confirm ? `+core/sell ${clean}=go` : `+core/sell ${clean}`;
}

/**
 * Wave NZ: Formats `+core/offer <core or ship>=<player> price=<minor>` where `price=`
 * is expressed in centicredits (`Amount::from_minor`, matching `crates/tacsim/src/hardware/sale/resale.rs`).
 */
export function formatCoreOfferCommand(
  targetRef: string,
  buyer: string,
  priceCredits: number,
): string {
  const cleanTarget = targetRef.trim();
  const cleanBuyer = buyer.trim();
  if (!cleanTarget || !cleanBuyer || !Number.isFinite(priceCredits) || priceCredits <= 0) {
    return "";
  }
  const priceMinor = Math.max(1, Math.round(priceCredits * 100));
  return `+core/offer ${cleanTarget}=${cleanBuyer} price=${priceMinor}`;
}

/** Wave NZ: Formats `+core/offer <core or ship>=withdraw` to retract a standing private offer. */
export function formatCoreOfferWithdrawCommand(targetRef: string): string {
  const clean = targetRef.trim();
  if (!clean) return "";
  const normalized = /^\d+$/.test(clean) ? `#${clean}` : clean;
  return `+core/offer ${normalized}=withdraw`;
}

function extractCoreRefToken(label: string): string {
  const m = /(#\d+)/.exec(label);
  return m && m[1] ? m[1] : label.trim();
}

/**
 * Wave J: Parses verbatim `+core` & `+core/offers` lines into structured Core Shop state.
 */
export function parseCoreLines(lines: readonly string[]): ParsedCoreDesk {
  const desk: ParsedCoreDesk = {
    hasData: false,
    shopName: null,
    shopLocation: null,
    counterStatus: null,
    emptyDesk: false,
    noOffers: false,
    buyPreview: null,
    fitPreviewText: null,
    sellQuote: null,
    endUserStatus: null,
    offerStatusNotice: null,
    coresInHand: [],
    offers: [],
  };
  const handMap = new Map<string, ParsedCoreInHand>();
  const offerMap = new Map<string, ParsedCoreOffer>();

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      const sm = CORE_SHOP_RE.exec(line);
      if (sm && sm[1] && sm[2]) {
        desk.hasData = true;
        desk.shopName = sm[1].trim();
        desk.shopLocation = sm[2].trim();
        continue;
      }

      const sw = CORE_SHOP_WIRE_RE.exec(line);
      if (sw && sw[1]) {
        desk.hasData = true;
        desk.shopName = sw[1].trim();
        desk.shopLocation = "Wire counter";
        continue;
      }

      const hm = CORE_IN_HAND_RE.exec(line) ?? CORE_DELIVERED_RE.exec(line);
      if (hm && hm[1] && hm[2]) {
        desk.hasData = true;
        desk.emptyDesk = false;
        const label = hm[1].trim();
        const coreRef = extractCoreRefToken(label);
        handMap.set(coreRef.toLowerCase(), { label, coreRef, coreClass: hm[2].toUpperCase() });
        continue;
      }

      if (CORE_NOTHING_RE.test(line)) {
        desk.hasData = true;
        desk.emptyDesk = true;
        continue;
      }

      const wm = CORE_WORKING_RE.exec(line);
      if (wm && wm[1] && wm[2]) {
        desk.hasData = true;
        desk.emptyDesk = false;
        desk.counterStatus = `${wm[1].trim()}: ${wm[2].trim()}`;
        continue;
      }

      const bqm = CORE_BUY_QUEUED_RE.exec(line);
      if (bqm && bqm[1] && bqm[2]) {
        desk.hasData = true;
        desk.emptyDesk = false;
        desk.counterStatus = `Class ${bqm[1].toUpperCase()} core ordered (${bqm[2].trim()})`;
        continue;
      }

      const fqm = CORE_FIT_QUEUED_RE.exec(line);
      if (fqm && fqm[1] && fqm[2] && fqm[3]) {
        desk.hasData = true;
        desk.emptyDesk = false;
        desk.counterStatus = `Fitting ${fqm[2].trim()} to ${fqm[1].trim()} (${fqm[3].trim()})`;
        continue;
      }

      const bpm = CORE_BUY_PREVIEW_RE.exec(line);
      if (bpm && bpm[1] && bpm[2] && bpm[3]) {
        desk.hasData = true;
        desk.buyPreview = {
          coreClass: bpm[1].toUpperCase(),
          priceText: bpm[2].trim(),
          hoursText: bpm[3].trim(),
        };
        continue;
      }

      const fpm = CORE_FIT_PREVIEW_RE.exec(line);
      if (fpm && fpm[1] && fpm[2] && fpm[3] && fpm[4]) {
        desk.hasData = true;
        desk.fitPreviewText = `Fit ${fpm[1].trim()} → ${fpm[2].trim()}: ${fpm[3].trim()} (${fpm[4].trim()} IC hrs)`;
        continue;
      }

      if (CORE_NO_OFFERS_RE.test(line)) {
        desk.hasData = true;
        desk.noOffers = true;
        continue;
      }

      const om = CORE_OFFER_ROW_RE.exec(line);
      if (om && om[1] && om[3] && om[4] && om[5] && om[6]) {
        desk.hasData = true;
        desk.noOffers = false;
        const coreId = om[1].trim();
        const rawWith = (om[2] ?? "").trim();
        const withHull = rawWith.length > 0 ? rawWith.replace(/^[(,\s]+|[)\s]+$/g, "") : null;
        offerMap.set(coreId, {
          coreId,
          withHull,
          seller: om[3].trim(),
          buyer: om[4].trim(),
          priceText: om[5].trim(),
          daysLeft: Number.parseInt(om[6], 10) || 0,
          inspectCommand: `+core/accept #${coreId}`,
          acceptCommand: `+core/accept #${coreId}=go`,
          withdrawCommand: formatCoreOfferWithdrawCommand(coreId),
        });
        continue;
      }

      const sq = CORE_SELL_QUOTE_RE.exec(line);
      if (sq && sq[1] && sq[2]) {
        desk.hasData = true;
        const coreId = sq[2].trim();
        desk.sellQuote = {
          coreId,
          priceText: sq[1].trim(),
          confirmCommand: `+core/sell #${coreId}=go`,
        };
        continue;
      }

      const ss = CORE_SELL_SUBMITTED_RE.exec(line);
      if (ss && ss[1]) {
        desk.hasData = true;
        const coreId = ss[1].trim();
        desk.sellQuote = null;
        desk.counterStatus = `Core #${coreId} handed across the counter for buy-back`;
        handMap.delete(`#${coreId}`.toLowerCase());
        continue;
      }

      const op = CORE_OFFER_POSTED_RE.exec(line);
      if (op && op[1] && op[2] && op[3]) {
        desk.hasData = true;
        desk.offerStatusNotice = `Private offer posted: Core #${op[1].trim()} → ${op[2].trim()} for ${op[3].trim()} (stands 28 days)`;
        continue;
      }

      const ow = CORE_OFFER_WITHDRAWN_RE.exec(line);
      if (ow && ow[1]) {
        desk.hasData = true;
        const coreId = ow[1].trim();
        offerMap.delete(coreId);
        desk.offerStatusNotice = `Private offer on Core #${coreId} withdrawn.`;
        continue;
      }

      const eud = END_USER_DONE_RE.exec(line);
      if (eud && eud[1] && eud[2]) {
        desk.hasData = true;
        desk.endUserStatus = {
          state: "registered",
          accountId: eud[2].trim(),
          feeText: eud[1].trim(),
          detailText: `Registered Class III end user (account #${eud[2].trim()}; ${eud[1].trim()} paid)`,
        };
        continue;
      }

      const eul = END_USER_LISTED_RE.exec(line);
      if (eul && eul[1]) {
        desk.hasData = true;
        desk.endUserStatus = {
          state: "registered",
          accountId: eul[1].trim(),
          feeText: null,
          detailText: `Registered Class III end user (account #${eul[1].trim()})`,
        };
        continue;
      }

      const eus = END_USER_SUSPENDED_RE.exec(line);
      if (eus && eus[1]) {
        desk.hasData = true;
        desk.endUserStatus = {
          state: "suspended",
          accountId: eus[1].trim(),
          feeText: null,
          detailText: `Class III end-user registration suspended (account #${eus[1].trim()})`,
        };
        continue;
      }

      const eup = END_USER_PREVIEW_RE.exec(line);
      if (eup && eup[1]) {
        desk.hasData = true;
        desk.endUserStatus = {
          state: "preview",
          accountId: null,
          feeText: eup[1].trim(),
          detailText: `Class III end-user registration: ${eup[1].trim()} once (+enduser/apply go)`,
        };
        continue;
      }

      const euu = END_USER_UNLISTED_RE.exec(line);
      if (euu && euu[1]) {
        desk.hasData = true;
        desk.endUserStatus = {
          state: "unlisted",
          accountId: null,
          feeText: euu[1].trim(),
          detailText: `Not registered as Class III end user (${euu[1].trim()} one-time Registry fee)`,
        };
        continue;
      }

      if (END_USER_REQUIRED_RE.test(line)) {
        desk.hasData = true;
        desk.endUserStatus = {
          state: "unlisted",
          accountId: null,
          feeText: null,
          detailText: "Class III core requires Registry end-user registration (+enduser/apply)",
        };
      }
    }
  }

  desk.coresInHand = [...handMap.values()];
  desk.offers = [...offerMap.values()];
  return desk;
}

// ── Wave K: Pilot Medical & Condition Strip ──

export type PilotMedicalSeverity =
  | "fit"
  | "injured"
  | "incapacitated"
  | "stranded"
  | "captured"
  | "processing";

export interface ParsedPilotCondition {
  hasStatus: boolean;
  severity: PilotMedicalSeverity;
  badgeLabel: string;
  locationText: string;
  treatmentPort: string | null;
  inMedicalRoom: boolean;
  waitingForBed: boolean;
  treatmentHoursText: string | null;
  needsPortForTreatment: boolean;
  extractionPort: string | null;
  extractionHoursText: string | null;
  canRequestExtract: boolean;
  summaryText: string;
}

/**
 * Wave K: Parses verbatim `+sortie/condition` & medical/extraction tells from `crates/tacsim/src/field/crew.rs`.
 */
export function parsePilotConditionLines(lines: readonly string[]): ParsedPilotCondition {
  const res: ParsedPilotCondition = {
    hasStatus: false,
    severity: "fit",
    badgeLabel: "Fit",
    locationText: "",
    treatmentPort: null,
    inMedicalRoom: false,
    waitingForBed: false,
    treatmentHoursText: null,
    needsPortForTreatment: false,
    extractionPort: null,
    extractionHoursText: null,
    canRequestExtract: false,
    summaryText: "",
  };

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      if (CREW_FIT_CLEAR_RE.test(line) || CREW_FIT_AGAIN_RE.test(line)) {
        res.hasStatus = true;
        res.severity = "fit";
        res.badgeLabel = "Fit";
        res.locationText = "Cleared for duty";
        res.treatmentPort = null;
        res.treatmentHoursText = null;
        res.needsPortForTreatment = false;
        res.extractionPort = null;
        res.extractionHoursText = null;
        res.canRequestExtract = false;
        res.summaryText = line;
        continue;
      }

      const sm = CREW_STATUS_RE.exec(line);
      if (sm && sm[1] && sm[2]) {
        res.hasStatus = true;
        const condWord = sm[1].toLowerCase();
        const clauses = sm[2].split(";").map((c) => c.trim()).filter(Boolean);
        const loc = clauses[0] ?? "";
        res.locationText = loc;
        res.summaryText = line;

        const isStranded = /^stranded\s+on\b/i.test(loc);
        const isCaptured = /^held\s+aboard\b/i.test(loc);
        const isProcessing = /^in\s+processing\b/i.test(loc);

        if (isCaptured) {
          res.severity = "captured";
          res.badgeLabel = "Held Captive";
        } else if (isProcessing) {
          res.severity = "processing";
          res.badgeLabel = "In Processing";
        } else if (condWord === "incapacitated") {
          res.severity = "incapacitated";
          res.badgeLabel = "Incapacitated";
        } else if (isStranded) {
          res.severity = "stranded";
          res.badgeLabel = "Stranded";
        } else if (condWord === "injured") {
          res.severity = "injured";
          res.badgeLabel = "Injured";
        } else {
          res.severity = "fit";
          res.badgeLabel = "Fit";
        }

        res.treatmentPort = null;
        res.inMedicalRoom = false;
        res.waitingForBed = false;
        res.treatmentHoursText = null;
        res.needsPortForTreatment = false;
        res.extractionPort = null;
        res.extractionHoursText = null;

        for (const cl of clauses.slice(1)) {
          const extM = /(?:extraction\s+to|pickup\s+after\s+your\s+ejection,\s*to)\s+(.+?)\s+in\s+about\s+([^\s]+)\s+IC\s+h/i.exec(
            cl,
          );
          if (extM && extM[1] && extM[2]) {
            res.extractionPort = extM[1].trim();
            res.extractionHoursText = `${extM[2].trim()} IC h`;
            continue;
          }
          const trM =
            /under\s+treatment\s+at\s+([^,]+?)(?:'s\s+medical\s+room)?(?:,\s*waiting\s+for\s+a\s+bed)?,\s*fit\s+again\s+in\s+about\s+([^\s]+)\s+IC\s+h/i.exec(
              cl,
            );
          if (trM && trM[1] && trM[2]) {
            res.treatmentPort = trM[1].trim();
            res.inMedicalRoom = /'s\s+medical\s+room/i.test(cl);
            res.waitingForBed = /waiting\s+for\s+a\s+bed/i.test(cl);
            res.treatmentHoursText = `${trM[2].trim()} IC h`;
            continue;
          }
          if (/treatment\s+begins\s+at\s+the\s+next\s+port/i.test(cl)) {
            res.needsPortForTreatment = true;
          }
        }
        res.canRequestExtract =
          (isStranded || condWord === "incapacitated") && !isCaptured && !res.extractionPort;
        continue;
      }

      const tb = CREW_TREAT_BEGUN_RE.exec(line);
      if (tb && tb[1] && tb[2]) {
        res.hasStatus = true;
        res.severity = "injured";
        res.badgeLabel = "In Treatment";
        res.inMedicalRoom = /'s\s+medical\s+room/i.test(tb[1]);
        res.waitingForBed = /every\s+bed\s+in\s+its\s+medical\s+room\s+is\s+taken/i.test(line);
        res.treatmentPort = tb[1].replace(/'s\s+medical\s+room/i, "").trim();
        res.treatmentHoursText = `${tb[2].trim()} IC h`;
        res.locationText = `At ${res.treatmentPort}`;
        res.needsPortForTreatment = false;
        res.canRequestExtract = false;
        res.summaryText = line;
        continue;
      }

      const st = CREW_STRANDED_RE.exec(line);
      if (st && st[1] && st[2]) {
        res.hasStatus = true;
        res.severity = "stranded";
        res.badgeLabel = "Stranded";
        res.locationText = `Stranded on ${st[2].trim()} in #${st[1]}`;
        res.canRequestExtract = true;
        res.summaryText = line;
        continue;
      }

      const inc = CREW_INCAP_RE.exec(line);
      if (inc && inc[1]) {
        res.hasStatus = true;
        res.severity = "incapacitated";
        res.badgeLabel = "Incapacitated";
        res.locationText = `Control section (${inc[1]}) destroyed`;
        res.canRequestExtract = true;
        res.summaryText = line;
        continue;
      }

      const ext = CREW_EXTRACT_TAKEN_RE.exec(line);
      if (ext && ext[1] && ext[2]) {
        res.hasStatus = true;
        res.severity = "stranded";
        res.badgeLabel = "Extracting";
        res.extractionPort = ext[1].trim();
        res.extractionHoursText = `${ext[2].trim()} IC h`;
        res.canRequestExtract = false;
        res.summaryText = line;
        continue;
      }

      const ed = CREW_EXTRACTED_RE.exec(line);
      if (ed && ed[1]) {
        res.hasStatus = true;
        res.severity = "fit";
        res.badgeLabel = "Extracted";
        res.locationText = `At ${ed[1].trim()}`;
        res.extractionPort = null;
        res.extractionHoursText = null;
        res.canRequestExtract = false;
        res.summaryText = line;
      }
    }
  }

  return res;
}

// ── Wave OA: Salvage Claims Desk, Legal Recovery Actions, Retrieval Posting & Restored Hull Dealership ──

export type SalvageContestGround = "" | "recovery" | "procedure" | "right";

export interface ParsedSalvageClaimRow {
  hullId: string;
  hullRef: string;
  hullName: string;
  site: string;
  carrier: string;
  claimStage: "owed" | "filed";
  contractId: string | null;
  windowText: string;
  contestCount: number;
  roles: string[];
  isCustodian: boolean;
  answersForTitle: boolean;
  isLandholder: boolean;
  holdsEvidence: boolean;
}

export interface ParsedRestoredHullListing {
  hullId: string;
  hullRef: string;
  hullName: string;
  house: string;
  port: string;
  priceText: string;
  previewCommand: string;
  buyCommand: string;
}

export interface ParsedSalvageBlackBox {
  hullName: string;
  lines: string;
}

export interface ParsedSalvageBuyPreview {
  house: string;
  hullName: string;
  port: string;
  priceText: string;
}

export interface ParsedSalvageDesk {
  hasData: boolean;
  noClaims: boolean;
  noForSale: boolean;
  claims: ParsedSalvageClaimRow[];
  forSaleHulls: ParsedRestoredHullListing[];
  blackBoxReadout: ParsedSalvageBlackBox | null;
  buyPreview: ParsedSalvageBuyPreview | null;
  latestNotice: string | null;
}

function normalizeSalvageHullRef(raw: string): string {
  const clean = raw.trim();
  if (!clean) return "";
  return /^\d+$/.test(clean) ? `#${clean}` : clean;
}

/** Wave OA: `+salvage/claim <hull> [go]` */
export function formatSalvageClaimCommand(hullRef: string, confirm: boolean): string {
  const ref = normalizeSalvageHullRef(hullRef);
  if (!ref) return "";
  return confirm ? `+salvage/claim ${ref} go` : `+salvage/claim ${ref}`;
}

/** Wave OA: `+salvage/contest <hull>[=recovery|procedure|right] [go]` */
export function formatSalvageContestCommand(
  hullRef: string,
  kind: SalvageContestGround,
  confirm: boolean,
): string {
  const ref = normalizeSalvageHullRef(hullRef);
  if (!ref) return "";
  const suffix = kind ? `=${kind}` : "";
  return confirm ? `+salvage/contest ${ref}${suffix} go` : `+salvage/contest ${ref}${suffix}`;
}

/** Wave OA: `+salvage/inspect <hull>` */
export function formatSalvageInspectCommand(hullRef: string): string {
  const ref = normalizeSalvageHullRef(hullRef);
  return ref ? `+salvage/inspect ${ref}` : "";
}

/** Wave OA: `+salvage/report <hull>=<who> [go]` */
export function formatSalvageReportCommand(
  hullRef: string,
  recipient: string,
  confirm: boolean,
): string {
  const ref = normalizeSalvageHullRef(hullRef);
  const who = recipient.trim();
  if (!ref || !who) return "";
  return confirm ? `+salvage/report ${ref}=${who} go` : `+salvage/report ${ref}=${who}`;
}

/** Wave OA: `+salvage/report <site>[=<who>|#<hull>] registry` */
export function formatSalvageRegistryLogCommand(site: string, filter = ""): string {
  const cleanSite = site.trim();
  if (!cleanSite) return "";
  const cleanFilter = filter.trim();
  return cleanFilter
    ? `+salvage/report ${cleanSite}=${cleanFilter} registry`
    : `+salvage/report ${cleanSite} registry`;
}

/** Wave OA: `+salvage/authorize <hull|site/block>=<who> [until=<sec>] [go]` */
/**
 * The end of a salvage authorization that lasts `days` from now, as the server reads it: UTC seconds for a hull, and
 * IC seconds for a block (`authorize_cmd` in `crates/tacsim/src/surface/claim.rs`). Null when the clock is not known.
 */
export function salvageAuthorityEnd(
  target: string,
  days: number,
  clock: { nowMs: number; icNow: number | null },
): number | null {
  const now = target.includes("/") ? clock.icNow : Math.floor(clock.nowMs / 1_000);
  return now === null ? null : now + Math.round(days * 86_400);
}

export function formatSalvageAuthorizeCommand(
  targetRef: string,
  who: string,
  untilSec: number | null,
  confirm: boolean,
): string {
  const cleanTarget = targetRef.trim();
  const cleanWho = who.trim();
  if (!cleanTarget || !cleanWho) return "";
  const target = /^\d+$/.test(cleanTarget) ? `#${cleanTarget}` : cleanTarget;
  const untilPart =
    untilSec !== null && Number.isFinite(untilSec) && Math.trunc(untilSec) > 0
      ? ` until=${Math.trunc(untilSec)}`
      : "";
  return confirm
    ? `+salvage/authorize ${target}=${cleanWho}${untilPart} go`
    : `+salvage/authorize ${target}=${cleanWho}${untilPart}`;
}

/** Wave OA: `+salvage/ask <site>/<block> [go]` */
export function formatSalvageAskConsentCommand(siteBlock: string, confirm: boolean): string {
  const clean = siteBlock.trim();
  if (!clean || !clean.includes("/")) return "";
  return confirm ? `+salvage/ask ${clean} go` : `+salvage/ask ${clean}`;
}

/** Wave OA: `+salvage/refuse <site>/<block>=<who> [go]` */
export function formatSalvageRefuseConsentCommand(
  siteBlock: string,
  who: string,
  confirm: boolean,
): string {
  const cleanBlock = siteBlock.trim();
  const cleanWho = who.trim();
  if (!cleanBlock || !cleanBlock.includes("/") || !cleanWho) return "";
  return confirm
    ? `+salvage/refuse ${cleanBlock}=${cleanWho} go`
    : `+salvage/refuse ${cleanBlock}=${cleanWho}`;
}

/** Wave OA: `+salvage/retrieve <hull>[=<port>] [fee=<cr>] [go]` (`fee=` in whole credits per `retrieval.rs:1028`). */
export function formatSalvageRetrieveCommand(
  hullRef: string,
  destPort: string,
  feeCredits: number | null,
  confirm: boolean,
): string {
  const ref = normalizeSalvageHullRef(hullRef);
  if (!ref) return "";
  const port = destPort.trim();
  const head = port ? `${ref}=${port}` : ref;
  const feePart =
    feeCredits !== null && Number.isFinite(feeCredits) && Math.trunc(feeCredits) > 0
      ? ` fee=${Math.trunc(feeCredits)}`
      : "";
  return confirm ? `+salvage/retrieve ${head}${feePart} go` : `+salvage/retrieve ${head}${feePart}`;
}

/** Wave OA: `+salvage/buy <hull> [go]` */
export function formatSalvageBuyCommand(hullRef: string, confirm: boolean): string {
  const ref = normalizeSalvageHullRef(hullRef);
  if (!ref) return "";
  return confirm ? `+salvage/buy ${ref} go` : `+salvage/buy ${ref}`;
}
const SALVAGE_FILED_STAGE_RE =
  /^filed\s+as\s+contract\s+#(\d+),\s*(.+?),\s*(\d+)\s+contest\(s\)$/i;

/** Wave OA: Parses `+salvage`, `+salvage/forsale`, `+salvage/inspect`, and recovery house sale/legal prose. */
export function parseSalvageDeskLines(lines: readonly string[]): ParsedSalvageDesk {
  const desk: ParsedSalvageDesk = {
    hasData: false,
    noClaims: false,
    noForSale: false,
    claims: [],
    forSaleHulls: [],
    blackBoxReadout: null,
    buyPreview: null,
    latestNotice: null,
  };
  const claimMap = new Map<string, ParsedSalvageClaimRow>();
  const hullMap = new Map<string, ParsedRestoredHullListing>();

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      if (SALVAGE_NO_CLAIMS_RE.test(line)) {
        desk.hasData = true;
        desk.noClaims = true;
        claimMap.clear();
        continue;
      }

      if (SALVAGE_FORSALE_HEAD_RE.test(line)) {
        desk.hasData = true;
        desk.noForSale = false;
        hullMap.clear();
        continue;
      }

      if (SALVAGE_NONE_FORSALE_RE.test(line)) {
        desk.hasData = true;
        desk.noForSale = true;
        hullMap.clear();
        continue;
      }

      const cm = SALVAGE_CLAIM_ROW_RE.exec(line);
      if (cm && cm[1] && cm[2] && cm[3] && cm[4] && cm[5] && cm[6]) {
        desk.hasData = true;
        desk.noClaims = false;
        const hullId = cm[1].trim();
        const rawStage = cm[5].trim();
        const fm = SALVAGE_FILED_STAGE_RE.exec(rawStage);
        const roles = cm[6]
          .split(",")
          .map((r) => r.trim())
          .filter(Boolean);
        const lowRoles = roles.map((r) => r.toLowerCase());
        claimMap.set(hullId, {
          hullId,
          hullRef: `#${hullId}`,
          hullName: cm[2].trim(),
          site: cm[3].trim(),
          carrier: cm[4].trim(),
          claimStage: fm ? "filed" : "owed",
          contractId: fm && fm[1] ? fm[1].trim() : null,
          windowText: fm && fm[2] ? fm[2].trim() : rawStage,
          contestCount: fm && fm[3] ? Number.parseInt(fm[3], 10) || 0 : 0,
          roles,
          isCustodian: lowRoles.includes("custodian"),
          answersForTitle: lowRoles.some((r) => r.includes("answers for the title")),
          isLandholder: lowRoles.includes("landholder"),
          holdsEvidence: lowRoles.some((r) => r.includes("evidence")),
        });
        continue;
      }

      const fsm = SALVAGE_FORSALE_ROW_RE.exec(line);
      if (fsm && fsm[1] && fsm[2] && fsm[3] && fsm[4] && fsm[5]) {
        desk.hasData = true;
        desk.noForSale = false;
        const hullId = fsm[1].trim();
        hullMap.set(hullId, {
          hullId,
          hullRef: `#${hullId}`,
          hullName: fsm[2].trim(),
          house: fsm[3].trim(),
          port: fsm[4].trim(),
          priceText: fsm[5].trim(),
          previewCommand: `+salvage/buy #${hullId}`,
          buyCommand: `+salvage/buy #${hullId} go`,
        });
        continue;
      }

      const bpm = SALVAGE_BUY_PREVIEW_RE.exec(line);
      if (bpm && bpm[1] && bpm[2] && bpm[3] && bpm[4]) {
        desk.hasData = true;
        desk.buyPreview = {
          house: bpm[1].trim(),
          hullName: bpm[2].trim(),
          port: bpm[3].trim(),
          priceText: bpm[4].trim(),
        };
        desk.latestNotice = line;
        continue;
      }

      if (SALVAGE_BUY_FILED_RE.test(line)) {
        desk.hasData = true;
        desk.buyPreview = null;
        desk.latestNotice = line;
        continue;
      }

      const im = SALVAGE_INSPECTED_RE.exec(line);
      if (im && im[1] && im[2]) {
        desk.hasData = true;
        desk.blackBoxReadout = {
          hullName: im[1].trim(),
          lines: im[2].trim(),
        };
        desk.latestNotice = line;
        continue;
      }

      if (SALVAGE_NOTICE_RE.test(line)) {
        desk.hasData = true;
        desk.latestNotice = line;
      }
    }
  }

  desk.claims = [...claimMap.values()];
  desk.forSaleHulls = [...hullMap.values()];
  return desk;
}

// ---- Wave OE: Org Treasury, Escrow Holds, Obligations & Bilateral Contracts Governance ----

/**
 * Converts a player-entered whole/decimal credit amount into integer minor units (centicredits)
 * expected by `mush-economy::commands::parse_amount` (`@econ/pay`, `@hold/place`, `@hold/capture`).
 */
export function creditsToMinorInt(credits: number): number {
  if (!Number.isFinite(credits) || credits <= 0) return 0;
  return Math.round(credits * 100);
}

function normalizeNumericIdToken(raw: string | number | null | undefined): string {
  const digits = String(raw ?? "").trim().replace(/^#/, "");
  return /^\d+$/.test(digits) && Number(digits) > 0 ? digits : "";
}

export function formatAccountListCommand(): string {
  return "@account/list";
}

export function formatAccountShowCommand(accountId: string | number | null | undefined): string | null {
  const id = normalizeNumericIdToken(accountId);
  return id ? `@account/show #${id}` : null;
}

export function formatEconPayCommand(
  fromAccountId: string | number | null | undefined,
  toAccountId: string | number | null | undefined,
  credits: number,
  assetObjId?: string | number | null,
): string | null {
  const from = normalizeNumericIdToken(fromAccountId);
  const to = normalizeNumericIdToken(toAccountId);
  const minor = creditsToMinorInt(credits);
  if (!from || !to || minor <= 0) return null;
  let cmd = `@econ/pay #${from}=#${to} ${minor}`;
  const asset = normalizeNumericIdToken(assetObjId);
  if (asset) cmd += ` asset=#${asset}`;
  return cmd;
}

export function formatEconHistoryCommand(
  accountId: string | number | null | undefined,
  count?: number | null,
): string | null {
  const id = normalizeNumericIdToken(accountId);
  if (!id) return null;
  const n =
    typeof count === "number" && Number.isFinite(count) && Math.trunc(count) > 0
      ? Math.max(1, Math.min(20, Math.trunc(count)))
      : 0;
  return n > 0 ? `@econ/history #${id} ${n}` : `@econ/history #${id}`;
}

export function formatEconApprovalsCommand(): string {
  return "@econ/approvals";
}

export function formatEconApprovalDecisionCommand(
  requestId: string | number | null | undefined,
  approve: boolean,
): string | null {
  const id = normalizeNumericIdToken(requestId);
  if (!id) return null;
  return approve ? `@econ/approve #${id}` : `@econ/deny #${id}`;
}

export function formatHoldListCommand(accountId?: string | number | null): string {
  const id = normalizeNumericIdToken(accountId);
  return id ? `@hold/list account=#${id}` : "@hold/list";
}

export function formatHoldShowCommand(holdId: string | number | null | undefined): string | null {
  const id = normalizeNumericIdToken(holdId);
  return id ? `@hold/show #${id}` : null;
}

export function formatHoldPlaceCommand(
  accountId: string | number | null | undefined,
  credits: number,
  forPrincipal?: string | null,
  expiresToken?: string | null,
  reason?: string | null,
): string | null {
  const id = normalizeNumericIdToken(accountId);
  const minor = creditsToMinorInt(credits);
  if (!id || minor <= 0) return null;
  let cmd = `@hold/place #${id}=${minor}`;
  const fp = (forPrincipal ?? "").trim();
  if (fp && /^(?:#\d+|org:[A-Za-z0-9_.-]+|sys:[A-Za-z0-9_.-]+)$/.test(fp)) {
    cmd += ` for=${fp}`;
  }
  const exp = (expiresToken ?? "").trim();
  if (exp && /^(?:ic:)?[1-9]\d*$/.test(exp)) {
    cmd += ` expires=${exp}`;
  }
  const cleanReason = (reason ?? "").replace(/[\r\n]+/g, " ").trim().slice(0, 80);
  if (cleanReason) cmd += ` ${cleanReason}`;
  return cmd;
}

export function formatHoldReleaseCommand(holdId: string | number | null | undefined): string | null {
  const id = normalizeNumericIdToken(holdId);
  return id ? `@hold/release #${id}` : null;
}

export function formatHoldCaptureCommand(
  holdId: string | number | null | undefined,
  toAccountId: string | number | null | undefined,
  credits: number,
): string | null {
  const id = normalizeNumericIdToken(holdId);
  const to = normalizeNumericIdToken(toAccountId);
  const minor = creditsToMinorInt(credits);
  if (!id || !to || minor <= 0) return null;
  return `@hold/capture #${id}=#${to} ${minor}`;
}

export function formatObligationListCommand(): string {
  return "@obligation/list";
}

export type ObligationDeskAction = "show" | "cancel" | "advance" | "reinstate";

export function formatObligationActionCommand(
  obligationId: string | number | null | undefined,
  action: ObligationDeskAction,
): string | null {
  const id = normalizeNumericIdToken(obligationId);
  if (!id) return null;
  return `@obligation/${action} #${id}`;
}

export function formatContractListCommand(): string {
  return "@contract/list";
}

export type ContractDeskAction =
  | "show"
  | "accept"
  | "dispute"
  | "cancel"
  | "agree_settle"
  | "agree_refund"
  | "attest";

export function formatContractActionCommand(
  contractId: string | number | null | undefined,
  action: ContractDeskAction,
  conditionIndex?: number | null,
): string | null {
  const id = normalizeNumericIdToken(contractId);
  if (!id) return null;
  if (action === "agree_settle") return `@contract/agree #${id}=settle`;
  if (action === "agree_refund") return `@contract/agree #${id}=refund`;
  if (action === "attest") {
    // `@contract/show` numbers the conditions from 0.
    if (typeof conditionIndex !== "number" || !Number.isFinite(conditionIndex) || conditionIndex < 0) return null;
    return `@contract/attest #${id}=${Math.trunc(conditionIndex)}`;
  }
  return `@contract/${action} #${id}`;
}

export interface ParsedTreasuryAccountRow {
  id: string;
  name: string;
  instrument: string;
  balanceText: string;
  status: string;
  hasApprovalRule: boolean;
  showCommand: string;
  historyCommand: string;
  holdsCommand: string;
}

export interface ParsedTreasuryApprovalRow {
  id: string;
  requester: string;
  approvalCount: number;
  accountsText: string;
  isYours: boolean;
  alreadyApproved: boolean;
  /** Four-eyes rule: actor cannot approve their own request or approve twice. */
  canDecide: boolean;
  approveCommand: string;
  denyCommand: string;
}

export interface ParsedTreasuryHoldRow {
  id: string;
  accountText: string;
  amountText: string;
  status: string;
  isActive: boolean;
  showCommand: string;
  releaseCommand: string;
}

export interface ParsedTreasuryObligationRow {
  id: string;
  debitAccount: string;
  creditAccount: string;
  amountText: string;
  status: string;
  isDelinquent: boolean;
  showCommand: string;
  advanceCommand: string;
  reinstateCommand: string;
  cancelCommand: string;
}

export interface ParsedTreasuryContractRow {
  id: string;
  name: string;
  state: string;
  partyCount: number | null;
  isNotice: boolean;
  showCommand: string;
  acceptCommand: string;
  disputeCommand: string;
  agreeSettleCommand: string;
  agreeRefundCommand: string;
  cancelCommand: string;
}

export interface ParsedTreasuryGovernanceDesk {
  accounts: ParsedTreasuryAccountRow[];
  approvals: ParsedTreasuryApprovalRow[];
  holds: ParsedTreasuryHoldRow[];
  obligations: ParsedTreasuryObligationRow[];
  contracts: ParsedTreasuryContractRow[];
  /** How many rows of a list the server left out. */
  notShown: Partial<Record<"accounts" | "approvals" | "holds" | "obligations" | "contracts", number>>;
  statusNotices: string[];
  latestNotice: string | null;
  hasData: boolean;
}

export function parseTreasuryGovernanceLines(
  lines: readonly string[],
): ParsedTreasuryGovernanceDesk {
  const accountsById = new Map<string, ParsedTreasuryAccountRow>();
  const approvalsById = new Map<string, ParsedTreasuryApprovalRow>();
  const holdsById = new Map<string, ParsedTreasuryHoldRow>();
  const obligationsById = new Map<string, ParsedTreasuryObligationRow>();
  const contractsById = new Map<string, ParsedTreasuryContractRow>();
  const statusNotices: string[] = [];
  const notShown: ParsedTreasuryGovernanceDesk["notShown"] = {};
  let list: keyof typeof notShown | null = null;

  for (const raw of lines) {
    const s = (raw ?? "").trim();
    if (!s) continue;

    const cut = TREASURY_CUT_RE.exec(s);
    if (cut) {
      if (list) notShown[list] = Number(cut[1]);
      list = null;
      continue;
    }

    if (/^No accounts\.$/i.test(s)) {
      accountsById.clear();
      statusNotices.push(s);
      continue;
    }
    if (/^No approval requests await you\.$/i.test(s)) {
      approvalsById.clear();
      statusNotices.push(s);
      continue;
    }
    if (/^No holds\.$/i.test(s)) {
      holdsById.clear();
      statusNotices.push(s);
      continue;
    }
    if (/^No obligations\.$/i.test(s)) {
      obligationsById.clear();
      statusNotices.push(s);
      continue;
    }
    if (/^No contracts\.$/i.test(s)) {
      contractsById.clear();
      statusNotices.push(s);
      continue;
    }

    const mAcct = s.match(TREASURY_ACCOUNT_ROW_RE);
    if (mAcct) {
      list = "accounts";
      const id = mAcct[1]!;
      accountsById.set(id, {
        id,
        name: mAcct[2]!.trim(),
        instrument: mAcct[3]!.trim(),
        balanceText: mAcct[4]!.trim(),
        status: mAcct[5]!.trim(),
        hasApprovalRule: Boolean(mAcct[6]),
        showCommand: `@account/show #${id}`,
        historyCommand: `@econ/history #${id}`,
        holdsCommand: `@hold/list account=#${id}`,
      });
      continue;
    }

    const mAppr = s.match(TREASURY_APPROVAL_ROW_RE);
    if (mAppr) {
      list = "approvals";
      const id = mAppr[1]!;
      const isYours = /\(yours\)/i.test(s);
      const alreadyApproved = /\[approved\]/i.test(s);
      approvalsById.set(id, {
        id,
        requester: mAppr[2]!.trim(),
        approvalCount: Number.parseInt(mAppr[3]!, 10) || 0,
        accountsText: mAppr[4]!.replace(/\s*\(yours\)|\s*\[approved\]/gi, "").trim(),
        isYours,
        alreadyApproved,
        canDecide: !isYours && !alreadyApproved,
        approveCommand: `@econ/approve #${id}`,
        denyCommand: `@econ/deny #${id}`,
      });
      continue;
    }

    const mHold = s.match(TREASURY_HOLD_ROW_RE);
    if (mHold) {
      list = "holds";
      const id = mHold[1]!;
      const status = mHold[4]!.trim().toLowerCase();
      holdsById.set(id, {
        id,
        accountText: mHold[2]!.trim(),
        amountText: mHold[3]!.trim(),
        status,
        isActive: status === "held",
        showCommand: `@hold/show #${id}`,
        releaseCommand: `@hold/release #${id}`,
      });
      continue;
    }

    const mObl = s.match(TREASURY_OBLIGATION_ROW_RE);
    if (mObl) {
      list = "obligations";
      const id = mObl[1]!;
      const status = mObl[5]!.trim();
      obligationsById.set(id, {
        id,
        debitAccount: mObl[2]!.trim(),
        creditAccount: mObl[3]!.trim(),
        amountText: mObl[4]!.trim(),
        status,
        isDelinquent: /delinquent/i.test(status),
        showCommand: `@obligation/show #${id}`,
        advanceCommand: `@obligation/advance #${id}`,
        reinstateCommand: `@obligation/reinstate #${id}`,
        cancelCommand: `@obligation/cancel #${id}`,
      });
      continue;
    }

    const mCon = s.match(TREASURY_CONTRACT_ROW_RE);
    if (mCon) {
      list = "contracts";
      const id = mCon[1]!;
      const partyCount = mCon[4] ? Number.parseInt(mCon[4], 10) : null;
      contractsById.set(id, {
        id,
        name: mCon[2]!.trim(),
        state: mCon[3]!.trim(),
        partyCount,
        isNotice: partyCount === null,
        showCommand: `@contract/show #${id}`,
        acceptCommand: `@contract/accept #${id}`,
        disputeCommand: `@contract/dispute #${id}`,
        agreeSettleCommand: `@contract/agree #${id}=settle`,
        agreeRefundCommand: `@contract/agree #${id}=refund`,
        cancelCommand: `@contract/cancel #${id}`,
      });
      continue;
    }

    if (TREASURY_EMPTY_OR_NOTICE_RE.test(s)) {
      statusNotices.push(s);
    }
  }

  const accounts = [...accountsById.values()];
  const approvals = [...approvalsById.values()];
  const holds = [...holdsById.values()];
  const obligations = [...obligationsById.values()];
  const contracts = [...contractsById.values()];
  const latestNotice = statusNotices.length > 0 ? statusNotices[statusNotices.length - 1]! : null;
  const hasData =
    accounts.length > 0 ||
    approvals.length > 0 ||
    holds.length > 0 ||
    obligations.length > 0 ||
    contracts.length > 0 ||
    latestNotice !== null;

  return {
    accounts,
    approvals,
    holds,
    obligations,
    contracts,
    notShown,
    statusNotices: statusNotices.slice(-6),
    latestNotice,
    hasData,
  };
}

// ---- Wave OF: Fleet Asset Title/Custody, Vaults & Hull Unit-Grants Console ----

export type AssetStolenVisibility = "public" | "restricted" | "covert";

export type UnitGrantCapability =
  | "operate_crew"
  | "deploy"
  | "command_assigned_ai"
  | "recover_load"
  | "maintain_refit"
  | "transfer_abandon_title";

export const UNIT_GRANT_CAPABILITIES: readonly { id: UnitGrantCapability; label: string }[] = [
  { id: "operate_crew", label: "Operate Crew" },
  { id: "deploy", label: "Deploy Unit" },
  { id: "command_assigned_ai", label: "Command Assigned AI" },
  { id: "recover_load", label: "Recover & Load" },
  { id: "maintain_refit", label: "Maintain & Refit" },
  { id: "transfer_abandon_title", label: "Transfer / Abandon Title" },
];

const SAFE_PRINCIPAL_TOKEN_RE = /^(?:#[1-9]\d*|org:[A-Za-z0-9_.-]+|sys:[A-Za-z0-9_.-]+|[A-Za-z][A-Za-z0-9_.-]{0,47})$/;

function normalizePrincipalToken(raw: string | null | undefined): string {
  const s = (raw ?? "").trim();
  return SAFE_PRINCIPAL_TOKEN_RE.test(s) ? s : "";
}

function normalizeUnitCapability(raw: string | null | undefined): UnitGrantCapability | "" {
  const clean = (raw ?? "").trim().toLowerCase().replace(/^unit\./, "");
  for (const item of UNIT_GRANT_CAPABILITIES) {
    if (item.id === clean) return item.id;
  }
  return "";
}

export function formatAssetListCommand(opts?: {
  owner?: string | null;
  scope?: string | number | null;
  afterId?: string | number | null;
}): string {
  const parts: string[] = ["@asset/list"];
  const owner = normalizePrincipalToken(opts?.owner);
  if (owner) parts.push(`owner=${owner}`);
  const scope = normalizeNumericIdToken(opts?.scope);
  if (scope) parts.push(`scope=${scope}`);
  const after = normalizeNumericIdToken(opts?.afterId);
  if (after) parts.push(`after=#${after}`);
  return parts.join(" ");
}

export function formatAssetShowCommand(objId: string | number | null | undefined): string | null {
  const id = normalizeNumericIdToken(objId);
  return id ? `@asset/show #${id}` : null;
}

export function formatAssetTransferCommand(
  objId: string | number | null | undefined,
  principal: string | null | undefined,
  scopeId?: string | number | null,
): string | null {
  const id = normalizeNumericIdToken(objId);
  const to = normalizePrincipalToken(principal);
  if (!id || !to) return null;
  const scope = normalizeNumericIdToken(scopeId);
  return scope ? `@asset/transfer #${id}=${to} scope=${scope}` : `@asset/transfer #${id}=${to}`;
}

export function formatAssetAssignCommand(
  objId: string | number | null | undefined,
  principal: string | null | undefined,
  purpose?: string | null,
  untilUnix?: number | null,
): string | null {
  const id = normalizeNumericIdToken(objId);
  const to = normalizePrincipalToken(principal);
  if (!id || !to) return null;
  let cmd = `@asset/assign #${id}=${to}`;
  const cleanPurpose = (purpose ?? "").replace(/[\r\n]+/g, " ").trim().slice(0, 64);
  if (cleanPurpose) cmd += ` ${cleanPurpose}`;
  if (typeof untilUnix === "number" && Number.isFinite(untilUnix) && Math.trunc(untilUnix) > 0) {
    cmd += ` until=${Math.trunc(untilUnix)}`;
  }
  return cmd;
}

export function formatAssetUnassignCommand(objId: string | number | null | undefined): string | null {
  const id = normalizeNumericIdToken(objId);
  return id ? `@asset/unassign #${id}` : null;
}

export function formatAssetMaintenanceCommand(
  objId: string | number | null | undefined,
  accountIdOrNone: string | number | null | undefined,
): string | null {
  const id = normalizeNumericIdToken(objId);
  if (!id) return null;
  const raw = String(accountIdOrNone ?? "").trim().toLowerCase();
  if (raw === "none") return `@asset/maintenance #${id}=none`;
  const acct = normalizeNumericIdToken(raw);
  return acct ? `@asset/maintenance #${id}=#${acct}` : null;
}

export function formatAssetStolenCommand(
  objId: string | number | null | undefined,
  visibility: AssetStolenVisibility,
  reason?: string | null,
): string | null {
  const id = normalizeNumericIdToken(objId);
  if (!id) return null;
  if (visibility !== "public" && visibility !== "restricted" && visibility !== "covert") return null;
  const cleanReason = (reason ?? "").replace(/[\r\n]+/g, " ").trim().slice(0, 80);
  return cleanReason ? `@asset/stolen #${id}=${visibility} ${cleanReason}` : `@asset/stolen #${id}=${visibility}`;
}

export function formatAssetReleaseCommand(
  objId: string | number | null | undefined,
  encumbranceIndex: number,
): string | null {
  const id = normalizeNumericIdToken(objId);
  const idx = Number.isFinite(encumbranceIndex) ? Math.trunc(encumbranceIndex) : 0;
  if (!id || idx <= 0) return null;
  return `@asset/release #${id}=${idx}`;
}

export function formatAssetWriteoffCommand(
  objId: string | number | null | undefined,
  reason: string | null | undefined,
): string | null {
  const id = normalizeNumericIdToken(objId);
  const cleanReason = (reason ?? "").replace(/[\r\n]+/g, " ").trim().slice(0, 80);
  if (!id || !cleanReason) return null;
  return `@asset/writeoff #${id}=${cleanReason}`;
}

export function formatVaultListCommand(): string {
  return "@vault/list";
}

export function formatVaultShowCommand(vaultId: string | number | null | undefined): string | null {
  const id = normalizeNumericIdToken(vaultId);
  return id ? `@vault/show #${id}` : null;
}

export function formatVaultDepositCommand(
  objId: string | number | null | undefined,
  vaultId: string | number | null | undefined,
): string | null {
  const obj = normalizeNumericIdToken(objId);
  const v = normalizeNumericIdToken(vaultId);
  if (!obj || !v) return null;
  return `@vault/deposit #${obj}=#${v}`;
}

export function formatVaultWithdrawCommand(
  objId: string | number | null | undefined,
  vaultId: string | number | null | undefined,
  toHere = false,
): string | null {
  const obj = normalizeNumericIdToken(objId);
  const v = normalizeNumericIdToken(vaultId);
  if (!obj || !v) return null;
  return toHere ? `@vault/withdraw #${obj}=#${v} to=here` : `@vault/withdraw #${obj}=#${v}`;
}

export function formatVaultCloseCommand(vaultId: string | number | null | undefined): string | null {
  const v = normalizeNumericIdToken(vaultId);
  return v ? `@vault/close #${v}` : null;
}

export function formatUnitGrantListCommand(afterId?: string | number | null): string {
  const after = normalizeNumericIdToken(afterId);
  return after ? `@unitgrant/list ${after}` : "@unitgrant/list";
}

export function formatUnitGrantCheckCommand(
  unitId: string | number | null | undefined,
  capability: string | null | undefined,
  delegate = false,
): string | null {
  const unit = normalizeNumericIdToken(unitId);
  const cap = normalizeUnitCapability(capability);
  if (!unit || !cap) return null;
  return delegate ? `@unitgrant/check #${unit}=${cap} delegate` : `@unitgrant/check #${unit}=${cap}`;
}

export function formatUnitGrantIssueCommand(
  unitId: string | number | null | undefined,
  granteeCharId: string | number | null | undefined,
  capability: string | null | undefined,
  opts?: {
    delegate?: boolean;
    untilUnix?: number | null;
    parentGrantId?: string | number | null;
    returnOnly?: boolean;
  },
): string | null {
  const unit = normalizeNumericIdToken(unitId);
  const grantee = normalizeNumericIdToken(granteeCharId);
  const cap = normalizeUnitCapability(capability);
  if (!unit || !grantee || !cap) return null;
  const parts: string[] = [`@unitgrant/issue #${unit}=#${grantee}`, cap];
  if (opts?.delegate) parts.push("delegate");
  if (typeof opts?.untilUnix === "number" && Number.isFinite(opts.untilUnix) && Math.trunc(opts.untilUnix) > 0) {
    parts.push(`until=${Math.trunc(opts.untilUnix)}`);
  }
  const parent = normalizeNumericIdToken(opts?.parentGrantId);
  if (parent) parts.push(`parent=${parent}`);
  if (opts?.returnOnly) parts.push("return-only");
  return parts.join(" ");
}

export function formatUnitGrantRevokeCommand(grantId: string | number | null | undefined): string | null {
  const id = normalizeNumericIdToken(grantId);
  return id ? `@unitgrant/revoke ${id}` : null;
}

export interface ParsedFleetAssetRow {
  id: string;
  name: string;
  owner: string;
  lifecycle: string;
  frozen: boolean;
  showCommand: string;
  unassignCommand: string;
}

export interface ParsedFleetAssetDetail {
  id: string;
  titleOwner: string;
  lifecycle: string;
  assignmentText: string;
  encumbranceCount: number;
  stolenText: string | null;
}

export interface ParsedFleetVaultRow {
  id: string;
  name: string;
  owner: string;
  status: string;
  isActive: boolean;
  showCommand: string;
  closeCommand: string;
}

export interface ParsedFleetVaultHeldObject {
  id: string;
  name: string;
  withdrawCommand: string;
  withdrawHereCommand: string;
}

export interface ParsedFleetVaultDetail {
  id: string;
  name: string;
  owner: string;
  status: string;
  backingText: string | null;
  isEmpty: boolean;
  heldObjects: ParsedFleetVaultHeldObject[];
}

export interface ParsedUnitGrantRow {
  id: string;
  grantor: string;
  granteeLabel: string;
  capability: string;
  scopeLabel: string;
  delegable: boolean;
  returnOnly: boolean;
  validUntil: number | null;
  status: string;
  isActive: boolean;
  revokeCommand: string;
}

export interface ParsedFleetCustodyDesk {
  assets: ParsedFleetAssetRow[];
  assetDetail: ParsedFleetAssetDetail | null;
  assetsNextAfter: string | null;
  vaults: ParsedFleetVaultRow[];
  vaultDetail: ParsedFleetVaultDetail | null;
  unitGrants: ParsedUnitGrantRow[];
  grantsNextAfter: string | null;
  permissionCheckNotice: string | null;
  latestNotice: string | null;
  hasData: boolean;
}

function tryParseUnitGrantJson(line: string): ParsedUnitGrantRow | null {
  if (!isUnitGrantJsonLine(line)) return null;
  try {
    const obj = JSON.parse(line) as Record<string, unknown>;
    const rawId = obj.id;
    const id = typeof rawId === "number" && Number.isFinite(rawId) && rawId > 0 ? String(Math.trunc(rawId)) : "";
    const capability = typeof obj.capability === "string" ? obj.capability : "";
    if (!id || !capability) return null;
    const grantor = typeof obj.grantor === "number" ? `#${Math.trunc(obj.grantor)}` : String(obj.grantor ?? "?");

    let granteeLabel = "Unknown";
    const g = obj.grantee as Record<string, unknown> | undefined;
    if (g && typeof g === "object") {
      if (typeof g.Character === "number") {
        granteeLabel = `#${Math.trunc(g.Character)}`;
      } else if (g.Organization && typeof g.Organization === "object") {
        const orgObj = g.Organization as Record<string, unknown>;
        granteeLabel = `org:${String(orgObj.organization ?? "?")} (scope ${String(orgObj.scope ?? "?")})`;
      } else if (g.CurrentLeader && typeof g.CurrentLeader === "object") {
        const mObj = g.CurrentLeader as Record<string, unknown>;
        granteeLabel = `Mission #${String(mObj.mission ?? "?")} Leader`;
      }
    }

    let scopeLabel = "Scope";
    const sc = obj.scope as Record<string, unknown> | undefined;
    if (sc && typeof sc === "object") {
      if (sc.Units && typeof sc.Units === "object") {
        const units = (sc.Units as Record<string, unknown>).units;
        if (Array.isArray(units)) {
          scopeLabel = units.map((u) => `#${String(u)}`).join(", ");
        }
      } else if (sc.OrganizationControlled && typeof sc.OrganizationControlled === "object") {
        const oc = sc.OrganizationControlled as Record<string, unknown>;
        scopeLabel = `org-controlled:${String(oc.organization ?? "?")}`;
      }
    }

    const status = typeof obj.status === "string" ? obj.status.toLowerCase() : "active";
    const delegable = obj.delegable === true;
    const returnOnly = typeof obj.recovery === "string" && obj.recovery.toLowerCase() === "return_only";
    const validUntil = typeof obj.valid_until === "number" && Number.isFinite(obj.valid_until) ? Math.trunc(obj.valid_until) : null;
    return {
      id,
      grantor,
      granteeLabel,
      capability,
      scopeLabel,
      delegable,
      returnOnly,
      validUntil,
      status,
      isActive: status === "active",
      revokeCommand: `@unitgrant/revoke ${id}`,
    };
  } catch {
    return null;
  }
}

export function parseFleetCustodyLines(lines: readonly string[]): ParsedFleetCustodyDesk {
  const assetsById = new Map<string, ParsedFleetAssetRow>();
  const vaultsById = new Map<string, ParsedFleetVaultRow>();
  const grantsById = new Map<string, ParsedUnitGrantRow>();
  let assetDetail: ParsedFleetAssetDetail | null = null;
  let assetsNextAfter: string | null = null;
  let vaultDetail: ParsedFleetVaultDetail | null = null;
  let grantsNextAfter: string | null = null;
  let permissionCheckNotice: string | null = null;
  let latestNotice: string | null = null;

  for (const raw of lines) {
    const s = (raw ?? "").trim();
    if (!s) continue;

    if (/^No assets\.$/i.test(s)) {
      assetsById.clear();
      assetsNextAfter = null;
      latestNotice = s;
      continue;
    }
    if (/^No vaults\.$/i.test(s)) {
      vaultsById.clear();
      latestNotice = s;
      continue;
    }
    if (/^No visible unit grants\.$/i.test(s)) {
      grantsById.clear();
      grantsNextAfter = null;
      latestNotice = s;
      continue;
    }
    if (/^Unit permission is (?:currently allowed|unavailable)\.$/i.test(s)) {
      permissionCheckNotice = s;
      latestNotice = s;
      continue;
    }

    const grant = tryParseUnitGrantJson(s);
    if (grant) {
      grantsById.set(grant.id, grant);
      continue;
    }

    const mGrantMore = s.match(FLEET_GRANT_MORE_RE);
    if (mGrantMore) {
      grantsNextAfter = mGrantMore[1]!;
      continue;
    }

    const mAssetMore = s.match(FLEET_ASSET_MORE_RE);
    if (mAssetMore) {
      assetsNextAfter = mAssetMore[1]!;
      continue;
    }

    const mVaultHead = s.match(FLEET_VAULT_SHOW_HEAD_RE);
    if (mVaultHead) {
      vaultDetail = {
        id: mVaultHead[1]!,
        name: mVaultHead[2]!.trim(),
        owner: mVaultHead[3]!.trim(),
        status: mVaultHead[4]!.trim(),
        backingText: null,
        isEmpty: false,
        heldObjects: [],
      };
      continue;
    }
    if (vaultDetail) {
      const mBack = s.match(FLEET_VAULT_BACKING_RE);
      if (mBack) {
        vaultDetail.backingText = `#${mBack[1]} (${mBack[2]!.trim()})`;
        continue;
      }
      const mHolds = s.match(FLEET_VAULT_HOLDS_RE);
      if (mHolds) {
        const oid = mHolds[1]!;
        vaultDetail.heldObjects.push({
          id: oid,
          name: mHolds[2]!.trim(),
          withdrawCommand: `@vault/withdraw #${oid}=#${vaultDetail.id}`,
          withdrawHereCommand: `@vault/withdraw #${oid}=#${vaultDetail.id} to=here`,
        });
        continue;
      }
      if (/^empty$/i.test(s)) {
        vaultDetail.isEmpty = true;
        continue;
      }
    }

    const mAssetHead = s.match(FLEET_ASSET_SHOW_HEAD_RE);
    if (mAssetHead) {
      assetDetail = {
        id: mAssetHead[1]!,
        titleOwner: mAssetHead[2]!.trim(),
        lifecycle: mAssetHead[3]!.trim(),
        assignmentText: "Unassigned",
        encumbranceCount: 0,
        stolenText: null,
      };
      continue;
    }
    if (assetDetail) {
      const mAssign = s.match(FLEET_ASSET_ASSIGNED_RE);
      if (mAssign) {
        assetDetail.assignmentText = mAssign[2]?.trim()
          ? `${mAssign[1]!.trim()} (${mAssign[2]!.trim()})`
          : mAssign[1]!.trim();
        continue;
      }
      if (/^unassigned$/i.test(s)) {
        assetDetail.assignmentText = "Unassigned";
        continue;
      }
      const mEnc = s.match(FLEET_ASSET_ENC_RE);
      if (mEnc) {
        assetDetail.encumbranceCount = Number.parseInt(mEnc[1]!, 10) || 0;
        continue;
      }
      const mStolen = s.match(FLEET_ASSET_STOLEN_RE);
      if (mStolen) {
        assetDetail.stolenText = mStolen[1]!.trim();
        continue;
      }
    }

    const mVaultRow = s.match(FLEET_VAULT_ROW_RE);
    if (mVaultRow) {
      const id = mVaultRow[1]!;
      const status = mVaultRow[4]!.trim();
      vaultsById.set(id, {
        id,
        name: mVaultRow[2]!.trim(),
        owner: mVaultRow[3]!.trim(),
        status,
        isActive: /active/i.test(status),
        showCommand: `@vault/show #${id}`,
        closeCommand: `@vault/close #${id}`,
      });
      continue;
    }

    const mAssetRow = s.match(FLEET_ASSET_ROW_RE);
    if (mAssetRow) {
      const id = mAssetRow[1]!;
      assetsById.set(id, {
        id,
        name: mAssetRow[2]!.trim(),
        owner: mAssetRow[3]!.trim(),
        lifecycle: mAssetRow[4]!.trim(),
        frozen: Boolean(mAssetRow[5]),
        showCommand: `@asset/show #${id}`,
        unassignCommand: `@asset/unassign #${id}`,
      });
      continue;
    }

    if (FLEET_CUSTODY_NOTICE_RE.test(s)) {
      latestNotice = s;
    }
  }

  const assets = [...assetsById.values()];
  const vaults = [...vaultsById.values()];
  const unitGrants = [...grantsById.values()];
  const hasData =
    assets.length > 0 ||
    vaults.length > 0 ||
    unitGrants.length > 0 ||
    assetDetail !== null ||
    vaultDetail !== null ||
    permissionCheckNotice !== null ||
    latestNotice !== null;

  return {
    assets,
    assetDetail,
    assetsNextAfter,
    vaults,
    vaultDetail,
    unitGrants,
    grantsNextAfter,
    permissionCheckNotice,
    latestNotice,
    hasData,
  };
}

// ---- Wave OI: Wreck Stranded-Lot Salvage Recovery, Inv Reservations/Pool Ledger & Ship-Mind Berth Sealing ----

const INV_LOT_ID_RE = /^(?:lot#)?([0-9a-f]{16})$/i;
const SAFE_ORG_SLUG_RE = /^[A-Za-z0-9][A-Za-z0-9_.-]{0,47}$/;

export function normalizeInventoryLotId(raw: string | null | undefined): string {
  const m = INV_LOT_ID_RE.exec((raw ?? "").trim());
  return m && m[1] ? `lot#${m[1].toLowerCase()}` : "";
}

export function formatInvSalvageStatusCommand(wreckId?: string | number | null): string {
  const id = normalizeNumericIdToken(wreckId);
  return id ? `@salvage/status #${id}` : "@salvage/status";
}

export function formatInvSalvageRecoverCommand(
  wreckId: string | number | null | undefined,
  fromEndpointId: string | number | null | undefined,
  lotId: string | null | undefined,
  toEndpointId: string | number | null | undefined,
): string | null {
  const wreck = normalizeNumericIdToken(wreckId);
  const fromEp = normalizeNumericIdToken(fromEndpointId);
  const lot = normalizeInventoryLotId(lotId);
  const toEp = normalizeNumericIdToken(toEndpointId);
  if (!wreck || !fromEp || !lot || !toEp || fromEp === toEp) return null;
  return `@salvage/recover ${wreck}/${fromEp}/${lot}=${toEp}`;
}

export function formatInvShowCommand(
  endpointId: string | number | null | undefined,
  afterCursor?: string | null,
): string | null {
  const ep = normalizeNumericIdToken(endpointId);
  if (!ep) return null;
  const cur = (afterCursor ?? "").trim().replace(/\s+/g, "");
  return cur ? `@inv/show ${ep} after=${cur}` : `@inv/show ${ep}`;
}

export function formatInvReservationsCommand(
  endpointId: string | number | null | undefined,
  afterCursor?: string | null,
): string | null {
  const ep = normalizeNumericIdToken(endpointId);
  if (!ep) return null;
  const cur = (afterCursor ?? "").trim().replace(/\s+/g, "");
  return cur ? `@inv/reservations ${ep} after=${cur}` : `@inv/reservations ${ep}`;
}

export function formatShipMindStatusCommand(): string {
  return "+ship/mind";
}

export function formatShipMindSealCommand(
  licenseId: string | number | null | undefined,
  orgName?: string | null,
  confirm = false,
): string | null {
  const lic = normalizeNumericIdToken(licenseId);
  if (!lic) return null;
  const parts: string[] = [`+ship/mind filed:${lic}`];
  const org = (orgName ?? "").trim();
  if (org && SAFE_ORG_SLUG_RE.test(org)) parts.push(`org=${org}`);
  if (confirm) parts.push("go");
  return parts.join(" ");
}

export function formatShipMindUnsealCommand(confirm = false): string {
  return confirm ? "+ship/mind off go" : "+ship/mind off";
}

export interface ParsedWreckSalvageSite {
  wreckId: string;
  siteId: string;
  endpointId: string;
  siteToken: string;
  listLotsCommand: string;
}

export interface ParsedInvPoolCommodityRow {
  commodity: string;
  heldReservations: number;
}

export interface ParsedInvReservationRow {
  commodity: string;
  amount: string;
  reservationHex: string;
  state: string;
}

export interface ParsedShipMindStatus {
  state: "unknown" | "none" | "sealed" | "admitting" | "closing" | "unfit" | "no_core" | "refused";
  mindName: string | null;
  hullName: string | null;
  licenseId: string | null;
  coreClass: string | null;
  refitBlocked: boolean;
  summaryText: string;
}

export interface ParsedWreckAndLedgerDesk {
  wreckSites: ParsedWreckSalvageSite[];
  wreckTruncatedNotice: string | null;
  endpointHeader: string | null;
  quarantineReason: string | null;
  poolRows: ParsedInvPoolCommodityRow[];
  poolNextAfter: string | null;
  poolEmpty: boolean;
  reservationsHeader: string | null;
  reservations: ParsedInvReservationRow[];
  reservationsNextAfter: string | null;
  reservationsEmpty: boolean;
  shipMind: ParsedShipMindStatus;
  latestNotice: string | null;
  hasData: boolean;
}

export function parseWreckAndLedgerLines(lines: readonly string[]): ParsedWreckAndLedgerDesk {
  const wreckMap = new Map<string, ParsedWreckSalvageSite>();
  let wreckTruncatedNotice: string | null = null;
  let endpointHeader: string | null = null;
  let quarantineReason: string | null = null;
  const poolRows: ParsedInvPoolCommodityRow[] = [];
  let poolNextAfter: string | null = null;
  let poolEmpty = false;
  let reservationsHeader: string | null = null;
  const reservations: ParsedInvReservationRow[] = [];
  let reservationsNextAfter: string | null = null;
  let reservationsEmpty = false;
  let latestNotice: string | null = null;
  let shipMind: ParsedShipMindStatus = {
    state: "unknown",
    mindName: null,
    hullName: null,
    licenseId: null,
    coreClass: null,
    refitBlocked: false,
    summaryText: "",
  };

  for (const raw of lines) {
    const s = (raw ?? "").trim();
    if (!s) continue;

    if (/^\(nothing to recover\)$/i.test(s)) {
      wreckMap.clear();
      wreckTruncatedNotice = null;
      latestNotice = s;
      continue;
    }

    const mWreck = s.match(WRECK_SITE_RE);
    if (mWreck) {
      const token = mWreck[4]!;
      wreckMap.set(token, {
        wreckId: mWreck[1]!,
        siteId: mWreck[2]!,
        endpointId: mWreck[3]!,
        siteToken: token,
        listLotsCommand: `@inv/lots ${mWreck[3]}`,
      });
      continue;
    }

    if (WRECK_TRUNC_RE.test(s)) {
      wreckTruncatedNotice = s;
      continue;
    }

    const mResHead = s.match(INV_RES_HEAD_RE);
    if (mResHead) {
      reservationsHeader = mResHead[1]!.trim();
      reservations.length = 0;
      reservationsNextAfter = null;
      reservationsEmpty = false;
      continue;
    }
    const mResRow = s.match(INV_RES_ROW_RE);
    if (mResRow) {
      reservations.push({
        commodity: mResRow[1]!,
        amount: mResRow[2]!,
        reservationHex: mResRow[3]!,
        state: mResRow[4]!,
      });
      continue;
    }
    const mContRes = s.match(INV_CONT_RES_RE);
    if (mContRes) {
      reservationsNextAfter = mContRes[1]!;
      continue;
    }

    const mPoolHead = s.match(INV_SHOW_HEAD_RE);
    if (mPoolHead && !s.includes("held reservation")) {
      endpointHeader = `Vault #${mPoolHead[1]} — ${mPoolHead[2]!.trim()}`;
      quarantineReason = null;
      poolRows.length = 0;
      poolNextAfter = null;
      poolEmpty = false;
      continue;
    }
    const mQuar = s.match(INV_QUARANTINE_RE);
    if (mQuar) {
      quarantineReason = mQuar[1]!.trim();
      continue;
    }
    const mPoolRow = s.match(INV_POOL_ROW_RE);
    if (mPoolRow) {
      poolRows.push({
        commodity: mPoolRow[1]!,
        heldReservations: Number.parseInt(mPoolRow[2]!, 10) || 0,
      });
      continue;
    }
    if (/^\(nothing pooled here\)$/i.test(s)) {
      poolEmpty = true;
      continue;
    }
    if (/^\(none\)$/i.test(s) && reservationsHeader !== null) {
      reservationsEmpty = true;
      continue;
    }
    const mContShow = s.match(INV_CONT_SHOW_RE);
    if (mContShow) {
      poolNextAfter = mContShow[1]!;
      continue;
    }

    const mAboard = s.match(SHIP_MIND_ABOARD_RE);
    if (mAboard) {
      shipMind = {
        state: "sealed",
        mindName: mAboard[1]!.trim(),
        hullName: mAboard[2]!.trim(),
        licenseId: mAboard[3]!,
        coreClass: mAboard[4]!.toUpperCase(),
        refitBlocked: true,
        summaryText: `${mAboard[1]!.trim()} (Lic #${mAboard[3]}, Class ${mAboard[4]!.toUpperCase()}) sealed aboard ${mAboard[2]!.trim()}`,
      };
      continue;
    }
    const mSealed = s.match(SHIP_MIND_SEALED_RE);
    if (mSealed) {
      shipMind = {
        state: "sealed",
        mindName: mSealed[1]!.trim(),
        hullName: mSealed[2]!.trim(),
        licenseId: shipMind.licenseId,
        coreClass: mSealed[3]!.toUpperCase(),
        refitBlocked: true,
        summaryText: `${mSealed[1]!.trim()} (Class ${mSealed[3]!.toUpperCase()}) sealed aboard ${mSealed[2]!.trim()}`,
      };
      continue;
    }
    const mAdmit = s.match(SHIP_MIND_ADMITTING_RE);
    if (mAdmit) {
      shipMind = {
        state: "admitting",
        mindName: null,
        hullName: mAdmit[2]!.trim(),
        licenseId: mAdmit[1]!,
        coreClass: null,
        refitBlocked: true,
        summaryText: `Admitting license #${mAdmit[1]} aboard ${mAdmit[2]!.trim()}`,
      };
      continue;
    }
    const mNone = s.match(SHIP_MIND_NONE_RE);
    if (mNone) {
      shipMind = {
        state: "none",
        mindName: null,
        hullName: mNone[1]!.trim(),
        licenseId: null,
        coreClass: null,
        refitBlocked: false,
        summaryText: `No mind sealed aboard ${mNone[1]!.trim()} (house drive ROM default)`,
      };
      continue;
    }
    const mUnsealed = s.match(SHIP_MIND_UNSEALED_RE);
    if (mUnsealed) {
      shipMind = {
        state: "none",
        mindName: null,
        hullName: mUnsealed[1]!.trim(),
        licenseId: null,
        coreClass: null,
        refitBlocked: false,
        summaryText: `Unsealed mind aboard ${mUnsealed[1]!.trim()}`,
      };
      continue;
    }
    const mClosing = s.match(SHIP_MIND_CLOSING_RE);
    if (mClosing) {
      shipMind = {
        state: "closing",
        mindName: null,
        hullName: mClosing[1]!.trim(),
        licenseId: null,
        coreClass: null,
        refitBlocked: true,
        summaryText: `Mind claim closing aboard ${mClosing[1]!.trim()}`,
      };
      continue;
    }
    const mUnfit = s.match(SHIP_MIND_UNFIT_RE);
    if (mUnfit) {
      shipMind = {
        state: "unfit",
        mindName: mUnfit[1]!.trim(),
        hullName: mUnfit[2]!.trim(),
        licenseId: null,
        coreClass: null,
        refitBlocked: true,
        summaryText: `${mUnfit[1]!.trim()} no longer fits ${mUnfit[2]!.trim()} (closing)`,
      };
      continue;
    }
    const mNoCore = s.match(SHIP_MIND_NO_CORE_RE);
    if (mNoCore) {
      shipMind = {
        state: "no_core",
        mindName: null,
        hullName: mNoCore[1]!.trim(),
        licenseId: null,
        coreClass: null,
        refitBlocked: false,
        summaryText: `${mNoCore[1]!.trim()} carries no governed core`,
      };
      continue;
    }
    if (SHIP_MIND_REFUSED_RE.test(s)) {
      shipMind = {
        ...shipMind,
        state: "refused",
        refitBlocked: false,
        summaryText: s,
      };
      latestNotice = s;
      continue;
    }
    const mHolds = s.match(SHIP_MIND_HOLDS_HER_RE);
    if (mHolds) {
      shipMind = {
        ...shipMind,
        state: "sealed",
        hullName: mHolds[1]!.trim(),
        refitBlocked: true,
        summaryText: s,
      };
      latestNotice = s;
      continue;
    }

    if (WRECK_LEDGER_NOTICE_RE.test(s)) {
      latestNotice = s;
    }
  }

  const wreckSites = [...wreckMap.values()];
  const hasData =
    wreckSites.length > 0 ||
    endpointHeader !== null ||
    reservationsHeader !== null ||
    shipMind.state !== "unknown" ||
    latestNotice !== null;

  return {
    wreckSites,
    wreckTruncatedNotice,
    endpointHeader,
    quarantineReason,
    poolRows,
    poolNextAfter,
    poolEmpty,
    reservationsHeader,
    reservations,
    reservationsNextAfter,
    reservationsEmpty,
    shipMind,
    latestNotice,
    hasData,
  };
}

// ---------------------------------------------------------------------------
// Wave OJ: Ship & Rig Autonomy Posture (+ship/posture, +tv/<n> posture),
// Mind-Guided Rig Launch (+tv/<n>/launch mind=<spec> [org=<org>] [go]),
// Internal Bay Hatch & Rig Cab Boarding (+tv/bay, +tv/<n> board|leave,
// +focus, @station/handoff), Occator Operational Loan Permissions
// (+tv/<n>/permissions [go]), and Ship Captives Desk (+ship/captives,
// +ship/release <who>).
// ---------------------------------------------------------------------------

export type AutonomyPostureWord = "return" | "guard" | "hold";
export type AutonomyPostureLabel = "RETURN" | "GUARD" | "HOLD";

export function normalizeAutonomyPostureWord(raw: string | null | undefined): AutonomyPostureWord | null {
  const s = (raw ?? "").trim().toLowerCase();
  if (s === "return" || s === "guard" || s === "hold") return s;
  return null;
}

export function formatShipPostureCommand(posture?: AutonomyPostureWord | string | null): string {
  const word = normalizeAutonomyPostureWord(posture);
  return word ? `+ship/posture ${word}` : "+ship/posture";
}

export function formatTvPostureCommand(
  slot: number,
  posture?: AutonomyPostureWord | string | null,
): string | null {
  const n = normalizeTvSlot(slot);
  if (n === null) return null;
  const word = normalizeAutonomyPostureWord(posture);
  return word ? `+tv/${n} posture ${word}` : `+tv/${n} posture`;
}

export function formatTvPermissionsCommand(slot: number, commit = false): string | null {
  const n = normalizeTvSlot(slot);
  if (n === null) return null;
  return commit ? `+tv/${n}/permissions go` : `+tv/${n}/permissions`;
}

export function formatTvBayAccessCommand(direction: "in" | "out"): string {
  return direction === "out" ? "+tv/bay out" : "+tv/bay in";
}

export function formatTvBoardCommand(slot: number): string | null {
  const n = normalizeTvSlot(slot);
  return n === null ? null : `+tv/${n} board`;
}

export function formatTvLeaveCommand(slot: number): string | null {
  const n = normalizeTvSlot(slot);
  return n === null ? null : `+tv/${n} leave`;
}

export function formatShipCaptivesCommand(): string {
  return "+ship/captives";
}

export function formatShipReleaseCaptiveCommand(target: string): string | null {
  const clean = (target ?? "").trim();
  if (!clean || /[\r\n]/.test(clean)) return null;
  const mId = clean.match(/^#?(\d+)$/);
  if (mId) return `+ship/release #${mId[1]}`;
  if (!/^[A-Za-z0-9._ -]{1,48}$/.test(clean)) return null;
  return `+ship/release ${clean}`;
}

export const formatStationFocusCommand = (unit: string, station: string): string | null =>
  buildStationCommand("+focus", unit, station);

export const formatStationHandoffCommand = (unit: string, station: string): string | null =>
  buildStationCommand("@station/handoff", unit, station);

export interface ParsedShipPostureState {
  unitName: string | null;
  posture: AutonomyPostureLabel | null;
  statusText: string | null;
}

export interface ParsedRigPostureRow {
  slot: number;
  posture: AutonomyPostureLabel;
  delivery: "direct" | "kept" | "relayed" | "jammed";
  statusText: string;
}

export interface ParsedRigLoanRow {
  slot: number;
  grantId: string;
  capability: string;
  allowed: boolean;
  delegable: boolean;
  rawLine: string;
}

export interface ParsedPendingRigLoanOffer {
  slot: number;
  acceptCommand: string;
  text: string;
}

export interface ParsedRigCabConsole {
  slot: number;
  station: string;
  unitId: string;
  focusCommand: string;
  handoffCommand: string;
}

export interface ParsedShipCaptiveRow {
  name: string;
  id: string;
  carrier: string;
  condition: "fit" | "injured" | "incapacitated";
  hoursHeld: number;
  releaseCommand: string;
}

export interface ParsedAutonomyAndCaptivesDesk {
  shipPosture: ParsedShipPostureState;
  rigPostures: ParsedRigPostureRow[];
  rigLoans: ParsedRigLoanRow[];
  pendingLoanOffer: ParsedPendingRigLoanOffer | null;
  activeCabConsole: ParsedRigCabConsole | null;
  bayAccessNotice: string | null;
  captives: ParsedShipCaptiveRow[];
  captivesEmpty: boolean;
  latestNotice: string | null;
  hasData: boolean;
}

export function parseAutonomyAndCaptivesLines(
  lines: readonly string[],
): ParsedAutonomyAndCaptivesDesk {
  let shipPosture: ParsedShipPostureState = {
    unitName: null,
    posture: null,
    statusText: null,
  };
  const rigPostureMap = new Map<number, ParsedRigPostureRow>();
  const rigLoanMap = new Map<string, ParsedRigLoanRow>();
  let pendingLoanOffer: ParsedPendingRigLoanOffer | null = null;
  let activeCabConsole: ParsedRigCabConsole | null = null;
  let bayAccessNotice: string | null = null;
  const captiveMap = new Map<string, ParsedShipCaptiveRow>();
  let captivesEmpty = false;
  let latestNotice: string | null = null;

  for (const raw of lines) {
    const s = (raw ?? "").trim();
    if (!s) continue;

    const mRigHold = s.match(AUTONOMY_RIG_HOLD_RE);
    if (mRigHold) {
      const slot = Number.parseInt(mRigHold[1]!, 10);
      const verb = mRigHold[2]!.toLowerCase();
      const posture = mRigHold[3]!.toUpperCase() as AutonomyPostureLabel;
      rigPostureMap.set(slot, {
        slot,
        posture,
        delivery: verb === "already holds" ? "kept" : "direct",
        statusText: s,
      });
      continue;
    }
    const mRigRelayed = s.match(AUTONOMY_RIG_RELAYED_RE);
    if (mRigRelayed) {
      const slot = Number.parseInt(mRigRelayed[1]!, 10);
      const posture = mRigRelayed[2]!.toUpperCase() as AutonomyPostureLabel;
      rigPostureMap.set(slot, {
        slot,
        posture,
        delivery: "relayed",
        statusText: s,
      });
      latestNotice = s;
      continue;
    }
    const mRigJammed = s.match(AUTONOMY_RIG_JAMMED_RE);
    if (mRigJammed) {
      const slot = Number.parseInt(mRigJammed[1]!, 10);
      const posture = mRigJammed[2]!.toUpperCase() as AutonomyPostureLabel;
      rigPostureMap.set(slot, {
        slot,
        posture,
        delivery: "jammed",
        statusText: s,
      });
      latestNotice = s;
      continue;
    }
    const mShipStatus = s.match(AUTONOMY_SHIP_STATUS_LINE_RE);
    if (mShipStatus) {
      const posture = mShipStatus[1]!.toUpperCase() as AutonomyPostureLabel;
      shipPosture = {
        unitName: shipPosture.unitName,
        posture,
        statusText: s,
      };
      continue;
    }
    const mShipHold = s.match(AUTONOMY_SHIP_HOLD_RE);
    if (mShipHold && !/^Rig\s+\d+$/i.test(mShipHold[1]!.trim())) {
      const posture = mShipHold[3]!.toUpperCase() as AutonomyPostureLabel;
      shipPosture = {
        unitName: mShipHold[1]!.trim(),
        posture,
        statusText: s,
      };
      continue;
    }

    const mLoan = s.match(AUTONOMY_RIG_LOAN_RE);
    if (mLoan) {
      const slot = Number.parseInt(mLoan[1]!, 10);
      const grantId = mLoan[2]!;
      rigLoanMap.set(`${slot}:${grantId}`, {
        slot,
        grantId,
        capability: mLoan[3]!,
        allowed: mLoan[4]!.toLowerCase() === "allowed now",
        delegable: mLoan[5]!.toLowerCase().startsWith("delegable"),
        rawLine: s,
      });
      if (pendingLoanOffer && pendingLoanOffer.slot === slot) {
        pendingLoanOffer = null;
      }
      continue;
    }
    const mLoanOffer = s.match(AUTONOMY_RIG_LOAN_OFFER_RE);
    if (mLoanOffer) {
      const slot = Number.parseInt(mLoanOffer[2]!, 10);
      pendingLoanOffer = {
        slot,
        acceptCommand: `+tv/${slot}/permissions go`,
        text: s,
      };
      latestNotice = s;
      continue;
    }

    const mCab = s.match(AUTONOMY_RIG_CAB_RE);
    if (mCab) {
      const slot = Number.parseInt(mCab[1]!, 10);
      const unitId = mCab[3]!;
      const station = mCab[4]!;
      activeCabConsole = {
        slot,
        station,
        unitId,
        focusCommand: `+focus #${unitId}/${station}`,
        handoffCommand: `@station/handoff #${unitId}/${station}`,
      };
      bayAccessNotice = s;
      continue;
    }
    if (AUTONOMY_BAY_ACCESS_RE.test(s)) {
      bayAccessNotice = s;
      if (/^You step into the vehicle bay and give back your rig billet\.$/i.test(s)) {
        activeCabConsole = null;
      }
      latestNotice = s;
      continue;
    }

    const mCaptive = s.match(AUTONOMY_CAPTIVE_ROW_RE);
    if (mCaptive) {
      const id = mCaptive[2]!;
      captivesEmpty = false;
      captiveMap.set(id, {
        name: mCaptive[1]!.trim(),
        id,
        carrier: mCaptive[3]!.trim(),
        condition: mCaptive[4]!.toLowerCase() as "fit" | "injured" | "incapacitated",
        hoursHeld: Number.parseInt(mCaptive[5]!, 10),
        releaseCommand: `+ship/release #${id}`,
      });
      continue;
    }
    if (AUTONOMY_NO_CAPTIVES_RE.test(s)) {
      captiveMap.clear();
      captivesEmpty = true;
      continue;
    }
    const mReleased = s.match(AUTONOMY_RELEASED_RE);
    if (mReleased) {
      const releasedName = mReleased[1]!.trim().toLowerCase();
      for (const [cid, row] of captiveMap.entries()) {
        if (row.name.toLowerCase() === releasedName) {
          captiveMap.delete(cid);
        }
      }
      latestNotice = s;
      continue;
    }
    if (AUTONOMY_NOTICE_RE.test(s)) {
      latestNotice = s;
    }
  }

  const rigPostures = [...rigPostureMap.values()].sort((a, b) => a.slot - b.slot);
  const rigLoans = [...rigLoanMap.values()].sort(
    (a, b) => a.slot - b.slot || Number(a.grantId) - Number(b.grantId),
  );
  const captives = [...captiveMap.values()].sort((a, b) => Number(a.id) - Number(b.id));
  const hasData =
    shipPosture.posture !== null ||
    rigPostures.length > 0 ||
    rigLoans.length > 0 ||
    pendingLoanOffer !== null ||
    activeCabConsole !== null ||
    bayAccessNotice !== null ||
    captives.length > 0 ||
    captivesEmpty ||
    latestNotice !== null;

  return {
    shipPosture,
    rigPostures,
    rigLoans,
    pendingLoanOffer,
    activeCabConsole,
    bayAccessNotice,
    captives,
    captivesEmpty,
    latestNotice,
    hasData,
  };
}

// ---------------------------------------------------------------------------
// Reading matter of the corridor (`@corridor/show|rules|domain <route>`, `@tacsim/time show`,
// `@tacsim/pack list|show`): the dialog shows the reply as it came.
// ---------------------------------------------------------------------------

export interface ShippedCorridorPreset {
  id: RouteId;
  label: string;
  hazardHint: string;
}

export const SHIPPED_CORRIDOR_PRESETS: readonly ShippedCorridorPreset[] = [
  { id: "ceres_stickney", label: "Ceres -> Stickney (via Kirkwood)", hazardHint: `hazard ${ROUTES.ceres_stickney.hazard} / interdict ${ROUTES.ceres_stickney.interdiction}` },
  { id: "ceres_stickney_direct", label: "Ceres -> Stickney (Direct)", hazardHint: "direct" },
  { id: "stickney_ceres", label: "Stickney -> Ceres (via Kirkwood)", hazardHint: `${ROUTES.stickney_ceres.secs.length} legs` },
  { id: "ceres_aitken", label: "Ceres -> Aitken", hazardHint: "lunar" },
  { id: "aitken_voltaire", label: "Aitken -> Voltaire", hazardHint: "deimos" },
  { id: "aitken_ligeia", label: "Aitken -> Ligeia", hazardHint: "titan" },
  { id: "stickney_isidis", label: "Stickney -> Isidis", hazardHint: "mars drop" },
  { id: "ceres_rheasilvia", label: "Ceres -> Rheasilvia", hazardHint: "vesta" },
  { id: "ceres_commons", label: "Ceres -> Freeport Commons", hazardHint: "surface pad" },
  { id: "ceres_occator", label: "Ceres -> Occator Rim", hazardHint: "surface pad" },
];

const CORRIDOR_ROUTE_ID_RE = /^[A-Za-z0-9][A-Za-z0-9_.:@-]{0,63}$/;
const PACK_ID_REF_RE = /^[A-Za-z0-9][A-Za-z0-9_.:@-]{0,63}$/;

export function formatCorridorShowCommand(routeId: string): string | null {
  const clean = (routeId ?? "").trim();
  if (!clean || !CORRIDOR_ROUTE_ID_RE.test(clean)) return null;
  return `@corridor/show ${clean}`;
}

export function formatCorridorRulesCommand(routeId: string): string | null {
  const clean = (routeId ?? "").trim();
  if (!clean || !CORRIDOR_ROUTE_ID_RE.test(clean)) return null;
  return `@corridor/rules ${clean}`;
}

export function formatCorridorDomainCommand(routeId: string): string | null {
  const clean = (routeId ?? "").trim();
  if (!clean || !CORRIDOR_ROUTE_ID_RE.test(clean)) return null;
  return `@corridor/domain ${clean}`;
}

export function formatWorldTimeShowCommand(): string {
  return "@tacsim/time show";
}

export function formatRulesPackListCommand(): string {
  return "@tacsim/pack list";
}

export function formatRulesPackShowCommand(
  packRef: string,
  cursor?: string | null,
): string | null {
  const clean = (packRef ?? "").trim();
  if (!clean || !PACK_ID_REF_RE.test(clean)) return null;
  const cur = (cursor ?? "").trim();
  if (cur && !PACK_ID_REF_RE.test(cur)) return null;
  return cur ? `@tacsim/pack show ${clean} ${cur}` : `@tacsim/pack show ${clean}`;
}

// ---------------------------------------------------------------------------
// Wave OL: Mind License Marketplace, Renewals, Peer Resale, Charter Trading
// & Counter Publishing (`+minds`, `+minds/next`, `+minds/holdings`,
// `+minds/buy[/pay|/complete|/refund]`, `+minds/renew[/pay|/decline]`,
// `+minds/resell[/accept]`, `+minds/charter[/accept]`, `@mind/publish`,
// `@mind/attest`, `@mind/fork`).
// ---------------------------------------------------------------------------

export type MindPublishForm = "sealed" | "open" | "open-resale";

const MIND_LISTING_CODE_RE = /^[A-Za-z0-9]{8}$/;
const MIND_DECIMAL_ID_RE = /^#?(\d+)$/;
const MIND_ORG_SLUG_RE = /^[A-Za-z0-9][A-Za-z0-9_.-]{0,47}$/;
const MIND_PLAYER_NAME_RE = /^[A-Za-z0-9#*][A-Za-z0-9_ .:#*-]{0,47}$/;
const MIND_DRAFT_NAME_RE = /^[A-Za-z0-9][A-Za-z0-9_ .-]{0,47}$/;

function normalizeMindDecimalId(raw: string | null | undefined): string | null {
  const m = (raw ?? "").trim().match(MIND_DECIMAL_ID_RE);
  if (!m) return null;
  const val = Number.parseInt(m[1]!, 10);
  return Number.isFinite(val) && val > 0 ? m[1]! : null;
}

function normalizeMindListingCode(raw: string | null | undefined): string | null {
  const clean = (raw ?? "").trim();
  return MIND_LISTING_CODE_RE.test(clean) ? clean : null;
}

/**
 * Formats a positive credit amount (`0.01` to `1000000`) for `+minds/resell`
 * and `+minds/charter` (`price=<credits>`).
 */
export function normalizeMindTradePriceCredits(raw: string | number | null | undefined): string | null {
  const str = String(raw ?? "").trim().replace(/cr$/i, "").trim();
  if (!str || !/^\d+(?:\.\d{1,2})?$/.test(str)) return null;
  const num = Number.parseFloat(str);
  if (!Number.isFinite(num) || num < 0.01 || num > 1_000_000) return null;
  return str;
}

function appendOptionalMindOrg(cmd: string, orgName?: string | null): string | null {
  const org = (orgName ?? "").trim();
  if (!org) return cmd;
  if (!MIND_ORG_SLUG_RE.test(org)) return null;
  return `${cmd} org=${org}`;
}

export function formatMindsListCommand(listingCode?: string | null): string {
  const code = normalizeMindListingCode(listingCode);
  return code ? `+minds ${code}` : "+minds";
}

export function formatMindsNextCommand(cursorCode: string): string | null {
  const code = normalizeMindListingCode(cursorCode);
  return code ? `+minds/next ${code}` : null;
}

export function formatMindsHoldingsCommand(
  orgName?: string | null,
  section?: "owner" | "paid" | null,
  cursor?: string | null,
): string | null {
  let cmd = "+minds/holdings";
  if (section && cursor) {
    const cleanCur = cursor.trim();
    if (!cleanCur || /\s/.test(cleanCur)) return null;
    cmd += ` ${section} ${cleanCur}`;
  }
  return appendOptionalMindOrg(cmd, orgName);
}

export function formatMindsBuyStepCommand(
  listingCode: string,
  step: "quote" | "pay" | "complete" | "refund",
  orgName?: string | null,
): string | null {
  const code = normalizeMindListingCode(listingCode);
  if (!code) return null;
  const verb =
    step === "quote"
      ? `+minds/buy ${code}`
      : step === "pay"
        ? `+minds/buy/pay ${code}`
        : step === "complete"
          ? `+minds/buy/complete ${code}`
          : `+minds/buy/refund ${code}`;
  return appendOptionalMindOrg(verb, orgName);
}

export function formatMindsRenewCommand(
  licenseId: string,
  step: "check" | "pay" | "decline" = "check",
  orgName?: string | null,
): string | null {
  const id = normalizeMindDecimalId(licenseId);
  if (!id) return null;
  const verb =
    step === "check"
      ? `+minds/renew ${id}`
      : step === "pay"
        ? `+minds/renew/pay ${id}`
        : `+minds/renew/decline ${id}`;
  return appendOptionalMindOrg(verb, orgName);
}

export function formatMindsResellOfferCommand(
  licenseId: string,
  playerName: string,
  priceCredits: string | number,
): string | null {
  const id = normalizeMindDecimalId(licenseId);
  const player = (playerName ?? "").trim();
  const price = normalizeMindTradePriceCredits(priceCredits);
  if (!id || !price || !player || player.includes("=") || !MIND_PLAYER_NAME_RE.test(player)) {
    return null;
  }
  return `+minds/resell ${id}=${player} price=${price}`;
}

export function formatMindsResellAcceptCommand(
  licenseId: string,
  priceCredits?: string | number | null,
): string | null {
  const id = normalizeMindDecimalId(licenseId);
  if (!id) return null;
  const rawPrice = priceCredits === null || priceCredits === undefined ? "" : String(priceCredits).trim();
  if (!rawPrice) return `+minds/resell/accept ${id}`;
  const price = normalizeMindTradePriceCredits(rawPrice);
  return price ? `+minds/resell/accept ${id} price=${price}` : null;
}

export function formatMindsCharterOfferCommand(
  filedId: string,
  playerName: string,
  priceCredits: string | number,
): string | null {
  const id = normalizeMindDecimalId(filedId);
  const player = (playerName ?? "").trim();
  const price = normalizeMindTradePriceCredits(priceCredits);
  if (!id || !price || !player || player.includes("=") || !MIND_PLAYER_NAME_RE.test(player)) {
    return null;
  }
  return `+minds/charter ${id}=${player} price=${price}`;
}

export function formatMindsCharterAcceptCommand(
  filedId: string,
  priceCredits?: string | number | null,
): string | null {
  const id = normalizeMindDecimalId(filedId);
  if (!id) return null;
  const rawPrice = priceCredits === null || priceCredits === undefined ? "" : String(priceCredits).trim();
  if (!rawPrice) return `+minds/charter/accept ${id}`;
  const price = normalizeMindTradePriceCredits(rawPrice);
  return price ? `+minds/charter/accept ${id} price=${price}` : null;
}

export function formatMindPublishCommand(
  filedId: string,
  form: MindPublishForm,
  royaltyPermille?: number | null,
  transferable = true,
): string | null {
  const id = normalizeMindDecimalId(filedId);
  if (!id) return null;
  if (form !== "sealed" && form !== "open" && form !== "open-resale") return null;
  const parts = [`@mind/publish ${id}`, `form=${form}`];
  const roy = royaltyPermille === null || royaltyPermille === undefined ? 0 : Math.trunc(royaltyPermille);
  if (!Number.isFinite(roy) || roy < 0 || roy > 300) return null;
  if (form === "sealed" && roy !== 0) return null;
  if (form !== "sealed" && roy > 0) parts.push(`royalty=${roy}`);
  if (!transferable) parts.push("transfer=no");
  return parts.join(" ");
}

export function formatMindAttestCommand(filedId: string, orgName?: string | null): string | null {
  const id = normalizeMindDecimalId(filedId);
  if (!id) return null;
  return appendOptionalMindOrg(`@mind/attest ${id}`, orgName);
}

export function formatMindForkCommand(licenseId: string, draftName: string): string | null {
  const id = normalizeMindDecimalId(licenseId);
  const name = (draftName ?? "").trim();
  if (!id || !name || name.includes("=") || !MIND_DRAFT_NAME_RE.test(name)) return null;
  return `@mind/fork ${id}=${name}`;
}

export interface ParsedMindMarketListingRow {
  code: string;
  name: string;
  form: string;
  coreClass: string;
  priceText: string;
  termDays: number;
  graceDays: number;
  flags: string;
  detailCommand: string;
  quoteCommand: string;
}

export interface ParsedMindListingDetail {
  code: string;
  name: string;
  form: string;
  coreClass: string;
  termsText: string | null;
  splitText: string | null;
  quoteState: "none" | "live" | "expired" | "escrow";
  quoteStatusText: string | null;
}

export interface ParsedMindHoldingRow {
  kind: "owner" | "paid";
  id: string;
  lineKind: string;
  name: string;
  form: string | null;
  phaseAndFlags: string;
}

export interface ParsedMindWaitingPurchase {
  code: string;
  completeCommand: string;
  refundCommand: string;
}

export interface ParsedMindRenewalOffer {
  licenseId: string;
  priceText: string;
  termDays: number;
  graceDays: number;
  hoursLeft: number;
  payCommand: string;
  declineCommand: string;
}

export interface ParsedMindPrivateTradeOffer {
  kind: "resale" | "charter";
  subjectId: string;
  priceText: string;
  priceAmountToken: string | null;
  minutesLeft: number;
  acceptCommand: string | null;
}

export interface ParsedMindMarketDesk {
  listings: ParsedMindMarketListingRow[];
  listingsEmpty: boolean;
  listingsNextCode: string | null;
  detail: ParsedMindListingDetail | null;
  holdings: ParsedMindHoldingRow[];
  holdingsEmpty: boolean;
  holdingsMoreCommand: string | null;
  waitingPurchases: ParsedMindWaitingPurchase[];
  renewalOffer: ParsedMindRenewalOffer | null;
  privateTradeOffers: ParsedMindPrivateTradeOffer[];
  latestNotice: string | null;
  hasData: boolean;
}

export function parseMindMarketLines(lines: readonly string[]): ParsedMindMarketDesk {
  const listingMap = new Map<string, ParsedMindMarketListingRow>();
  let listingsEmpty = false;
  let listingsNextCode: string | null = null;
  let detail: ParsedMindListingDetail | null = null;
  const holdingMap = new Map<string, ParsedMindHoldingRow>();
  let holdingsEmpty = false;
  let holdingsMoreCommand: string | null = null;
  const waitingMap = new Map<string, ParsedMindWaitingPurchase>();
  let renewalOffer: ParsedMindRenewalOffer | null = null;
  const tradeOfferMap = new Map<string, ParsedMindPrivateTradeOffer>();
  let latestNotice: string | null = null;

  for (const raw of lines) {
    const s = (raw ?? "").trim();
    if (!s) continue;

    if (/^No minds are for sale at this counter\.$/i.test(s)) {
      listingMap.clear();
      listingsEmpty = true;
      listingsNextCode = null;
      latestNotice = s;
      continue;
    }

    const mRow = s.match(MIND_ROW_RE);
    if (mRow) {
      listingsEmpty = false;
      const code = mRow[1]!;
      listingMap.set(code, {
        code,
        name: mRow[2]!.trim(),
        form: mRow[3]!.toLowerCase(),
        coreClass: mRow[4]!.toUpperCase(),
        priceText: mRow[5]!.trim(),
        termDays: Number.parseInt(mRow[6]!, 10),
        graceDays: Number.parseInt(mRow[7]!, 10),
        flags: (mRow[8] ?? "").trim(),
        detailCommand: `+minds ${code}`,
        quoteCommand: `+minds/buy ${code}`,
      });
      continue;
    }

    const mMore = s.match(MIND_MORE_RE);
    if (mMore) {
      listingsNextCode = mMore[1]!;
      continue;
    }

    const mDetail = s.match(MIND_DETAIL_RE);
    if (mDetail) {
      detail = {
        code: mDetail[1]!,
        name: mDetail[2]!.trim(),
        form: mDetail[3]!.trim(),
        coreClass: mDetail[4]!.toUpperCase(),
        termsText: null,
        splitText: null,
        quoteState: "none",
        quoteStatusText: null,
      };
      continue;
    }

    if (detail && MIND_TERMS_LINE_RE.test(s)) {
      detail.termsText = s;
      continue;
    }
    if (detail && MIND_SPLIT_RE.test(s)) {
      detail.splitText = s;
      continue;
    }

    const mYourQuote = s.match(MIND_YOUR_QUOTE_RE);
    if (mYourQuote) {
      const code = mYourQuote[3]!;
      if (!detail || detail.code !== code) {
        detail = {
          code,
          name: listingMap.get(code)?.name ?? code,
          form: listingMap.get(code)?.form ?? "",
          coreClass: listingMap.get(code)?.coreClass ?? "",
          termsText: null,
          splitText: null,
          quoteState: "live",
          quoteStatusText: s,
        };
      } else {
        detail.quoteState = "live";
        detail.quoteStatusText = s;
      }
      continue;
    }

    const mExpired = s.match(MIND_QUOTE_EXPIRED_RE);
    if (mExpired) {
      const code = mExpired[1]!;
      if (detail && detail.code === code) {
        detail.quoteState = "expired";
        detail.quoteStatusText = s;
      }
      latestNotice = s;
      continue;
    }

    const mEscrow = s.match(MIND_YOUR_ESCROW_RE);
    if (mEscrow) {
      const code = mEscrow[1]!;
      if (!detail || detail.code !== code) {
        detail = {
          code,
          name: listingMap.get(code)?.name ?? code,
          form: listingMap.get(code)?.form ?? "",
          coreClass: listingMap.get(code)?.coreClass ?? "",
          termsText: null,
          splitText: null,
          quoteState: "escrow",
          quoteStatusText: s,
        };
      } else {
        detail.quoteState = "escrow";
        detail.quoteStatusText = s;
      }
      waitingMap.set(code, {
        code,
        completeCommand: `+minds/buy/complete ${code}`,
        refundCommand: `+minds/buy/refund ${code}`,
      });
      continue;
    }

    if (/^You hold no mind licen[cs]es\.$/i.test(s)) {
      holdingMap.clear();
      holdingsEmpty = true;
      latestNotice = s;
      continue;
    }

    const mHoldPaid = s.match(MIND_HOLD_PAID_RE);
    if (mHoldPaid) {
      holdingsEmpty = false;
      const id = mHoldPaid[1]!;
      holdingMap.set(`paid:${id}`, {
        kind: "paid",
        id,
        lineKind: mHoldPaid[2]!,
        name: mHoldPaid[3]!.trim(),
        form: mHoldPaid[4]!.toLowerCase(),
        phaseAndFlags: mHoldPaid[5]!.trim(),
      });
      continue;
    }

    const mHoldOwner = s.match(MIND_HOLD_OWNER_RE);
    if (mHoldOwner) {
      holdingsEmpty = false;
      const id = mHoldOwner[1]!;
      holdingMap.set(`owner:${id}`, {
        kind: "owner",
        id,
        lineKind: mHoldOwner[2]!,
        name: mHoldOwner[3]!.trim(),
        form: null,
        phaseAndFlags: mHoldOwner[4]!.trim(),
      });
      continue;
    }

    const mHoldMore = s.match(MIND_HOLD_MORE_RE);
    if (mHoldMore) {
      holdingsMoreCommand = mHoldMore[1]!.trim();
      continue;
    }

    const mWait = s.match(MIND_HOLD_WAIT_RE);
    if (mWait) {
      const code = mWait[1]!;
      waitingMap.set(code, {
        code,
        completeCommand: `+minds/buy/complete ${code}`,
        refundCommand: `+minds/buy/refund ${code}`,
      });
      continue;
    }

    const mRenewOffer = s.match(MIND_RENEW_OFFER_RE);
    if (mRenewOffer) {
      const lid = mRenewOffer[1]!;
      renewalOffer = {
        licenseId: lid,
        priceText: mRenewOffer[2]!,
        termDays: Number.parseInt(mRenewOffer[3]!, 10),
        graceDays: Number.parseInt(mRenewOffer[4]!, 10),
        hoursLeft: Number.parseInt(mRenewOffer[5]!, 10),
        payCommand: `+minds/renew/pay ${lid}`,
        declineCommand: `+minds/renew/decline ${lid}`,
      };
      latestNotice = s;
      continue;
    }

    const mResale = s.match(MIND_RESALE_OFFER_RE);
    if (mResale) {
      const lid = mResale[1]!;
      tradeOfferMap.set(`resale:${lid}`, {
        kind: "resale",
        subjectId: lid,
        priceText: mResale[2]!.trim(),
        priceAmountToken: null,
        minutesLeft: Number.parseInt(mResale[3]!, 10),
        acceptCommand: null,
      });
      continue;
    }

    const mResaleHow = s.match(MIND_RESALE_ACCEPT_HOW_RE);
    if (mResaleHow) {
      const lid = mResaleHow[2]!;
      const cur = tradeOfferMap.get(`resale:${lid}`);
      if (cur) {
        cur.acceptCommand = mResaleHow[1]!.trim();
        cur.priceAmountToken = mResaleHow[3]!;
      } else {
        tradeOfferMap.set(`resale:${lid}`, {
          kind: "resale",
          subjectId: lid,
          priceText: `${mResaleHow[3]}cr`,
          priceAmountToken: mResaleHow[3]!,
          minutesLeft: 0,
          acceptCommand: mResaleHow[1]!.trim(),
        });
      }
      continue;
    }

    const mCharter = s.match(MIND_CHARTER_OFFER_RE);
    if (mCharter) {
      const fid = mCharter[1]!;
      tradeOfferMap.set(`charter:${fid}`, {
        kind: "charter",
        subjectId: fid,
        priceText: mCharter[2]!.trim(),
        priceAmountToken: null,
        minutesLeft: Number.parseInt(mCharter[3]!, 10),
        acceptCommand: null,
      });
      continue;
    }

    const mCharterHow = s.match(MIND_CHARTER_ACCEPT_HOW_RE);
    if (mCharterHow) {
      const fid = mCharterHow[2]!;
      const cur = tradeOfferMap.get(`charter:${fid}`);
      if (cur) {
        cur.acceptCommand = mCharterHow[1]!.trim();
        cur.priceAmountToken = mCharterHow[3]!;
      } else {
        tradeOfferMap.set(`charter:${fid}`, {
          kind: "charter",
          subjectId: fid,
          priceText: `${mCharterHow[3]}cr`,
          priceAmountToken: mCharterHow[3]!,
          minutesLeft: 0,
          acceptCommand: mCharterHow[1]!.trim(),
        });
      }
      continue;
    }

    if (MIND_MARKET_NOTICE_RE.test(s)) {
      latestNotice = s;
    }
  }

  const listings = [...listingMap.values()];
  const holdings = [...holdingMap.values()];
  const waitingPurchases = [...waitingMap.values()];
  const privateTradeOffers = [...tradeOfferMap.values()];
  const hasData =
    listings.length > 0 ||
    listingsEmpty ||
    detail !== null ||
    holdings.length > 0 ||
    holdingsEmpty ||
    waitingPurchases.length > 0 ||
    renewalOffer !== null ||
    privateTradeOffers.length > 0 ||
    latestNotice !== null;

  return {
    listings,
    listingsEmpty,
    listingsNextCode,
    detail,
    holdings,
    holdingsEmpty,
    holdingsMoreCommand,
    waitingPurchases,
    renewalOffer,
    privateTradeOffers,
    latestNotice,
    hasData,
  };
}

// ---------------------------------------------------------------------------
// Wave OM: Station Billet & Lease Control (`+stations`, `@station/show|release|cancel`).
// ---------------------------------------------------------------------------

export function formatStationsListCommand(): string {
  return "+stations";
}

export function formatStationShowCommand(): string {
  return "@station/show";
}

export const formatStationReleaseCommand = (unit: string, station: string): string | null =>
  buildStationCommand("@station/release", unit, station);

export const formatStationCancelCommand = (unit: string, station: string): string | null =>
  buildStationCommand("@station/cancel", unit, station);

export interface ParsedStationBilletRow {
  unitLabel: string;
  station: string;
  role: string;
  focused: boolean;
  focusCommand: string | null;
  releaseCommand: string | null;
  cancelCommand: string | null;
}

export interface ParsedStationDesk {
  billets: ParsedStationBilletRow[];
  billetsEmpty: boolean;
  drivingStatusText: string | null;
  /** The unit of the station the player drives. A seat of a crew member is left with `+seat/leave`, so it has none. */
  drivingUnit: string | null;
  drivingStation: string | null;
  latestNotice: string | null;
  hasData: boolean;
}

export function parseStationLines(lines: readonly string[]): ParsedStationDesk {
  const billetMap = new Map<string, ParsedStationBilletRow>();
  let billetsEmpty = false;
  let drivingStatusText: string | null = null;
  let drivingUnit: string | null = null;
  let drivingStation: string | null = null;
  let latestNotice: string | null = null;

  for (const raw of lines) {
    const s = (raw ?? "").trim();
    if (!s) continue;

    if (/^You hold no billets\.$/i.test(s)) {
      billetMap.clear();
      billetsEmpty = true;
      continue;
    }

    if (/^You are driving no station\.$/i.test(s)) {
      drivingStatusText = s;
      drivingUnit = null;
      drivingStation = null;
      continue;
    }

    const mDrv = s.match(STATION_DRIVING_RE);
    if (mDrv) {
      drivingStatusText = s;
      drivingStation = mDrv[1]!.trim();
      drivingUnit = /^You are directing /i.test(s) ? null : mDrv[2]!.trim();
      continue;
    }

    const mBillet = s.match(STATION_BILLET_ROW_RE);
    if (mBillet) {
      billetsEmpty = false;
      const unitLabel = mBillet[1]!.trim();
      const station = mBillet[2]!.trim();
      const role = mBillet[3]!.trim();
      // A crew member's seat that the player directs is listed too. It is left with `+seat/leave`.
      const ownBillet = !/^seat: /i.test(role);
      billetMap.set(`${unitLabel}:${station}`, {
        unitLabel,
        station,
        role,
        focused: Boolean(mBillet[4]),
        focusCommand: ownBillet ? formatStationFocusCommand(unitLabel, station) : null,
        releaseCommand: ownBillet ? formatStationReleaseCommand(unitLabel, station) : null,
        cancelCommand: ownBillet ? formatStationCancelCommand(unitLabel, station) : null,
      });
      continue;
    }

    if (STATION_NOTICE_RE.test(s)) {
      latestNotice = s;
    }
  }

  const billets = [...billetMap.values()];
  const hasData =
    billets.length > 0 ||
    billetsEmpty ||
    drivingStatusText !== null ||
    latestNotice !== null;

  return {
    billets,
    billetsEmpty,
    drivingStatusText,
    drivingUnit,
    drivingStation,
    latestNotice,
    hasData,
  };
}

// ---------------------------------------------------------------------------
// Wave ON: Carrier Journeys (@journey/*) & Mind Workshop / Proving / Doctrine (@mind/*)
// ---------------------------------------------------------------------------

export type MindDoctrinePreset =
  | "Line"
  | "Sentry"
  | "Sniper"
  | "Skirmisher"
  | "Hunter"
  | "Rearguard";

export const MIND_DOCTRINE_PRESETS: readonly MindDoctrinePreset[] = [
  "Line",
  "Sentry",
  "Sniper",
  "Skirmisher",
  "Hunter",
  "Rearguard",
];

export type MindLaunchRecipe = "meridiani" | "coprates" | "safe_conduct";

export const MIND_LAUNCH_RECIPES: readonly { id: MindLaunchRecipe; label: string }[] = [
  { id: "meridiani", label: "Meridiani" },
  { id: "coprates", label: "Coprates" },
  { id: "safe_conduct", label: "Safe Conduct" },
];

export type MindProvingScenario = "DUEL" | "MUSTER" | "HOLD";

export const MIND_PROVING_SCENARIOS: readonly MindProvingScenario[] = [
  "DUEL",
  "MUSTER",
  "HOLD",
];

function cleanPositiveIntStr(raw: string | number | null | undefined): string | null {
  const s = String(raw ?? "").trim().replace(/^#/, "");
  if (!/^[1-9]\d*$/.test(s)) return null;
  return s;
}

function quoteMindProveRef(raw: string): string | null {
  const clean = cleanSingleLineToken(raw, 120);
  if (!clean) return null;
  if (/\s|"|\\/.test(clean)) return JSON.stringify(clean);
  return clean;
}

export function formatJourneyListCommand(): string {
  return "@journey";
}

export function formatJourneyShowCommand(carrier: string): string | null {
  const clean = cleanSingleLineToken(carrier, 64);
  if (!clean || /[=]/.test(clean)) return null;
  return `@journey/show ${clean}`;
}

/** An authored route goes by its id alone; the server takes a place list only from staff, for a route of their own. */
export function formatJourneyPlanCommand(
  carrier: string,
  routeId: string,
  legsSpec: string,
): string | null {
  const c = cleanSingleLineToken(carrier, 64);
  const r = cleanSingleLineToken(routeId, 64);
  const l = cleanSingleLineToken(legsSpec, 160);
  if (!c || !r || /[=]/.test(c) || /\s/.test(r)) return null;
  return `@journey/plan ${c}=${r} ${l}`.trimEnd();
}

export function formatMindListCommand(): string {
  return "@mind/list";
}

export function formatMindNewCommand(name: string, fromRef?: string | null): string | null {
  const n = cleanSingleLineToken(name, 64);
  if (!n || /[=@/]/.test(n)) return null;
  const f = cleanSingleLineToken(fromRef, 80);
  if (!f || /[=]/.test(f)) return `@mind/new ${n}`;
  return `@mind/new ${n} FROM ${f}`;
}

export function formatMindLocalcopyCommand(fromRef: string, newName: string): string | null {
  const src = cleanSingleLineToken(fromRef, 80);
  const dst = cleanSingleLineToken(newName, 64);
  if (!src || !dst || /[=]/.test(src) || /[=@/]/.test(dst)) return null;
  return `@mind/localcopy ${src}=${dst}`;
}

export function formatMindRenameCommand(name: string, newName: string): string | null {
  const src = cleanSingleLineToken(name, 64);
  const dst = cleanSingleLineToken(newName, 64);
  if (!src || !dst || /[=@/]/.test(src) || /[=@/]/.test(dst)) return null;
  return `@mind/rename ${src}=${dst}`;
}

export function formatMindRemoveCommand(name: string): string | null {
  const n = cleanSingleLineToken(name, 64);
  if (!n || /[=@/]/.test(n)) return null;
  return `@mind/remove ${n}`;
}

export function formatMindCheckCommand(name: string): string | null {
  const n = cleanSingleLineToken(name, 64);
  if (!n || /[=@/]/.test(n)) return null;
  return `@mind/check ${n}`;
}

export function formatMindSaveCommand(name: string, note: string): string | null {
  const n = cleanSingleLineToken(name, 64);
  const msg = cleanSingleLineToken(note, 120);
  if (!n || !msg || /[=]/.test(n)) return null;
  return `@mind/save ${n}=${msg}`;
}

export function formatMindPruneCommand(limit?: number | string | null): string {
  const n = Number.parseInt(String(limit ?? "").trim(), 10);
  if (!Number.isFinite(n)) return "@mind/prune";
  const clamped = Math.max(1, Math.min(128, Math.trunc(n)));
  return `@mind/prune ${clamped}`;
}

export function formatMindLaunchCommand(recipe: MindLaunchRecipe, name: string): string | null {
  const n = cleanSingleLineToken(name, 64);
  if (!n || /[=@/]/.test(n)) return null;
  return `@mind/launch ${recipe}=${n}`;
}

export function formatMindRateCommand(name: string, rev: string | number): string | null {
  const n = cleanSingleLineToken(name, 64);
  const r = cleanSingleLineToken(String(rev ?? ""), 32);
  if (!n || !r || /[=@/]/.test(n) || /[\s=@/]/.test(r)) return null;
  return `@mind/rate ${n}@${r}`;
}

export function formatMindFileCommand(
  name: string,
  rev: string | number,
  charterName?: string | null,
): string | null {
  const n = cleanSingleLineToken(name, 64);
  const r = cleanSingleLineToken(String(rev ?? ""), 32);
  if (!n || !r || /[=@/]/.test(n) || /[\s=@/]/.test(r)) return null;
  const ch = cleanSingleLineToken(charterName, 80);
  return ch ? `@mind/file ${n}@${r}=${ch}` : `@mind/file ${n}@${r}`;
}

export function formatMindUpdateCommand(
  filedId: string | number,
  name: string,
  rev: string | number,
): string | null {
  const f = cleanPositiveIntStr(filedId);
  const n = cleanSingleLineToken(name, 64);
  const r = cleanSingleLineToken(String(rev ?? ""), 32);
  if (!f || !n || !r || /[=@/]/.test(n) || /[\s=@/]/.test(r)) return null;
  return `@mind/update ${f} ${n}@${r}`;
}

export function formatMindWithdrawCommand(filedId: string | number): string | null {
  const f = cleanPositiveIntStr(filedId);
  return f ? `@mind/withdraw ${f}` : null;
}

export function formatMindClaimCommand(hullsRaw: string, testimony: string): string | null {
  const parts = (hullsRaw ?? "")
    .split(/[\s,]+/)
    .map((tok) => tok.trim().replace(/^#/, ""))
    .filter((tok) => tok.length > 0);
  const uniqueIds: string[] = [];
  for (const part of parts) {
    if (!/^[1-9]\d*$/.test(part)) return null;
    if (!uniqueIds.includes(part)) uniqueIds.push(part);
  }
  const said = cleanSingleLineToken(testimony, 240);
  if (uniqueIds.length === 0 || uniqueIds.length > 8 || !said) return null;
  return `@mind/claim ${uniqueIds.map((id) => `#${id}`).join(" ")} ${said}`;
}

export function formatMindDoctrineCommand(preset?: string | null): string {
  const p = cleanSingleLineToken(preset, 24);
  const match = MIND_DOCTRINE_PRESETS.find((x) => x.toLowerCase() === p.toLowerCase());
  return match ? `@mind/doctrine ${match}` : "@mind/doctrine";
}

export function formatMindProvesCommand(): string {
  return "@mind/proves";
}

export function formatMindProvingCommand(runId: string | number): string | null {
  const id = cleanPositiveIntStr(runId);
  return id ? `@mind/proving ${id}` : null;
}

export function formatMindReportCommand(
  runId: string | number,
  page?: number | null,
): string | null {
  const id = cleanPositiveIntStr(runId);
  if (!id) return null;
  if (page !== undefined && page !== null && Number.isFinite(page)) {
    const p = Math.max(1, Math.trunc(page));
    return `@mind/report ${id} ${p}`;
  }
  return `@mind/report ${id}`;
}

export function formatMindProveCommand(
  candidate: string,
  opponent: string,
  games = 30,
  scenario: MindProvingScenario = "MUSTER",
  teamSize = 1,
  seed?: string | null,
): string | null {
  const left = quoteMindProveRef(candidate);
  const right = quoteMindProveRef(opponent);
  if (!left || !right) return null;
  let g = Math.max(10, Math.min(100, Math.trunc(Number.isFinite(games) ? games : 30)));
  if (g % 2 !== 0) g = Math.min(100, g + 1);
  const sz = Math.max(1, Math.min(6, Math.trunc(Number.isFinite(teamSize) ? teamSize : 1)));
  const seedStr = (seed ?? "").trim();
  if (seedStr) {
    if (!/^\d{1,20}$/.test(seedStr)) return null;
    return `@mind/prove ${left} VS ${right} ${g} ${scenario} ${sz}v${sz} SEED ${seedStr}`;
  }
  return `@mind/prove ${left} VS ${right} ${g} ${scenario} ${sz}v${sz}`;
}

export function formatMindCancelCommand(runId: string | number): string | null {
  const id = cleanPositiveIntStr(runId);
  return id ? `@mind/cancel ${id}` : null;
}

export function formatMindForgetCommand(runId: string | number): string | null {
  const id = cleanPositiveIntStr(runId);
  return id ? `@mind/forget ${id}` : null;
}

// ---------------------------------------------------------------------------
// Wave OO: Sensor Contacts & Traffic (+contacts, +contact, +order/report, @prop/envelopes)
// ---------------------------------------------------------------------------

export interface ParsedSensorContactRow {
  id: string;
  generation: number;
  revision: number;
  state: "held" | "lost";
  age: string;
  band: string;
  source: string;
  inspectCommand: string;
}

export interface ParsedPropEnvelopeRow {
  id: string;
  revision: number;
  state: string;
  hopsText: string | null;
  age: string;
  from: string;
  payload: string | null;
  ackCommand: string | null;
}

export interface ParsedContactsAndTrafficDesk {
  contacts: ParsedSensorContactRow[];
  contactsEmpty: boolean;
  envelopes: ParsedPropEnvelopeRow[];
  envelopesEmpty: boolean;
  olderEnvelopesHidden: number;
  latestNotice: string | null;
  hasData: boolean;
}

export function formatContactsListCommand(): string {
  return "+contacts";
}

export function formatContactInspectCommand(contactIdPrefix: string): string | null {
  const clean = (contactIdPrefix ?? "").trim().toLowerCase();
  if (!/^[0-9a-f]{4,32}$/.test(clean)) return null;
  return `+contact ${clean}`;
}

export function formatOrderReportCommand(
  recipient: string,
  contactIdPrefix: string,
): string | null {
  const rcpt = cleanSingleLineToken(recipient, 64);
  const cid = (contactIdPrefix ?? "").trim().toLowerCase();
  if (!rcpt || /[=]/.test(rcpt) || !/^[0-9a-f]{4,32}$/.test(cid)) return null;
  return `+order/report ${rcpt}=${cid}`;
}

export function formatPropEnvelopesCommand(subject = "me"): string | null {
  const subj = cleanSingleLineToken(subject || "me", 64);
  if (!subj || /[=]/.test(subj)) return null;
  return `@prop/envelopes ${subj}`;
}

export function parseContactsAndTrafficLines(lines: readonly string[]): ParsedContactsAndTrafficDesk {
  const contactMap = new Map<string, ParsedSensorContactRow>();
  let contactsEmpty = false;
  const envMap = new Map<string, ParsedPropEnvelopeRow>();
  let envelopesEmpty = false;
  let olderEnvelopesHidden = 0;
  let latestNotice: string | null = null;

  for (const raw of lines) {
    const s = (raw ?? "").trim();
    if (!s) continue;

    if (/^You hold no contacts\.$/i.test(s)) {
      contactMap.clear();
      contactsEmpty = true;
      latestNotice = s;
      continue;
    }

    if (/^\d+\s+contact\(s\):$/i.test(s)) {
      contactMap.clear();
      contactsEmpty = false;
      continue;
    }

    const mContact = s.match(SENSOR_CONTACT_ROW_RE);
    if (mContact) {
      contactsEmpty = false;
      const id = mContact[1]!.toLowerCase();
      contactMap.set(id, {
        id,
        generation: Number.parseInt(mContact[2]!, 10) || 0,
        revision: Number.parseInt(mContact[3]!, 10) || 0,
        state: mContact[4]!.toLowerCase() === "held" ? "held" : "lost",
        age: mContact[5]!,
        band: mContact[6]!,
        source: mContact[7]!.trim(),
        inspectCommand: `+contact ${id}`,
      });
      continue;
    }

    if (/^No such traffic\.$/i.test(s)) {
      envMap.clear();
      envelopesEmpty = true;
      olderEnvelopesHidden = 0;
      latestNotice = s;
      continue;
    }

    const mEnv = s.match(PROP_ENVELOPE_ROW_RE);
    if (mEnv) {
      envelopesEmpty = false;
      const id = mEnv[1]!;
      const state = mEnv[3]!;
      envMap.set(id, {
        id,
        revision: Number.parseInt(mEnv[2]!, 10) || 0,
        state,
        hopsText: mEnv[4] ?? null,
        age: mEnv[5]!,
        from: mEnv[6]!.trim(),
        payload: mEnv[7] ?? null,
        ackCommand: /^delivered$/i.test(state) ? `+orders/ack ${id}` : null,
      });
      continue;
    }

    const mOld = s.match(PROP_OLDER_HIDDEN_RE);
    if (mOld) {
      olderEnvelopesHidden = Number.parseInt(mOld[1]!, 10) || 0;
      continue;
    }

    if (CONTACTS_TRAFFIC_NOTICE_RE.test(s)) latestNotice = s;
  }

  const contacts = [...contactMap.values()];
  const envelopes = [...envMap.values()];
  const hasData =
    contacts.length > 0 ||
    contactsEmpty ||
    envelopes.length > 0 ||
    envelopesEmpty ||
    latestNotice !== null;

  return {
    contacts,
    contactsEmpty,
    envelopes,
    envelopesEmpty,
    olderEnvelopesHidden,
    latestNotice,
    hasData,
  };
}

// ---------------------------------------------------------------------------
// Wave OP: Declared Operations (@op/*)
// ---------------------------------------------------------------------------

export type OperationTermField =
  | "objective"
  | "objective.kind"
  | "target"
  | "targets"
  | "stake.front"
  | "stake.outcome"
  | "stakes"
  | "bond"
  | "bond.forfeit"
  | "side"
  | "sides"
  | "defender"
  | "defenders"
  | "visibility"
  | "notice"
  | "window";

export const OPERATION_TERM_FIELDS: readonly OperationTermField[] = [
  "objective",
  "objective.kind",
  "target",
  "targets",
  "stake.front",
  "stake.outcome",
  "stakes",
  "bond",
  "bond.forfeit",
  "side",
  "sides",
  "defender",
  "defenders",
  "visibility",
  "notice",
  "window",
];

export interface ParsedCampaignOperationRow {
  id: string;
  declaredBy: string | null;
  windowOpen: string;
  windowClose: string;
  noticeAt: string;
  noticeOnly: boolean;
  state: string | null;
  objective: string | null;
  participantsText: string | null;
  legalTargetsText: string | null;
  stakesCount: number | null;
  bondText: string | null;
  resolvingText: string | null;
  showFullCommand: string;
  activateCommand: string | null;
  concedeCommand: string | null;
}

export interface ParsedCampaignForcesAndOpsDesk {
  operations: ParsedCampaignOperationRow[];
  operationsEmpty: boolean;
  latestDeclaredOpId: string | null;
  latestNotice: string | null;
  hasData: boolean;
}

function normalizeOperationId(raw: string | number | null | undefined): string | null {
  const s = String(raw ?? "")
    .trim()
    .toLowerCase()
    .replace(/^op/, "")
    .replace(/^#/, "");
  return /^[1-9]\d*$/.test(s) ? `op${s}` : null;
}

export function formatOpListCommand(): string {
  return "@op/list";
}

export function formatOpShowCommand(
  opId: string | number,
  verbosity: "brief" | "normal" | "full" = "full",
): string | null {
  const op = normalizeOperationId(opId);
  if (!op) return null;
  if (verbosity === "brief") return `@op/brief ${op}`;
  if (verbosity === "normal") return `@op/show ${op}`;
  return `@op/full ${op}`;
}

export function formatOpDeclareCommand(objectiveSummary: string): string | null {
  const obj = cleanSingleLineToken(objectiveSummary, 160);
  if (!obj || /[=]/.test(obj)) return null;
  return `@op/declare ${obj}`;
}

export function formatOpTermsCommand(
  opId: string | number,
  field: OperationTermField,
  value: string,
): string | null {
  const op = normalizeOperationId(opId);
  const val = cleanSingleLineToken(value, 160);
  if (!op || !val || !OPERATION_TERM_FIELDS.includes(field)) return null;
  return `@op/terms ${op}/${field}=${val}`;
}

export function formatOpActivateCommand(opId: string | number): string | null {
  const op = normalizeOperationId(opId);
  return op ? `@op/activate ${op}` : null;
}

export function formatOpJoinCommand(
  opId: string | number,
  unitId: string,
): string | null {
  const op = normalizeOperationId(opId);
  const u = cleanPositiveIntStr(unitId);
  if (!op || !u) return null;
  return `@op/join ${op}=#${u}`;
}

export function formatOpWithdrawCommand(
  opId: string | number,
  unitId: string | number,
): string | null {
  const op = normalizeOperationId(opId);
  const u = cleanPositiveIntStr(unitId);
  if (!op || !u) return null;
  return `@op/withdraw ${op}=#${u}`;
}

export function formatOpConcedeFailureCommand(opId: string | number): string | null {
  const op = normalizeOperationId(opId);
  return op ? `@op/resolve ${op}=failure` : null;
}

export function parseCampaignForcesAndOpsLines(
  lines: readonly string[],
): ParsedCampaignForcesAndOpsDesk {
  const opMap = new Map<string, ParsedCampaignOperationRow>();
  let operationsEmpty = false;
  let activeOp: ParsedCampaignOperationRow | null = null;
  let latestDeclaredOpId: string | null = null;
  let latestNotice: string | null = null;

  for (const raw of lines) {
    const s = (raw ?? "").trim();
    if (!s) continue;

    if (/^No operations are declared\.$/i.test(s)) {
      opMap.clear();
      operationsEmpty = true;
      activeOp = null;
      latestNotice = s;
      continue;
    }

    const mOpHead = s.match(OP_HEAD_ROW_RE);
    if (mOpHead) {
      operationsEmpty = false;
      const id = mOpHead[1]!.toLowerCase();
      const existing = opMap.get(id);
      const row: ParsedCampaignOperationRow = {
        id,
        declaredBy: mOpHead[2] ?? existing?.declaredBy ?? null,
        windowOpen: mOpHead[3]!,
        windowClose: mOpHead[4]!,
        noticeAt: mOpHead[5]!,
        noticeOnly: false,
        state: existing?.state ?? null,
        objective: existing?.objective ?? null,
        participantsText: existing?.participantsText ?? null,
        legalTargetsText: existing?.legalTargetsText ?? null,
        stakesCount: existing?.stakesCount ?? null,
        bondText: existing?.bondText ?? null,
        resolvingText: existing?.resolvingText ?? null,
        showFullCommand: `@op/full ${id}`,
        activateCommand:
          existing?.state && /^declared$/i.test(existing.state) ? `@op/activate ${id}` : null,
        concedeCommand:
          existing?.state && /^(?:activated|running)$/i.test(existing.state)
            ? `@op/resolve ${id}=failure`
            : null,
      };
      opMap.set(id, row);
      activeOp = row;
      continue;
    }

    const mOpDecl = s.match(OP_DECLARED_RECEIPT_RE);
    if (mOpDecl) {
      latestDeclaredOpId = mOpDecl[1]!.toLowerCase();
      latestNotice = s;
      continue;
    }

    if (OP_NOTICE_ONLY_RE.test(s) && activeOp) {
      activeOp.noticeOnly = true;
      continue;
    }

    const mOpState = s.match(OP_STATE_ROW_RE);
    if (mOpState && activeOp) {
      const st = mOpState[1]!.trim();
      activeOp.state = st;
      activeOp.activateCommand = /^declared\b/i.test(st) ? `@op/activate ${activeOp.id}` : null;
      activeOp.concedeCommand = /^(?:activated|running)\b/i.test(st)
        ? `@op/resolve ${activeOp.id}=failure`
        : null;
      continue;
    }

    const mOpObj = s.match(OP_OBJECTIVE_ROW_RE);
    if (mOpObj && activeOp) {
      activeOp.objective = mOpObj[1]!.trim();
      continue;
    }

    const mOpPart = s.match(OP_PARTICIPANTS_ROW_RE);
    if (mOpPart && activeOp) {
      activeOp.participantsText = mOpPart[1]!.trim();
      continue;
    }

    const mOpTgt = s.match(OP_LEGAL_TARGETS_ROW_RE);
    if (mOpTgt && activeOp) {
      activeOp.legalTargetsText = mOpTgt[1]!.trim();
      continue;
    }

    const mOpStakes = s.match(OP_STAKES_ROW_RE);
    if (mOpStakes && activeOp) {
      activeOp.stakesCount = Number.parseInt(mOpStakes[1]!, 10) || 0;
      continue;
    }

    const mOpBond = s.match(OP_BOND_ROW_RE);
    if (mOpBond && activeOp) {
      activeOp.bondText = mOpBond[1]!.trim();
      continue;
    }

    const mOpRes = s.match(OP_RESOLVING_ROW_RE);
    if (mOpRes && activeOp) {
      activeOp.resolvingText = mOpRes[1]!.trim();
      continue;
    }

    if (CAMPAIGN_FORCES_OPS_NOTICE_RE.test(s)) {
      latestNotice = s;
    }
  }

  const operations = [...opMap.values()];
  const hasData =
    operations.length > 0 ||
    operationsEmpty ||
    latestDeclaredOpId !== null ||
    latestNotice !== null;

  return {
    operations,
    operationsEmpty,
    latestDeclaredOpId,
    latestNotice,
    hasData,
  };
}

// ---------------------------------------------------------------------------
// Wave OQ: Live Refining Profit Analyzer ("Smelt vs Sell Raw"),
//          Corridor Hazard-Adjusted Trade Advisor, & Bay Battle-Damage Triage Presets
// ---------------------------------------------------------------------------

export interface TradeAnalyzerListingLike {
  listingId?: number;
  goodId: string;
  itemName?: string;
  quantity: number;
  unitPriceMinor: number;
  funded?: boolean;
  /** A player's own bid takes goods from a locker; a port house's takes them from a docked hold only. */
  isPersonal?: boolean;
}

export interface TradeAnalyzerBulletinQuoteLike {
  venue: string;
  portId: string;
  portName: string;
  bestBidMinor: number | null;
  /** Units wanted at `bestBidMinor`. */
  bidQty: number;
  bestAskMinor: number | null;
  /** Units on offer at `bestAskMinor`. */
  askQty: number;
  isCurrentPort: boolean;
}

export interface TradeAnalyzerCargoLike {
  good: string;
  qty: number;
  /** The loose units: 0 for a part and for a sealed lot. */
  movableQty?: number;
  unitMassKg?: number;
  unitVolumeL?: number;
  /** The price that the Co-op's share is reckoned from, where the server sends one. */
  referenceMinor?: number;
}

export interface TradeAnalyzerSnapshotLike {
  venueId?: string | null;
  portName?: string | null;
  hullId?: string | null;
  hullClass?: string | null;
  /** The ship's unit id, such as `tacsim.unit.dray_p`. */
  hullUnit?: string | null;
  hullDocked?: boolean;
  /** The port entry where the ship is docked, such as `ceres_port`. */
  hullPort?: string | null;
  /** The venue words this port clears a ship for, from the sky chart. None while the chart is of another port. */
  clearedVenues?: readonly string[] | null;
  creditsMinor?: number;
  /** False until the server has sent a balance: `creditsMinor` then says nothing. */
  hasCreditBalance?: boolean;
  asks?: readonly TradeAnalyzerListingLike[];
  bids?: readonly TradeAnalyzerListingLike[];
  stowage?: {
    vaultId?: number | null;
    /** The ship is the Co-op's, so a sale from her hold pays its share. */
    charterLocked?: boolean;
    cargoKg?: number;
    cargoMaxKg?: number;
    cargoL?: number;
    cargoMaxL?: number;
    propellantKg?: number;
    propellantMaxKg?: number;
    provisionsCrewDays?: number;
    provisionsMaxCrewDays?: number;
    cargoLines?: readonly TradeAnalyzerCargoLike[];
    supplyLines?: readonly TradeAnalyzerCargoLike[];
  } | null;
  locker?: {
    open?: boolean;
    vaultId?: number | null;
    massKg?: number;
    massLimitKg?: number;
    volumeL?: number;
    volumeLimitL?: number;
    rateMinor?: number;
    arrearsMinor?: number;
    items?: readonly TradeAnalyzerCargoLike[];
  } | null;
  marketBulletins?: {
    byGood?: Record<string, readonly TradeAnalyzerBulletinQuoteLike[]>;
  } | null;
}

export interface RefiningChainIngredient {
  good: string;
  qty: number;
}

export interface RefiningChainDef {
  id: string;
  label: string;
  inputs: readonly RefiningChainIngredient[];
  outputGood: string;
  outputQty: number;
  workUnits: number;
}

export const REFINING_CHAINS: readonly RefiningChainDef[] = (
  ["metals", "volatiles", "carbon_feedstock", "structural_alloys", "fittings"] as const
).map((id) => {
  const { label, inputs, output, output_qty, work_units } = RECIPES[id];
  return { id, label, inputs, outputGood: output, outputQty: output_qty, workUnits: work_units };
});

/** `ask_fee`: the works's product sells for more than its inputs, and the fee decides what is left. */
export type RefiningVerdict = "ask_fee" | "sell_raw" | "no_quote";

export interface RefiningMarginRow {
  recipeId: string;
  label: string;
  inputsSummary: string;
  outputSummary: string;
  workUnits: number;
  stowedBatches: number;
  sellRawValueMinor: number | null;
  buyInputCostMinor: number | null;
  outputValueMinor: number | null;
  bestOutputPort: string | null;
  smeltVsRawDeltaMinor: number | null;
  buyAndSmeltDeltaMinor: number | null;
  valuePerWorkUnitMinor: number | null;
  verdict: RefiningVerdict;
  recommendedBatches: number;
  quoteCommand: string;
  orderCommand: string;
}

function normalizeGoodSlug(raw: string | null | undefined): string {
  return (raw ?? "")
    .trim()
    .toLowerCase()
    .replace(/[\s-]+/g, "_");
}

/** The units of each good in `lines`, counted by `unitsOf`. */
function unitsByGood(
  lines: readonly TradeAnalyzerCargoLike[] | null | undefined,
  unitsOf: (line: TradeAnalyzerCargoLike) => number,
): Map<string, number> {
  const map = new Map<string, number>();
  for (const row of lines ?? []) {
    const slug = normalizeGoodSlug(row.good);
    const q = Math.max(0, Math.trunc(unitsOf(row) || 0));
    if (!slug || q <= 0) continue;
    map.set(slug, (map.get(slug) ?? 0) + q);
  }
  return map;
}

function holdLines(trade: TradeAnalyzerSnapshotLike | null | undefined): readonly TradeAnalyzerCargoLike[] {
  return [...(trade?.stowage?.cargoLines ?? []), ...(trade?.stowage?.supplyLines ?? [])];
}

function lockerLines(trade: TradeAnalyzerSnapshotLike | null | undefined): readonly TradeAnalyzerCargoLike[] {
  return trade?.locker?.open ? (trade.locker.items ?? []) : [];
}

/** What the player owns, sealed lots included, in the hold and in the locker. */
function collectStowedQuantities(trade: TradeAnalyzerSnapshotLike | null | undefined): Map<string, number> {
  return unitsByGood([...holdLines(trade), ...lockerLines(trade)], (line) => line.qty);
}

/**
 * The player's ship, by the last word of her unit id (`dray_p`). The class is a word for people, "Dray-P", and
 * stands in only when the server sent no unit. Empty without a ship.
 */
export function shipUnitKey(trade: Pick<TradeAnalyzerSnapshotLike, "hullUnit" | "hullClass"> | null | undefined): string {
  const unit = (trade?.hullUnit ?? "").trim().toLowerCase();
  return unit ? unit.slice(unit.lastIndexOf(".") + 1) : (trade?.hullClass ?? "").trim().toLowerCase().replace(/-/g, "_");
}

/** Whether the feed's ship is docked at this port, so that a sale or a delivery takes from its hold. */
export function shipDockedHere(trade: TradeAnalyzerSnapshotLike | null | undefined): boolean {
  return (
    Boolean(trade?.hullDocked) &&
    resolveCanonicalVenuePortId(trade?.hullPort) === resolveCanonicalVenuePortId(trade?.venueId)
  );
}

/**
 * The stock that a sale or a delivery takes from when its command names none, as the server picks it
 * (`PortVenueGate::endpoint_for`): the hold of the ship docked at this port, else the open locker.
 */
export function deskStockLines(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): readonly TradeAnalyzerCargoLike[] {
  return shipDockedHere(trade) ? holdLines(trade) : lockerLines(trade);
}

/** The player's credits, or null while the server has sent no balance. Zero is a balance. */
function knownCreditsMinor(trade: TradeAnalyzerSnapshotLike | null | undefined): number | null {
  if (typeof trade?.creditsMinor !== "number" || trade.hasCreditBalance === false) return null;
  return Math.max(0, Math.trunc(trade.creditsMinor));
}

/** How many units the player can pay for: no limit only while the balance is unknown. */
function affordableUnits(creditsMinor: number | null, unitMinor: number): number {
  if (creditsMinor === null || unitMinor <= 0) return Number.POSITIVE_INFINITY;
  return Math.floor(creditsMinor / unitMinor);
}

/** Up to `wantQty` of a good from the locker to the hold docked here, or null when none of it can move. */
function lockerToHoldMove(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  goodSlug: string,
  wantQty: number,
): { qty: number; command: string } | null {
  const { stowage, locker } = trade ?? {};
  const row = locker?.open
    ? locker.items?.find((r) => normalizeGoodSlug(r.good) === normalizeGoodSlug(goodSlug))
    : undefined;
  if (!stowage || !row || !shipDockedHere(trade)) return null;
  const roomFor = (max: number | undefined, used: number | undefined, unit: number | undefined): number =>
    max && unit && unit > 0 ? Math.floor(Math.max(0, max - (used ?? 0)) / unit) : Number.POSITIVE_INFINITY;
  const qty = Math.min(
    wantQty,
    row.movableQty ?? 0,
    roomFor(stowage.cargoMaxKg, stowage.cargoKg, row.unitMassKg),
    roomFor(stowage.cargoMaxL, stowage.cargoL, row.unitVolumeL),
  );
  const command = formatVaultMoveCommand(locker?.vaultId, stowage.vaultId, row.good, qty);
  return command ? { qty, command } : null;
}

/** The funded bids for a good at this port, best price first. */
function localBidLevels(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  goodSlug: string,
): PricedUnits[] {
  const target = normalizeGoodSlug(goodSlug);
  return (trade?.bids ?? [])
    .filter((b) => b.funded !== false && b.unitPriceMinor > 0 && normalizeGoodSlug(b.goodId) === target)
    .map((b) => ({ unitMinor: b.unitPriceMinor, qty: Math.max(0, Math.trunc(b.quantity)) }))
    .sort((a, b) => b.unitMinor - a.unitMinor);
}

interface LocalSale {
  /** From the hold docked here. */
  sellQty: number;
  sellCommand: string | null;
  /** From the locker by name, into what the hold leaves of a player's own bid. */
  lockerSellQty: number;
  sellLockerCommand: string | null;
  /** To the hold, for a port house's bid: it takes no goods from a locker. */
  loadQty: number;
  loadCommand: string | null;
}

/** What the player can sell of a good into `bid` now, and where the server takes it from. */
function planLocalSale(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  goodSlug: string,
  bid: TradeAnalyzerListingLike | null,
): LocalSale {
  const listingId = bid?.listingId ?? 0;
  const wanted = bid && listingId > 0 ? Math.max(0, Math.trunc(bid.quantity)) : 0;
  const sellable = (lines: readonly TradeAnalyzerCargoLike[]): number =>
    unitsByGood(lines, sellableUnits).get(goodSlug) ?? 0;
  const sellQty = shipDockedHere(trade) ? Math.min(sellable(holdLines(trade)), wanted) : 0;
  const lockerVaultId = trade?.locker?.vaultId ?? null;
  const lockerSellQty =
    bid?.isPersonal && lockerVaultId !== null ? Math.min(sellable(lockerLines(trade)), wanted - sellQty) : 0;
  const load = bid && !bid.isPersonal ? lockerToHoldMove(trade, goodSlug, wanted - sellQty) : null;
  return {
    sellQty,
    sellCommand: sellQty > 0 ? formatOneClickSellCommand(listingId, sellQty) : null,
    lockerSellQty,
    sellLockerCommand:
      lockerSellQty > 0 ? formatOneClickSellCommand(listingId, lockerSellQty, false, lockerVaultId) : null,
    loadQty: load?.qty ?? 0,
    loadCommand: load?.command ?? null,
  };
}

interface PortSale {
  portName: string;
  /** The best price there. */
  unitMinor: number;
  /** How many of the units find a buyer, and what they fetch. */
  soldQty: number;
  valueMinor: number;
}

/**
 * The one port that pays the most for `qty` units, no more at a price than are wanted at it: the
 * bids of this port, or another port's best bid from the bulletin.
 */
function bestSaleForGood(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  goodSlug: string,
  qty: number,
): PortSale | null {
  const target = normalizeGoodSlug(goodSlug);
  let best: PortSale | null = null;
  const consider = (portName: string, levels: readonly PricedUnits[]): void => {
    const top = levels[0];
    if (!top || top.unitMinor <= 0) return;
    const { filledQty, totalMinor } = priceFromBook(levels, qty);
    if (!best || totalMinor > best.valueMinor) {
      best = { portName, unitMinor: top.unitMinor, soldQty: filledQty, valueMinor: totalMinor };
    }
  };
  consider(trade?.portName?.trim() || "Local", localBidLevels(trade, target));
  for (const [k, quotes] of Object.entries(trade?.marketBulletins?.byGood ?? {})) {
    if (normalizeGoodSlug(k) !== target) continue;
    for (const q of quotes ?? []) {
      if (q.bestBidMinor === null) continue;
      consider(q.portName || q.portId || q.venue, [{ unitMinor: q.bestBidMinor, qty: q.bidQty }]);
    }
  }
  return best;
}

export function formatMinorCreditsCompact(minor: number): string {
  const sign = minor < 0 ? "-" : "";
  const abs = Math.abs(minor);
  const whole = Math.floor(abs / 100);
  const frac = abs % 100;
  return frac === 0
    ? `${sign}${whole.toLocaleString("en-US")}cr`
    : `${sign}${whole.toLocaleString("en-US")}.${String(frac).padStart(2, "0")}cr`;
}

export function analyzeRefiningMargins(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): RefiningMarginRow[] {
  const stowed = collectStowedQuantities(trade);
  const rows: RefiningMarginRow[] = [];

  for (const chain of REFINING_CHAINS) {
    let stowedBatches = Number.POSITIVE_INFINITY;
    let sellRawTotal = 0;
    let hasAllRawBids = true;
    let buyInputTotal = 0;
    let hasAllAsks = true;

    for (const ing of chain.inputs) {
      const have = stowed.get(ing.good) ?? 0;
      stowedBatches = Math.min(stowedBatches, Math.floor(have / ing.qty));

      const rawBid = bestSaleForGood(trade, ing.good, ing.qty);
      if (rawBid) sellRawTotal += rawBid.valueMinor;
      else hasAllRawBids = false;

      const buy = priceFromBook(asksHere(trade, ing.good), ing.qty);
      buyInputTotal += buy.totalMinor;
      if (buy.filledQty < ing.qty) hasAllAsks = false;
    }

    if (!Number.isFinite(stowedBatches)) stowedBatches = 0;
    const outBid = bestSaleForGood(trade, chain.outputGood, chain.outputQty);
    const outputValueMinor = outBid ? outBid.valueMinor : null;
    const sellRawValueMinor = hasAllRawBids ? sellRawTotal : null;
    const buyInputCostMinor = hasAllAsks ? buyInputTotal : null;

    const smeltVsRawDeltaMinor =
      outputValueMinor !== null && sellRawValueMinor !== null
        ? outputValueMinor - sellRawValueMinor
        : null;
    const buyAndSmeltDeltaMinor =
      outputValueMinor !== null && buyInputCostMinor !== null
        ? outputValueMinor - buyInputCostMinor
        : null;
    const valuePerWorkUnitMinor =
      smeltVsRawDeltaMinor !== null
        ? Math.round(smeltVsRawDeltaMinor / Math.max(1, chain.workUnits))
        : null;

    let verdict: RefiningVerdict = "no_quote";
    if (smeltVsRawDeltaMinor !== null) {
      verdict = smeltVsRawDeltaMinor > 0 ? "ask_fee" : "sell_raw";
    } else if (buyAndSmeltDeltaMinor !== null) {
      verdict = buyAndSmeltDeltaMinor > 0 ? "ask_fee" : "sell_raw";
    }

    const recommendedBatches = Math.max(1, stowedBatches);
    rows.push({
      recipeId: chain.id,
      label: chain.label,
      inputsSummary: chain.inputs.map((i) => `${i.qty} ${i.good}`).join(" + "),
      outputSummary: `${chain.outputQty} ${chain.outputGood}`,
      workUnits: chain.workUnits,
      stowedBatches,
      sellRawValueMinor,
      buyInputCostMinor,
      outputValueMinor,
      bestOutputPort: outBid?.portName ?? null,
      smeltVsRawDeltaMinor,
      buyAndSmeltDeltaMinor,
      valuePerWorkUnitMinor,
      verdict,
      recommendedBatches,
      quoteCommand: `+works/quote ${chain.id} ${recommendedBatches}`,
      orderCommand: `+works/order ${chain.id} ${recommendedBatches}`,
    });
  }

  rows.sort((a, b) => {
    const aReady = a.stowedBatches > 0 && a.verdict === "ask_fee" ? 1 : 0;
    const bReady = b.stowedBatches > 0 && b.verdict === "ask_fee" ? 1 : 0;
    if (aReady !== bReady) return bReady - aReady;
    const aDelta = a.smeltVsRawDeltaMinor ?? a.buyAndSmeltDeltaMinor ?? Number.NEGATIVE_INFINITY;
    const bDelta = b.smeltVsRawDeltaMinor ?? b.buyAndSmeltDeltaMinor ?? Number.NEGATIVE_INFINITY;
    return bDelta - aDelta;
  });

  return rows;
}

export interface BayTriageBucketSummary {
  kind: "full_overhaul" | "selected";
  label: string;
  tokens: string[];
  jobCount: number;
  estimatedCostMinor: number;
  estimatedCostText: string;
  estimatedMinutes: number;
  estimatedTimeText: string;
  missingStorePartsCount: number;
  /** Parts in the stores that wait for a later order: an order fits one. */
  laterStorePartsCount: number;
  /** What an order for all the work leaves out, in words. Empty for the player's own selection. */
  leftOut: string;
  affordable: boolean;
  shortfallMinor: number;
  orderCommand: string | null;
}

export interface BayTriagePlan {
  hullRef: string | null;
  fullOverhaul: BayTriageBucketSummary;
  selected: BayTriageBucketSummary;
}


export function parseBayQuoteCreditsMinor(costText: string | null | undefined): number {
  const s = (costText ?? "").trim().toLowerCase();
  if (!s || s === "no fee" || s === "free") return 0;
  const m = s.match(/([0-9][0-9,]*(?:\.[0-9]{1,2})?)/);
  if (!m) return 0;
  const cleaned = m[1]!.replace(/,/g, "");
  const val = Number.parseFloat(cleaned);
  return Number.isFinite(val) && val > 0 ? Math.round(val * 100) : 0;
}

export function parseBayQuoteMinutes(hoursText: string | null | undefined): number {
  const s = (hoursText ?? "").trim().toLowerCase();
  const m = s.match(/(\d+)\s*h\s*(\d{1,2})/);
  if (m) {
    return (Number.parseInt(m[1]!, 10) || 0) * 60 + (Number.parseInt(m[2]!, 10) || 0);
  }
  const hOnly = s.match(/(\d+)\s*h/);
  if (hOnly) return (Number.parseInt(hOnly[1]!, 10) || 0) * 60;
  return 0;
}

function formatBayMinutes(mins: number): string {
  const m = Math.max(0, Math.trunc(mins));
  const h = Math.floor(m / 60);
  const rem = m % 60;
  return `${h}h${String(rem).padStart(2, "0")}`;
}

/**
 * The jobs that one order can take: not a part that the stores lack, and one part from them an order
 * (`ONE_STORE_PART` in `port/bay_work/mod.rs`).
 */
function jobsOneOrderTakes(jobs: readonly ParsedBayQuotedJob[]): ParsedBayQuotedJob[] {
  const firstPart = jobs.find((job) => job.storePartCostText);
  return jobs.filter((job) => !job.storePartUnavailable && (!job.storePartCostText || job === firstPart));
}

/** The labor of a job, and its part from the stores. */
function bayJobCostMinor(job: ParsedBayQuotedJob): number {
  return parseBayQuoteCreditsMinor(job.costText) + parseBayQuoteCreditsMinor(job.storePartCostText);
}

function summarizeBayBucket(
  kind: BayTriageBucketSummary["kind"],
  label: string,
  jobs: readonly ParsedBayQuotedJob[],
  hullRef: string | null,
  creditsMinor: number,
): BayTriageBucketSummary {
  const tokens: string[] = [];
  let costMinor = 0;
  let minutes = 0;
  const missingParts = jobs.filter((job) => job.storePartUnavailable).length;
  const laterParts = Math.max(0, jobs.filter((job) => job.storePartCostText).length - 1);
  // An order for all the work picks, counts and prices what one order can take. The player's own selection stays as it is,
  // with a warning.
  const inOrder = kind === "selected" ? jobs : jobsOneOrderTakes(jobs);
  const leftOut: string[] = [];
  if (kind !== "selected" && missingParts > 0) leftOut.push(`${missingParts} without a part in the stores`);
  if (kind !== "selected" && laterParts > 0) leftOut.push(`${laterParts} for a later order`);
  for (const job of inOrder) {
    if (!tokens.includes(job.orderToken)) tokens.push(job.orderToken);
    costMinor += bayJobCostMinor(job);
    minutes += parseBayQuoteMinutes(job.hoursText);
  }
  const safeCredits = Math.max(0, Math.trunc(creditsMinor || 0));
  const shortfall = Math.max(0, costMinor - safeCredits);
  return {
    kind,
    label,
    tokens,
    jobCount: inOrder.length,
    estimatedCostMinor: costMinor,
    estimatedCostText: formatMinorCreditsCompact(costMinor),
    estimatedMinutes: minutes,
    estimatedTimeText: formatBayMinutes(minutes),
    missingStorePartsCount: missingParts,
    laterStorePartsCount: laterParts,
    leftOut: leftOut.join(", "),
    affordable: shortfall === 0,
    shortfallMinor: shortfall,
    orderCommand: hullRef && tokens.length > 0 ? buildBaySelectiveOrderCommand(hullRef, tokens) : null,
  };
}

export function buildBayTriagePlan(
  bay: ParsedBayReport,
  creditsMinor: number,
  selectedTokens: readonly string[] = [],
  fallbackHullRef?: string | null,
): BayTriagePlan {
  const hullRef = bay.hullRef || fallbackHullRef || null;
  const jobs = bay.quotedJobs ?? [];

  const selSet = new Set(selectedTokens.map((t) => t.toLowerCase()));
  const selectedJobs = jobs.filter((j) => selSet.has(j.orderToken.toLowerCase()));

  return {
    hullRef,
    fullOverhaul: summarizeBayBucket("full_overhaul", "All Work", jobs, hullRef, creditsMinor),
    selected: summarizeBayBucket("selected", "Selected", selectedJobs, hullRef, creditsMinor),
  };
}

export interface BayBulkOrder {
  /** Null when the stores lack the part of every job, or the quote has no job of the kinds asked for, or no job. */
  command: string | null;
  /** What waits, in words. Empty when the order takes everything. */
  leftOut: string;
}

/**
 * The order for all the work on `target`, or for the job kinds in `kinds`. The server refuses a word that
 * covers a missing part or a second store part, so when the quote shows one the order names its jobs. It also
 * refuses an order with a word that picks no job, so the order holds only the kinds that the quote has. A
 * recharge is a reload to the server, and the word for both is `rearm`.
 */
export function buildBayBulkOrder(bay: ParsedBayReport, target: string, kinds?: readonly string[]): BayBulkOrder {
  const named = target.trim().toLowerCase();
  const quoted = [bay.hullRef, bay.hullName].some((word) => word?.toLowerCase() === named);
  const kindOf = (job: ParsedBayQuotedJob) => (job.kind === "recharge" ? "rearm" : job.kind);
  const jobs = quoted ? bay.quotedJobs.filter((job) => !kinds || kinds.includes(kindOf(job))) : [];
  const { leftOut, orderCommand } = summarizeBayBucket("full_overhaul", "All Work", jobs, target, 0);
  if (leftOut) return { command: orderCommand, leftOut };
  const words = (kinds ?? ["all"]).filter((word) => !quoted || jobs.some((job) => word === "all" || kindOf(job) === word));
  return { command: words.length > 0 ? `+bay/order ${target}=${words.join(",")}` : null, leftOut };
}

/**
 * The order for the jobs of these kinds, or for all the work, in the report's own quote. Null when it has none. A
 * mount that is short by less than one unit of its good gets no job, and the reply to an order or a berth names no hull.
 */
export function buildQuotedBayOrder(bay: ParsedBayReport | null | undefined, kinds?: readonly string[]): string | null {
  return bay?.hullRef ? buildBayBulkOrder(bay, bay.hullRef, kinds).command : null;
}

export type CorridorRiskTier = "low" | "moderate" | "high";

export interface CorridorTradeOpportunity {
  goodId: string;
  itemLabel: string;
  originPort: string;
  destPortId: string;
  destPortName: string;
  corridorId: string | null;
  riskTier: CorridorRiskTier;
  hazardHint: string;
  localAskMinor: number;
  remoteBidMinor: number;
  unitMarginMinor: number;
  recommendedQty: number;
  tripProfitMinor: number;
  roiPct: number;
  inspectCorridorCommand: string | null;
  plotRouteCommand: string | null;
}

/**
 * `+ship/plan` to the first of `wanted` that the port here clears a ship for, or "" when it clears for none of them.
 * The server plans no other passage (53a B-063).
 */
function planTo(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  ...wanted: readonly (string | null | undefined)[]
): string {
  const cleared = trade?.clearedVenues ?? [];
  const venue = wanted.find((word) => word && cleared.includes(word));
  return venue ? `+ship/plan ${venue}` : "";
}

/** What a plan button reads: the port that its command names. */
export function planLabel(command: string): string {
  return `Plan ${venueNamed(/^\+ship\/plan (\S+)/.exec(command)?.[1])?.label ?? "Passage"}`;
}

function normalizeCorridorHubId(raw: string | null | undefined): string {
  return venueNamed(raw)?.id ?? (raw ?? "").trim().toLowerCase().replace(/[^a-z0-9_]/g, "");
}

function corridorEndpointAliases(hub: string): string[] {
  if (hub === "luna") return ["aitken", "luna"];
  if (hub === "deimos") return ["voltaire", "deimos"];
  if (hub === "titan") return ["ligeia", "titan"];
  return [hub];
}

function resolveCorridorRisk(
  originHub: string,
  destHub: string,
): { corridorId: string | null; riskTier: CorridorRiskTier; hazardHint: string } {
  if (!originHub || !destHub || originHub === destHub) {
    return { corridorId: null, riskTier: "low", hazardHint: "local lane" };
  }
  const origAliases = corridorEndpointAliases(originHub);
  const destAliases = corridorEndpointAliases(destHub);
  let exact: ShippedCorridorPreset | undefined;
  for (const o of origAliases) {
    for (const d of destAliases) {
      const candidate = SHIPPED_CORRIDOR_PRESETS.find((p) => p.id === `${o}_${d}`);
      if (candidate) {
        exact = candidate;
        break;
      }
    }
    if (exact) break;
  }
  if (exact) {
    const hint = exact.hazardHint || "charted corridor";
    const isHigh = /hazard\s*[4-9]|interdict\s*[3-9]|pirate|contested/i.test(hint);
    const isMod = /2 legs|hazard\s*[23]|interdict\s*[12]|outer|titan|deimos/i.test(hint) || destHub === "titan";
    return {
      corridorId: exact.id,
      riskTier: isHigh ? "high" : isMod ? "moderate" : "low",
      hazardHint: hint,
    };
  }
  const isOuter = destHub === "titan" || originHub === "titan";
  return {
    corridorId: null,
    riskTier: isOuter ? "moderate" : "low",
    hazardHint: isOuter ? "long-haul outer corridor" : "standard transit",
  };
}

/** The room left in the hold. */
function freeHold(trade: TradeAnalyzerSnapshotLike): { freeKg: number; freeVolumeLiters: number } {
  const hold = trade.stowage;
  return {
    freeKg: Math.max(0, Math.trunc((hold?.cargoMaxKg ?? UNITS.dray.cargo_kg) - (hold?.cargoKg ?? 0))),
    freeVolumeLiters: Math.max(0, Math.trunc((hold?.cargoMaxL ?? UNITS.dray.cargo_l) - (hold?.cargoL ?? 0))),
  };
}

export function rankCorridorTradeOpportunities(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  maxRows = 6,
  goodsById?: ReadonlyMap<string, JobBoardGoodMassRef>,
): CorridorTradeOpportunity[] {
  if (!trade?.asks?.length || !trade?.marketBulletins?.byGood) return [];
  const originHub = normalizeCorridorHubId(trade.venueId || trade.portName);
  const originPort = trade.portName?.trim() || trade.venueId?.trim() || "Current Port";
  const creditsMinor = knownCreditsMinor(trade);
  const { freeKg, freeVolumeLiters } = freeHold(trade);

  // Best (lowest) local ask per good.
  const bestAskByGood = new Map<string, { askMinor: number; qty: number; label: string }>();
  for (const ask of trade.asks) {
    const slug = normalizeGoodSlug(ask.goodId);
    if (!slug || ask.quantity <= 0 || ask.unitPriceMinor <= 0) continue;
    const prev = bestAskByGood.get(slug);
    if (!prev || ask.unitPriceMinor < prev.askMinor) {
      bestAskByGood.set(slug, {
        askMinor: ask.unitPriceMinor,
        qty: ask.quantity,
        label: ask.itemName || slug.replace(/_/g, " "),
      });
    }
  }

  const opps: CorridorTradeOpportunity[] = [];
  for (const [slug, ask] of bestAskByGood.entries()) {
    const quotes = trade.marketBulletins.byGood[slug] ?? [];
    for (const q of quotes) {
      if (q.isCurrentPort || q.bestBidMinor === null || q.bestBidMinor <= ask.askMinor) continue;
      const unitMarginMinor = q.bestBidMinor - ask.askMinor;
      const destHub = normalizeCorridorHubId(q.portId || q.venue || q.portName);
      const bookCap = Math.min(ask.qty, q.bidQty);
      const { qty: recommendedQty } = clampLegQuantity(
        slug, ask.askMinor, bookCap, freeKg, freeVolumeLiters, creditsMinor, goodsById,
      );
      if (recommendedQty <= 0) continue;
      const tripProfitMinor = unitMarginMinor * recommendedQty;
      const roiPct = Math.round((unitMarginMinor * 100) / Math.max(1, ask.askMinor));
      const risk = resolveCorridorRisk(originHub, destHub);

      opps.push({
        goodId: slug,
        itemLabel: ask.label,
        originPort,
        destPortId: destHub || q.portId || q.venue,
        destPortName: q.portName || q.portId || q.venue,
        corridorId: risk.corridorId,
        riskTier: risk.riskTier,
        hazardHint: risk.hazardHint,
        localAskMinor: ask.askMinor,
        remoteBidMinor: q.bestBidMinor,
        unitMarginMinor,
        recommendedQty,
        tripProfitMinor,
        roiPct,
        inspectCorridorCommand: risk.corridorId ? `@corridor/rules ${risk.corridorId}` : null,
        plotRouteCommand: planTo(trade, destHub) || null,
      });
    }
  }

  opps.sort((a, b) => b.tripProfitMinor - a.tripProfitMinor || b.roiPct - a.roiPct);
  return opps.slice(0, Math.max(1, maxRows));
}

const CORRIDOR_VENUE_WORD_SET: ReadonlySet<string> = new Set(PORT_IDS);

// ── Wave OR: Multi-Stage Ore Haul Refining Pipeline & Shipyard/Refit BOM Procurement Planner ──

/** Packed volume in liters per tonne, of each good that is sold by the tonne. */
export const GOOD_PACKED_VOLUME_L_PER_TONNE: Readonly<Record<string, number>> = Object.fromEntries(
  Object.entries(GOODS)
    .filter(([, good]) => good.unit === "t")
    .map(([id, good]) => [id, good.volume_l]),
);

/** The stage worth the most before the works fee. Raw ore pays no fee, so `raw` is the best outright. */
export type OrePipelineBestStage = "raw" | "stage1" | "stage2" | "no_quote";

export interface OreHaulPipelineRow {
  id: string;
  label: string;
  sourceGood: string;
  stowedQty: number;
  evaluatedQty: number;
  isPreview: boolean;
  sellRawValueMinor: number | null;
  stage1RecipeId: string;
  stage1Label: string;
  stage1Batches: number;
  stage1OutputGood: string;
  stage1OutputQty: number;
  stage1WorkUnits: number;
  stage1ValueMinor: number | null;
  stage1DeltaVsRawMinor: number | null;
  stage1MassSavedTonnes: number;
  stage1VolumeSavedLiters: number;
  stage1QuoteCommand: string;
  stage1OrderCommand: string;
  stage2RecipeId: string | null;
  stage2Label: string | null;
  stage2Batches: number;
  stage2OutputGood: string | null;
  stage2OutputQty: number;
  stage2TotalWorkUnits: number;
  stage2AuxInputNote: string | null;
  stage2ValueMinor: number | null;
  stage2DeltaVsRawMinor: number | null;
  stage2MassSavedTonnes: number;
  stage2VolumeSavedLiters: number;
  stage2QuoteCommand: string | null;
  bestStage: OrePipelineBestStage;
  bestStageLabel: string;
}

interface OrePipelineStage {
  recipeId: string;
  label: string;
  inQty: number;
  auxGood?: string;
  auxQtyPerBatch?: number;
  outGood: string;
  outQty: number;
  workUnits: number;
}

interface OrePipelineSpec {
  id: string;
  label: string;
  sourceGood: string;
  previewQty: number;
  stage1: OrePipelineStage;
  stage2?: OrePipelineStage;
}

function pipelineStage(recipeId: RecipeId): OrePipelineStage {
  const { label, inputs, output, output_qty, work_units } = RECIPES[recipeId];
  const [main, aux] = inputs;
  return {
    recipeId,
    label,
    inQty: main!.qty,
    ...(aux && { auxGood: aux.good, auxQtyPerBatch: aux.qty }),
    outGood: output,
    outQty: output_qty,
    workUnits: work_units,
  };
}

const ORE_PIPELINE_SPECS: readonly OrePipelineSpec[] = [
  {
    id: "metal_ore_chain",
    label: "Metal Ore -> Concentrate -> Structural Alloys",
    sourceGood: "metal_ore",
    previewQty: 50,
    stage1: pipelineStage("metals"),
    stage2: pipelineStage("structural_alloys"),
  },
  {
    id: "ice_ore_chain",
    label: "Ice Ore -> Volatiles",
    sourceGood: "ice_ore",
    previewQty: 20,
    stage1: pipelineStage("volatiles"),
  },
  {
    id: "carbon_ore_chain",
    label: "Carbon Ore -> Pressed Carbon Feedstock",
    sourceGood: "carbon_ore",
    previewQty: 10,
    stage1: pipelineStage("carbon_feedstock"),
  },
  {
    id: "metals_fittings_chain",
    label: "Refined Metals -> Structural Alloys -> Yard Fittings",
    sourceGood: "metals",
    previewQty: 25,
    stage1: pipelineStage("structural_alloys"),
    stage2: pipelineStage("fittings"),
  },
];

function unitVolumeLiters(goodSlug: string): number {
  return GOOD_PACKED_VOLUME_L_PER_TONNE[normalizeGoodSlug(goodSlug)] ?? 1000;
}

export function buildOreHaulPipelinePlan(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): OreHaulPipelineRow[] {
  const stowed = collectStowedQuantities(trade);
  const rows: OreHaulPipelineRow[] = [];

  for (const spec of ORE_PIPELINE_SPECS) {
    const stowedQty = stowed.get(spec.sourceGood) ?? 0;
    const isPreview = stowedQty < spec.stage1.inQty;
    const evaluatedQty = isPreview ? spec.previewQty : stowedQty;
    const s1Batches = Math.max(1, Math.floor(evaluatedQty / spec.stage1.inQty));
    const s1Consumed = s1Batches * spec.stage1.inQty;
    const s1OutQty = s1Batches * spec.stage1.outQty;
    const s1Wu = s1Batches * spec.stage1.workUnits;
    const s1Remainder = Math.max(0, evaluatedQty - s1Consumed);

    const rawBid = bestSaleForGood(trade, spec.sourceGood, evaluatedQty);
    const s1OutBid = bestSaleForGood(trade, spec.stage1.outGood, s1OutQty);
    const s1RemainderMinor = bestSaleForGood(trade, spec.sourceGood, s1Remainder)?.valueMinor ?? 0;

    const sellRawValueMinor = rawBid ? rawBid.valueMinor : null;
    const stage1ValueMinor =
      s1OutBid && (s1Remainder === 0 || rawBid !== null) ? s1OutBid.valueMinor + s1RemainderMinor : null;
    const stage1DeltaVsRawMinor =
      stage1ValueMinor !== null && sellRawValueMinor !== null
        ? stage1ValueMinor - sellRawValueMinor
        : null;
    const stage1MassSavedTonnes = s1Consumed - s1OutQty;
    const stage1VolumeSavedLiters =
      s1Consumed * unitVolumeLiters(spec.sourceGood) - s1OutQty * unitVolumeLiters(spec.stage1.outGood);

    let stage2RecipeId: string | null = null;
    let stage2Label: string | null = null;
    let stage2Batches = 0;
    let stage2OutputGood: string | null = null;
    let stage2OutputQty = 0;
    let stage2TotalWorkUnits = s1Wu;
    let stage2AuxInputNote: string | null = null;
    let stage2ValueMinor: number | null = null;
    let stage2DeltaVsRawMinor: number | null = null;
    let stage2MassSavedTonnes = stage1MassSavedTonnes;
    let stage2VolumeSavedLiters = stage1VolumeSavedLiters;
    let stage2QuoteCommand: string | null = null;

    if (spec.stage2) {
      stage2RecipeId = spec.stage2.recipeId;
      stage2Label = spec.stage2.label;
      stage2OutputGood = spec.stage2.outGood;
      stage2Batches = Math.floor(s1OutQty / spec.stage2.inQty);
      if (stage2Batches > 0) {
        const s2ConsumedS1 = stage2Batches * spec.stage2.inQty;
        const s2LeftoverS1 = s1OutQty - s2ConsumedS1;
        stage2OutputQty = stage2Batches * spec.stage2.outQty;
        stage2TotalWorkUnits = s1Wu + stage2Batches * spec.stage2.workUnits;
        stage2QuoteCommand = `+works/quote ${spec.stage2.recipeId} ${stage2Batches}`;

        let auxCostMinor = 0;
        let auxPriceKnown = true;
        let auxMassTonnes = 0;
        let auxVolumeLiters = 0;
        if (spec.stage2.auxGood && (spec.stage2.auxQtyPerBatch ?? 0) > 0) {
          const auxNeeded = stage2Batches * (spec.stage2.auxQtyPerBatch ?? 0);
          auxMassTonnes = auxNeeded;
          auxVolumeLiters = auxNeeded * unitVolumeLiters(spec.stage2.auxGood);
          const stowedAux = stowed.get(spec.stage2.auxGood) ?? 0;
          stage2AuxInputNote = `+ ${auxNeeded} ${spec.stage2.auxGood} (${Math.min(stowedAux, auxNeeded)}/${auxNeeded} stowed)`;
          const auxCost = costOfNeed(trade, spec.stage2.auxGood, auxNeeded);
          auxCostMinor = auxCost ?? 0;
          auxPriceKnown = auxCost !== null;
        }

        const s2OutBid = bestSaleForGood(trade, spec.stage2.outGood, stage2OutputQty);
        if (s2OutBid && auxPriceKnown && (s2LeftoverS1 === 0 || s1OutBid !== null) && (s1Remainder === 0 || rawBid !== null)) {
          stage2ValueMinor =
            s2OutBid.valueMinor +
            (bestSaleForGood(trade, spec.stage1.outGood, s2LeftoverS1)?.valueMinor ?? 0) +
            s1RemainderMinor -
            auxCostMinor;
          if (sellRawValueMinor !== null) {
            stage2DeltaVsRawMinor = stage2ValueMinor - sellRawValueMinor;
          }
        }
        stage2MassSavedTonnes = s1Consumed + auxMassTonnes - (stage2OutputQty + s2LeftoverS1);
        stage2VolumeSavedLiters =
          s1Consumed * unitVolumeLiters(spec.sourceGood) +
          auxVolumeLiters -
          (stage2OutputQty * unitVolumeLiters(spec.stage2.outGood) + s2LeftoverS1 * unitVolumeLiters(spec.stage1.outGood));
      }
    }

    let bestStage: OrePipelineBestStage = "no_quote";
    let bestVal = Number.NEGATIVE_INFINITY;
    if (sellRawValueMinor !== null) {
      bestStage = "raw";
      bestVal = sellRawValueMinor;
    }
    if (stage1ValueMinor !== null && stage1ValueMinor > bestVal) {
      bestStage = "stage1";
      bestVal = stage1ValueMinor;
    }
    if (stage2ValueMinor !== null && stage2ValueMinor > bestVal) {
      bestStage = "stage2";
      bestVal = stage2ValueMinor;
    }

    const bestStageLabel =
      bestStage === "stage2"
        ? `Stage 2, ${BEFORE_WORKS_FEE}`
        : bestStage === "stage1"
          ? `Stage 1, ${BEFORE_WORKS_FEE}`
          : bestStage === "raw"
            ? "Sell Raw"
            : "No Quote";

    rows.push({
      id: spec.id,
      label: spec.label,
      sourceGood: spec.sourceGood,
      stowedQty,
      evaluatedQty,
      isPreview,
      sellRawValueMinor,
      stage1RecipeId: spec.stage1.recipeId,
      stage1Label: spec.stage1.label,
      stage1Batches: s1Batches,
      stage1OutputGood: spec.stage1.outGood,
      stage1OutputQty: s1OutQty,
      stage1WorkUnits: s1Wu,
      stage1ValueMinor,
      stage1DeltaVsRawMinor,
      stage1MassSavedTonnes,
      stage1VolumeSavedLiters,
      stage1QuoteCommand: `+works/quote ${spec.stage1.recipeId} ${s1Batches}`,
      stage1OrderCommand: `+works/order ${spec.stage1.recipeId} ${s1Batches}`,
      stage2RecipeId,
      stage2Label,
      stage2Batches,
      stage2OutputGood,
      stage2OutputQty,
      stage2TotalWorkUnits,
      stage2AuxInputNote,
      stage2ValueMinor,
      stage2DeltaVsRawMinor,
      stage2MassSavedTonnes,
      stage2VolumeSavedLiters,
      stage2QuoteCommand,
      bestStage,
      bestStageLabel,
    });
  }

  rows.sort((a, b) => {
    const aLive = a.isPreview ? 0 : 1;
    const bLive = b.isPreview ? 0 : 1;
    if (aLive !== bLive) return bLive - aLive;
    const aBest = Math.max(a.stage2DeltaVsRawMinor ?? Number.NEGATIVE_INFINITY, a.stage1DeltaVsRawMinor ?? Number.NEGATIVE_INFINITY);
    const bBest = Math.max(b.stage2DeltaVsRawMinor ?? Number.NEGATIVE_INFINITY, b.stage1DeltaVsRawMinor ?? Number.NEGATIVE_INFINITY);
    return bBest - aBest;
  });

  return rows;
}

export interface ParsedRecipeBomIngredient {
  goodId: string;
  qtyPerBatch: number;
}

export function parseRecipeInputsSummary(inputsSummary: string | null | undefined): ParsedRecipeBomIngredient[] {
  const out: ParsedRecipeBomIngredient[] = [];
  if (!inputsSummary) return out;
  const parts = inputsSummary.split("+");
  for (const part of parts) {
    const m = part.trim().match(/^(\d+)\s+([A-Za-z0-9_.-]+)$/);
    if (!m) continue;
    const qty = Number.parseInt(m[1]!, 10);
    const goodId = normalizeGoodSlug(m[2]!);
    if (qty > 0 && goodId) {
      const existing = out.find((x) => x.goodId === goodId);
      if (existing) existing.qtyPerBatch += qty;
      else out.push({ goodId, qtyPerBatch: qty });
    }
  }
  return out;
}

export interface RecipeProcurementIngredient {
  goodId: string;
  requiredQty: number;
  stowedQty: number;
  shortfallQty: number;
  bestAskListingId: number | null;
  localAvailableQty: number;
  fullySuppliedLocally: boolean;
  estimatedBuyCostMinor: number | null;
  quoteShortfallQty: number;
  marketQuoteCommand: string | null;
}

export interface RecipeProcurementPlan {
  recipeId: string;
  label: string;
  category: IndustryRecipeCategory;
  isYard: boolean;
  heavyYardOnly: boolean;
  batches: number;
  totalWorkUnits: number;
  outputSummary: string;
  ingredients: RecipeProcurementIngredient[];
  totalRequiredUnits: number;
  totalCoveredUnits: number;
  readinessPct: number;
  allStowed: boolean;
  /** What the readiness and the cost leave out. */
  leavesOut: string;
  allLocallyBuyable: boolean;
  /** What the exchange here has of the shortfall, and where the rest of its price is from. Empty when it has it all. */
  soldHere: string;
  estimatedShortfallCostMinor: number | null;
  creditsMinor: number;
  affordable: boolean;
  creditShortfallMinor: number;
  quoteRecipeCommand: string;
  orderRecipeCommand: string;
}

function findRecipeById(recipeId: string): { recipe: IndustryRecipeOption; isYard: boolean } | null {
  const id = (recipeId ?? "").trim().toLowerCase();
  if (!id) return null;
  const yard = YARD_RECIPES.find((r) => r.id.toLowerCase() === id);
  if (yard) return { recipe: yard, isYard: true };
  const works = WORKS_RECIPES.find((r) => r.id.toLowerCase() === id);
  if (works) return { recipe: works, isYard: false };
  return null;
}

export function buildRecipeProcurementPlan(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  recipeId: string,
  batches = 1,
): RecipeProcurementPlan | null {
  const found = findRecipeById(recipeId);
  if (!found) return null;
  const { recipe, isYard } = found;
  const safeBatches = isYard ? 1 : Math.max(1, Math.min(99, Math.trunc(batches || 1)));
  const parsedInputs = parseRecipeInputsSummary(recipe.inputsSummary);
  const stowed = collectStowedQuantities(trade);
  const creditsMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));

  const ingredients: RecipeProcurementIngredient[] = [];
  let totalRequiredUnits = 0;
  let totalCoveredUnits = 0;
  let allStowed = true;
  let allLocallyBuyable = true;
  let shortfallCostKnown = true;
  let shortfallCostSum = 0;

  for (const ing of parsedInputs) {
    const requiredQty = ing.qtyPerBatch * safeBatches;
    const stowedQty = stowed.get(ing.goodId) ?? 0;
    const coveredQty = Math.min(requiredQty, stowedQty);
    const shortfallQty = Math.max(0, requiredQty - stowedQty);
    totalRequiredUnits += requiredQty;
    totalCoveredUnits += coveredQty;
    if (shortfallQty > 0) allStowed = false;

    const matchingAsks = (trade?.asks ?? [])
      .filter((a) => normalizeGoodSlug(a.goodId) === ing.goodId && a.quantity > 0 && a.unitPriceMinor > 0)
      .slice()
      .sort((a, b) => a.unitPriceMinor - b.unitPriceMinor);

    let localAvailableQty = 0;
    for (const a of matchingAsks) localAvailableQty += Math.max(0, Math.trunc(a.quantity));
    const bestAsk = matchingAsks[0] ?? null;
    const fullySuppliedLocally = shortfallQty === 0 || localAvailableQty >= shortfallQty;
    if (!fullySuppliedLocally) allLocallyBuyable = false;

    const estimatedBuyCostMinor = costOfNeed(trade, ing.goodId, shortfallQty);
    if (estimatedBuyCostMinor === null) shortfallCostKnown = false;
    else shortfallCostSum += estimatedBuyCostMinor;

    const bestAskListingId = bestAsk?.listingId && bestAsk.listingId > 0 ? bestAsk.listingId : null;
    const quoteShortfallQty =
      shortfallQty > 0 && bestAsk ? Math.max(1, Math.min(shortfallQty, Math.trunc(bestAsk.quantity))) : 0;
    const marketQuoteCommand =
      bestAskListingId !== null && quoteShortfallQty > 0
        ? `+market/quote ${bestAskListingId}=${quoteShortfallQty}`
        : null;

    ingredients.push({
      goodId: ing.goodId,
      requiredQty,
      stowedQty,
      shortfallQty,
      bestAskListingId,
      localAvailableQty,
      fullySuppliedLocally,
      estimatedBuyCostMinor,
      quoteShortfallQty,
      marketQuoteCommand,
    });
  }

  const readinessPct =
    totalRequiredUnits > 0 ? Math.min(100, Math.round((totalCoveredUnits * 100) / totalRequiredUnits)) : 100;
  const estimatedShortfallCostMinor = shortfallCostKnown ? shortfallCostSum : null;
  const creditShortfallMinor =
    estimatedShortfallCostMinor !== null ? Math.max(0, estimatedShortfallCostMinor - creditsMinor) : 0;
  const affordable = estimatedShortfallCostMinor !== null && creditShortfallMinor === 0;
  const someSoldHere = ingredients.some((ing) => ing.shortfallQty > 0 && ing.localAvailableQty > 0);
  const stockHere = someSoldHere ? "Partial local stock, the rest" : trade?.venueId ? "None sold here," : "Exchange not read,";
  const soldHere = allLocallyBuyable ? "" : `${stockHere} priced from the bulletin and the catalog`;

  const quoteRecipeCommand = isYard
    ? `+yard/quote ${recipe.id}`
    : safeBatches > 1
      ? `+works/quote ${recipe.id} ${safeBatches}`
      : `+works/quote ${recipe.id}`;
  const orderRecipeCommand = isYard
    ? `+yard/order ${recipe.id}`
    : safeBatches > 1
      ? `+works/order ${recipe.id} ${safeBatches}`
      : `+works/order ${recipe.id}`;

  return {
    recipeId: recipe.id,
    label: recipe.label,
    category: recipe.category,
    isYard,
    heavyYardOnly: Boolean(recipe.heavyYardOnly),
    batches: safeBatches,
    totalWorkUnits: recipe.workUnits * safeBatches,
    outputSummary: recipe.outputSummary,
    ingredients,
    totalRequiredUnits,
    totalCoveredUnits,
    readinessPct,
    allStowed,
    leavesOut: isYard ? BULK_MATERIALS_ONLY : BEFORE_WORKS_FEE,
    allLocallyBuyable,
    soldHere,
    estimatedShortfallCostMinor,
    creditsMinor,
    affordable,
    creditShortfallMinor,
    quoteRecipeCommand,
    orderRecipeCommand,
  };
}

export function rankProcurementReadyRecipes(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  scope: "all" | "yard" | "parts" | "modules" | "munitions" = "all",
  maxRows = 6,
): RecipeProcurementPlan[] {
  const pool: IndustryRecipeOption[] = [];
  if (scope === "all" || scope === "yard") pool.push(...YARD_RECIPES);
  if (scope !== "yard") {
    for (const r of WORKS_RECIPES) {
      if (scope === "all") {
        if (r.category !== "refining") pool.push(r);
      } else if (r.category === scope) {
        pool.push(r);
      }
    }
  }
  const plans: RecipeProcurementPlan[] = [];
  for (const r of pool) {
    const p = buildRecipeProcurementPlan(trade, r.id, 1);
    if (p) plans.push(p);
  }
  plans.sort((a, b) => {
    if (a.allStowed !== b.allStowed) return a.allStowed ? -1 : 1;
    if (a.readinessPct !== b.readinessPct) return b.readinessPct - a.readinessPct;
    const aBuy = a.allLocallyBuyable && a.affordable ? 1 : 0;
    const bBuy = b.allLocallyBuyable && b.affordable ? 1 : 0;
    if (aBuy !== bBuy) return bBuy - aBuy;
    return a.totalWorkUnits - b.totalWorkUnits;
  });
  return plans.slice(0, Math.max(1, maxRows));
}

// ── Wave OS: Volume-Aware Round-Trip Trade Circuit Planner & Co-op Charter Buyout Forecaster ──

export type LoadLimitReason = "mass" | "volume" | "credits" | "book";

export interface RoundTripCircuitLeg {
  goodId: string;
  itemLabel: string;
  buyPortName: string;
  sellPortName: string;
  buyUnitMinor: number;
  sellUnitMinor: number;
  unitMarginMinor: number;
  recommendedQty: number;
  limitReason: LoadLimitReason;
  volumePerUnitL: number;
  legGrossProfitMinor: number;
  buyListingId: number | null;
  marketQuoteCommand: string | null;
}

export interface RoundTripCircuitRow {
  id: string;
  originPortId: string;
  originPortName: string;
  destPortId: string;
  destPortName: string;
  corridorId: string | null;
  riskTier: CorridorRiskTier;
  hazardHint: string;
  outbound: RoundTripCircuitLeg;
  backhaul: RoundTripCircuitLeg | null;
  /** What the cargo earns, before the passage: the client knows no days, fuel or stores for it (53a B-105). */
  grossLoopProfitMinor: number;
  coopSharePermille: number;
  coopShareDeductionMinor: number;
  plotRouteCommand: string | null;
  inspectCorridorCommand: string | null;
}

/**
 * What a trade loop says of its passage. The drive, the load and the sky set the days and the burn, and only the
 * server has them: they come back here when its feed sends them (unit CL.7).
 */
export const PASSAGE_NOT_KNOWN =
  "The days, the fuel and the stores of the passage are not known here, so this is no profit yet. +ship/plan prints them for each leg.";

export interface CoopBuyoutForecast {
  hasCharter: boolean;
  charterStatus: ParsedCoopStatement["charterStatus"];
  charterStatusLabel: string;
  hullName: string | null;
  mark: string | null;
  sharePermille: number;
  buyoutMinor: number;
  availableCashMinor: number;
  remainingShortfallMinor: number;
  progressPct: number;
  readyForBuyout: boolean;
  statementCommand: string;
  buyoutCommand: string | null;
}

function clampLegQuantity(
  goodSlug: string,
  buyUnitMinor: number,
  bookCapQty: number,
  freeKg: number,
  freeVolumeLiters: number,
  creditsMinor: number | null,
  goodsById?: ReadonlyMap<string, JobBoardGoodMassRef>,
): { qty: number; reason: LoadLimitReason; volL: number } {
  const { massKg, volumeL: volL } = resolveHaulGoodSpec(goodSlug, goodsById);
  if (massKg <= 0 || volL <= 0) return { qty: 0, reason: "volume", volL };
  const byMass = Math.floor(Math.max(0, freeKg) / massKg);
  const byVol = Math.floor(Math.max(0, freeVolumeLiters) / volL);
  const byBook = Math.max(0, bookCapQty);
  const byCredits = affordableUnits(creditsMinor, buyUnitMinor);

  let qty = byBook;
  let reason: LoadLimitReason = "book";
  if (byMass < qty) {
    qty = byMass;
    reason = "mass";
  }
  if (byVol < qty) {
    qty = byVol;
    reason = "volume";
  }
  if (byCredits < qty) {
    qty = byCredits;
    reason = "credits";
  }
  return { qty, reason, volL };
}

export function buildRoundTripCircuitPlan(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  coop?: ParsedCoopStatement | null,
  maxRows = 5,
): RoundTripCircuitRow[] {
  if (!trade?.asks?.length || !trade?.marketBulletins?.byGood) return [];

  const originHub = normalizeCorridorHubId(trade.venueId || trade.portName);
  const originPortName = trade.portName?.trim() || trade.venueId?.trim() || "Current Port";
  const creditsMinor = knownCreditsMinor(trade);

  const { freeKg, freeVolumeLiters } = freeHold(trade);
  // Full empty-hold budget for the return leg (since outbound cargo is sold at destination).
  const fullHoldKg = Math.max(1_000, Math.trunc(trade.stowage?.cargoMaxKg ?? UNITS.dray.cargo_kg));
  const fullVolumeLiters = Math.max(1_000, Math.trunc(trade.stowage?.cargoMaxL ?? UNITS.dray.cargo_l));

  const activeSharePermille =
    coop && coop.hasStatement && coop.charterStatus === "in_force" && coop.sharePermille > 0
      ? coop.sharePermille
      : 0;

  // Lowest local ask per trade commodity (excluding ship consumables).
  const localAsksByGood = new Map<
    string,
    { askMinor: number; qty: number; label: string; listingId: number | null }
  >();
  for (const ask of trade.asks) {
    const slug = normalizeGoodSlug(ask.goodId);
    if (!slug || slug === "propellant" || slug === "provisions") continue;
    if (ask.quantity <= 0 || ask.unitPriceMinor <= 0) continue;
    const prev = localAsksByGood.get(slug);
    if (!prev || ask.unitPriceMinor < prev.askMinor) {
      localAsksByGood.set(slug, {
        askMinor: ask.unitPriceMinor,
        qty: Math.trunc(ask.quantity),
        label: ask.itemName || slug.replace(/_/g, " "),
        listingId: ask.listingId && ask.listingId > 0 ? ask.listingId : null,
      });
    }
  }

  // Best local bid at origin port (for evaluating return backhauls from destination).
  const originBidByGood = new Map<string, { bidMinor: number; qty: number; label: string }>();
  for (const bid of trade.bids ?? []) {
    if (bid.funded === false) continue;
    const slug = normalizeGoodSlug(bid.goodId);
    if (!slug || slug === "propellant" || slug === "provisions") continue;
    if (bid.unitPriceMinor <= 0) continue;
    const prev = originBidByGood.get(slug);
    if (!prev || bid.unitPriceMinor > prev.bidMinor) {
      originBidByGood.set(slug, {
        bidMinor: bid.unitPriceMinor,
        qty: Math.trunc(bid.quantity),
        label: bid.itemName || slug.replace(/_/g, " "),
      });
    }
  }
  for (const [rawKey, quotes] of Object.entries(trade.marketBulletins.byGood)) {
    const slug = normalizeGoodSlug(rawKey);
    if (!slug || slug === "propellant" || slug === "provisions") continue;
    for (const q of quotes ?? []) {
      const qHub = normalizeCorridorHubId(q.portId || q.venue || q.portName);
      if (!q.isCurrentPort && qHub !== originHub) continue;
      if (q.bestBidMinor !== null && q.bestBidMinor > 0) {
        const prev = originBidByGood.get(slug);
        if (!prev || q.bestBidMinor > prev.bidMinor) {
          originBidByGood.set(slug, {
            bidMinor: q.bestBidMinor,
            qty: Math.trunc(q.bidQty),
            label: slug.replace(/_/g, " "),
          });
        }
      }
    }
  }

  // Group best outbound leg per destination port.
  const bestOutboundByDest = new Map<string, { destPortName: string; leg: RoundTripCircuitLeg }>();
  for (const [slug, ask] of localAsksByGood.entries()) {
    const quotes = trade.marketBulletins.byGood[slug] ?? [];
    for (const q of quotes) {
      if (q.isCurrentPort || q.bestBidMinor === null || q.bestBidMinor <= ask.askMinor) continue;
      const destHub = normalizeCorridorHubId(q.portId || q.venue || q.portName);
      if (!destHub || destHub === originHub) continue;
      const destPortName = q.portName || q.portId || q.venue;
      const unitMargin = q.bestBidMinor - ask.askMinor;
      const bookCap = Math.min(ask.qty, q.bidQty);
      const clamped = clampLegQuantity(slug, ask.askMinor, bookCap, freeKg, freeVolumeLiters, creditsMinor);
      if (clamped.qty <= 0) continue;
      const legProfit = unitMargin * clamped.qty;
      const leg: RoundTripCircuitLeg = {
        goodId: slug,
        itemLabel: ask.label,
        buyPortName: originPortName,
        sellPortName: destPortName,
        buyUnitMinor: ask.askMinor,
        sellUnitMinor: q.bestBidMinor,
        unitMarginMinor: unitMargin,
        recommendedQty: clamped.qty,
        limitReason: clamped.reason,
        volumePerUnitL: clamped.volL,
        legGrossProfitMinor: legProfit,
        buyListingId: ask.listingId,
        marketQuoteCommand: ask.listingId !== null ? `+market/quote ${ask.listingId}=${clamped.qty}` : null,
      };
      const prev = bestOutboundByDest.get(destHub);
      if (!prev || leg.legGrossProfitMinor > prev.leg.legGrossProfitMinor) {
        bestOutboundByDest.set(destHub, { destPortName, leg });
      }
    }
  }

  const circuits: RoundTripCircuitRow[] = [];
  for (const [destHub, outEntry] of bestOutboundByDest.entries()) {
    // Cash available at destination after selling outbound cargo.
    const destCashMinor = creditsMinor === null ? null : creditsMinor + outEntry.leg.legGrossProfitMinor;

    // Best backhaul commodity from destHub -> originHub using destination ask & origin bid.
    let bestBackhaul: RoundTripCircuitLeg | null = null;
    for (const [rawKey, quotes] of Object.entries(trade.marketBulletins.byGood)) {
      const slug = normalizeGoodSlug(rawKey);
      if (!slug || slug === "propellant" || slug === "provisions") continue;
      const originBid = originBidByGood.get(slug);
      if (!originBid) continue;
      for (const q of quotes ?? []) {
        const qHub = normalizeCorridorHubId(q.portId || q.venue || q.portName);
        if (qHub !== destHub || q.bestAskMinor === null || q.bestAskMinor <= 0) continue;
        if (originBid.bidMinor <= q.bestAskMinor) continue;
        const unitMargin = originBid.bidMinor - q.bestAskMinor;
        const bookCap = Math.min(q.askQty, originBid.qty);
        const clamped = clampLegQuantity(slug, q.bestAskMinor, bookCap, fullHoldKg, fullVolumeLiters, destCashMinor);
        if (clamped.qty <= 0) continue;
        const legProfit = unitMargin * clamped.qty;
        if (!bestBackhaul || legProfit > bestBackhaul.legGrossProfitMinor) {
          bestBackhaul = {
            goodId: slug,
            itemLabel: originBid.label,
            buyPortName: outEntry.destPortName,
            sellPortName: originPortName,
            buyUnitMinor: q.bestAskMinor,
            sellUnitMinor: originBid.bidMinor,
            unitMarginMinor: unitMargin,
            recommendedQty: clamped.qty,
            limitReason: clamped.reason,
            volumePerUnitL: clamped.volL,
            legGrossProfitMinor: legProfit,
            buyListingId: null,
            marketQuoteCommand: null,
          };
        }
      }
    }

    const grossLoopProfitMinor =
      outEntry.leg.legGrossProfitMinor + (bestBackhaul ? bestBackhaul.legGrossProfitMinor : 0);
    const coopShareDeductionMinor =
      activeSharePermille > 0 && grossLoopProfitMinor > 0
        ? Math.floor((grossLoopProfitMinor * activeSharePermille) / 1_000)
        : 0;
    const risk = resolveCorridorRisk(originHub, destHub);

    circuits.push({
      id: `${originHub}_${destHub}`,
      originPortId: originHub || "local",
      originPortName,
      destPortId: destHub,
      destPortName: outEntry.destPortName,
      corridorId: risk.corridorId,
      riskTier: risk.riskTier,
      hazardHint: risk.hazardHint,
      outbound: outEntry.leg,
      backhaul: bestBackhaul,
      grossLoopProfitMinor,
      coopSharePermille: activeSharePermille,
      coopShareDeductionMinor,
      plotRouteCommand: planTo(trade, destHub) || null,
      inspectCorridorCommand: risk.corridorId ? `@corridor/rules ${risk.corridorId}` : null,
    });
  }

  circuits.sort((a, b) => b.grossLoopProfitMinor - a.grossLoopProfitMinor);
  return circuits.slice(0, Math.max(1, maxRows));
}

export function buildCoopBuyoutForecast(
  coop: ParsedCoopStatement | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): CoopBuyoutForecast {
  const hasCharter = Boolean(coop?.hasStatement && !coop.noCharter && coop.charterStatus !== "none");
  const charterStatus = coop?.charterStatus ?? "none";
  const charterStatusLabel = coop?.charterStatusLabel ?? "No Charter";
  const buyoutMinor = Math.max(0, Math.trunc(coop?.buyoutMinor ?? 0));
  const tradeCash = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const stmtCash = coop?.hasCashAccount ? Math.max(0, Math.trunc(coop.cashAvailableMinor ?? 0)) : 0;
  const availableCashMinor = stmtCash > 0 ? Math.max(stmtCash, tradeCash) : tradeCash;
  const remainingShortfallMinor =
    hasCharter && charterStatus === "in_force" && buyoutMinor > 0
      ? Math.max(0, buyoutMinor - availableCashMinor)
      : 0;
  const progressPct =
    hasCharter && buyoutMinor > 0
      ? charterStatus === "bought_out"
        ? 100
        : Math.min(100, Math.round((Math.min(availableCashMinor, buyoutMinor) * 100) / buyoutMinor))
      : 0;
  const readyForBuyout = hasCharter && charterStatus === "in_force" && buyoutMinor > 0 && remainingShortfallMinor === 0;

  return {
    hasCharter,
    charterStatus,
    charterStatusLabel,
    hullName: coop?.hullName ?? null,
    mark: coop?.mark ?? null,
    sharePermille: coop?.sharePermille ?? 0,
    buyoutMinor,
    availableCashMinor,
    remainingShortfallMinor,
    progressPct,
    readyForBuyout,
    statementCommand: "+coop/statement",
    buyoutCommand: readyForBuyout ? "+coop/buyout" : null,
  };
}

// ── Wave OT: Bay Refit Parts Sourcing Matrix & Salvage Strip-vs-Repair Advisor ──

export type RefitPartCategory = "weapon" | "sensor" | "plant" | "core";

export interface ShippedRefitPartDef {
  partId: string;
  shortSlug: string;
  label: string;
  category: RefitPartCategory;
  worksRecipeId: string;
  massKg: number;
  volumeL: number;
  referenceMinor: number;
  /** The slot it goes into, as the hulls in `crates/tacsim/content/units` name theirs. */
  slot: string;
}

/** The slot that each part goes into, as the hulls name theirs. A plant's is `power` and a core's `core`. */
const PART_SLOTS: Readonly<Record<string, string>> = {
  cannon_105: "cannon",
  autocannon_30: "autocannon",
  laser_mk1: "laser",
  missile_lr: "missiles",
  mg_coax: "machine_gun",
  visual_mk1: "visual_sensor",
  thermal_mk1: "thermal_sensor",
  ecm_mk1: "ecm_pod",
  eccm_mk1: "eccm_pod",
};

/** All the parts that a workshop fits. */
export const SHIPPED_REFIT_PARTS: readonly ShippedRefitPartDef[] = (Object.keys(RECIPES) as RecipeId[])
  .filter((id) => goodRef(RECIPES[id].output)?.class === "part")
  .map((worksRecipeId) => {
    const { partId, massKg, volumeL, referenceMinor } = partMade(worksRecipeId);
    const [, , family, name] = partId.split(".") as [string, string, RefitPartCategory, string];
    const label = GOODS[partId].label;
    return {
      partId,
      shortSlug: family === "core" ? `core_${name}` : name,
      label: label.charAt(0).toUpperCase() + label.slice(1),
      category: family,
      worksRecipeId,
      massKg,
      volumeL,
      referenceMinor,
      slot: PART_SLOTS[name] ?? (family === "plant" ? "power" : "core"),
    };
  });

export type RefitPartSourcingVerdict =
  | "stowed"
  /** The inputs cost less than the part, and the works fee decides. */
  | "ask_fee"
  | "buy_local"
  | "craft_only"
  | "unquoted";

export interface BayRefitPartRow {
  partId: string;
  label: string;
  category: RefitPartCategory;
  massKg: number;
  volumeL: number;
  referenceMinor: number;
  stowedQty: number;
  neededByCurrentBay: boolean;
  matchingBaySlot: string | null;
  localAskListingId: number | null;
  localAskUnitMinor: number | null;
  localAskQty: number;
  worksRecipeId: string;
  worksWorkUnits: number;
  worksBomReadinessPct: number;
  worksEstimatedCostMinor: number | null;
  verdict: RefitPartSourcingVerdict;
  verdictLabel: string;
  fitCommand: string | null;
  marketQuoteCommand: string | null;
  worksQuoteCommand: string;
}

/**
 * The part that goes into `slot` of the hull in the report. A power or core slot takes one of several parts, by the
 * hull's design, which the report does not give. `words` is what the workshop said of the slot, and its `NO_PART` names
 * the part. Without it only the player's own ship is known. Null when nothing names the part.
 */
function partForSlot(
  slot: string,
  words: string | null,
  bay: Pick<ParsedBayReport, "hullRef">,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): ShippedRefitPartDef | null {
  const fits = SHIPPED_REFIT_PARTS.filter((p) => p.slot === slot.slice(slot.lastIndexOf(".") + 1));
  if (fits.length === 1) return fits[0]!;
  const said = (words ?? "").toLowerCase();
  const named = fits.find((p) => said.includes(p.label.toLowerCase()));
  if (named) return named;
  const ownShip = bay.hullRef !== null && normalizeNumericIdToken(trade?.hullId) === normalizeNumericIdToken(bay.hullRef);
  return ownShip && shipUnitKey(trade).startsWith("dray") ? (fits.find((p) => p.shortSlug === "hauler_mk1") ?? null) : null;
}

export interface BayPartsNeeded {
  /** The slot that each part goes into, by part id. */
  slots: Map<string, string>;
  /** Slots that need a part which nothing in the report names. */
  unnamed: string[];
}

/** A slot takes a part only when its own is destroyed or missing (`BayJob::Replace`). A damaged part is mended. */
export function bayPartsNeeded(
  bay: ParsedBayReport | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): BayPartsNeeded {
  const needed: BayPartsNeeded = { slots: new Map(), unnamed: [] };
  if (!bay?.hasReport) return needed;
  const wordsBySlot = new Map<string, string | null>();
  for (const comp of bay.components)
    if (comp.condition === "destroyed" || comp.condition === "missing") wordsBySlot.set(comp.name, null);
  for (const job of bay.quotedJobs) if (job.kind === "replace") wordsBySlot.set(job.target, job.storePartUnavailable);
  for (const [slot, words] of wordsBySlot) {
    const part = partForSlot(slot, words, bay, trade);
    if (!part) needed.unnamed.push(slot);
    else if (!needed.slots.has(part.partId)) needed.slots.set(part.partId, slot);
  }
  return needed;
}

export function buildBayRefitPartsPlan(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  bay?: ParsedBayReport | null,
  fallbackHullRef?: string | null,
  maxRows = 16,
): BayRefitPartRow[] {
  const stowed = collectStowedQuantities(trade);
  const hullRef = bay?.hullRef || fallbackHullRef || null;

  const neededPartIds = bayPartsNeeded(bay, trade).slots;

  const rows: BayRefitPartRow[] = [];
  for (const def of SHIPPED_REFIT_PARTS) {
    const stowedQty =
      (stowed.get(normalizeGoodSlug(def.partId)) ?? 0) +
      (stowed.get(normalizeGoodSlug(def.shortSlug)) ?? 0);

    const matchingAsks = (trade?.asks ?? [])
      .filter((a) => {
        const slug = normalizeGoodSlug(a.goodId);
        return (slug === normalizeGoodSlug(def.partId) || slug === normalizeGoodSlug(def.shortSlug)) &&
          a.quantity > 0 && a.unitPriceMinor > 0;
      })
      .slice()
      .sort((a, b) => a.unitPriceMinor - b.unitPriceMinor);
    const bestAsk = matchingAsks[0] ?? null;
    const localAskListingId = bestAsk?.listingId && bestAsk.listingId > 0 ? bestAsk.listingId : null;
    const localAskUnitMinor = bestAsk ? bestAsk.unitPriceMinor : null;
    const localAskQty = matchingAsks.reduce((acc, a) => acc + Math.max(0, Math.trunc(a.quantity)), 0);

    const bom = buildRecipeProcurementPlan(trade, def.worksRecipeId, 1);
    const worksWorkUnits = bom?.totalWorkUnits ?? 60;
    const worksBomReadinessPct = bom?.readinessPct ?? 0;
    // A works makes it only from inputs that can be had here.
    const worksEstimatedCostMinor = bom?.allLocallyBuyable ? bom.estimatedShortfallCostMinor : null;

    let verdict: RefitPartSourcingVerdict = "unquoted";
    if (stowedQty > 0) verdict = "stowed";
    else if (localAskUnitMinor !== null && worksEstimatedCostMinor !== null) {
      verdict = worksEstimatedCostMinor < localAskUnitMinor ? "ask_fee" : "buy_local";
    } else if (localAskUnitMinor !== null) {
      verdict = "buy_local";
    } else if (worksEstimatedCostMinor !== null || worksBomReadinessPct === 100) {
      verdict = "craft_only";
    }

    const verdictLabel =
      verdict === "stowed"
        ? "Stowed Ready"
        : verdict === "ask_fee"
          ? "Quote Works Fee"
          : verdict === "buy_local"
            ? "Buy Local"
            : verdict === "craft_only"
              ? "Craft at Works"
              : "Check Works";

    const neededByCurrentBay = neededPartIds.has(def.partId);
    const matchingBaySlot = neededPartIds.get(def.partId) ?? null;
    const fitCommand =
      stowedQty > 0 && hullRef && matchingBaySlot
        ? buildBayFitCommand(hullRef, matchingBaySlot, def.partId)
        : null;
    const marketQuoteCommand = localAskListingId !== null ? `+market/quote ${localAskListingId}=1` : null;
    const worksQuoteCommand = `+works/quote ${def.worksRecipeId}`;

    rows.push({
      partId: def.partId,
      label: def.label,
      category: def.category,
      massKg: def.massKg,
      volumeL: def.volumeL,
      referenceMinor: def.referenceMinor,
      stowedQty,
      neededByCurrentBay,
      matchingBaySlot,
      localAskListingId,
      localAskUnitMinor,
      localAskQty,
      worksRecipeId: def.worksRecipeId,
      worksWorkUnits,
      worksBomReadinessPct,
      worksEstimatedCostMinor,
      verdict,
      verdictLabel,
      fitCommand,
      marketQuoteCommand,
      worksQuoteCommand,
    });
  }

  rows.sort((a, b) => {
    if (a.neededByCurrentBay !== b.neededByCurrentBay) return a.neededByCurrentBay ? -1 : 1;
    const aStowed = a.stowedQty > 0 ? 1 : 0;
    const bStowed = b.stowedQty > 0 ? 1 : 0;
    if (aStowed !== bStowed) return bStowed - aStowed;
    const aLocal = a.localAskUnitMinor !== null ? 1 : 0;
    const bLocal = b.localAskUnitMinor !== null ? 1 : 0;
    if (aLocal !== bLocal) return bLocal - aLocal;
    return b.worksBomReadinessPct - a.worksBomReadinessPct || a.worksWorkUnits - b.worksWorkUnits;
  });

  return rows.slice(0, Math.max(1, maxRows));
}

export interface BayStrippablePartRow {
  componentName: string;
  section: string | null;
  condition: string;
  matchedPartId: string | null;
  matchedPartLabel: string;
  massKg: number;
  estimatedValueMinor: number;
  strippable: boolean;
  stripCommand: string | null;
}

/** `unknown` when the report does not give what the verdict needs. */
export type BayStripVsRepairVerdict = "clean" | "repair" | "strip_first" | "unknown";

export interface BayStripVsRepairPlan {
  hasReport: boolean;
  hullRef: string | null;
  hullName: string | null;
  /** The report's own price for all the work that it prices. */
  totalRepairCostMinor: number;
  /** Every part that is not destroyed, in any facility, less those that the report does not name. */
  totalIntactPartsValueMinor: number;
  totalBaleMetalsValueMinor: number;
  strippableCount: number;
  verdict: BayStripVsRepairVerdict;
  verdictLabel: string;
  verdictNote: string;
  parts: BayStrippablePartRow[];
}

/**
 * The work in the report that its `all` price leaves out. That price counts a part that the stores lack, at its list
 * price (`quote_here` in `port/bay_work/mod.rs`). It does not count a part that has no list price (`NO_PART` then names
 * the slot), rounds that nobody here holds, or work that only a workshop does.
 */
function bayWorkWithNoPrice(bay: ParsedBayReport): string[] {
  return [
    ...bay.quotedJobs
      .filter((job) => job.storePartUnavailable?.includes(` no ${job.target} in its stores`))
      .map((job) => `the part for ${job.target}`),
    ...(BAY_ROUNDS_SHORT_RE.test(bay.magazineSplitSummary ?? "") ? ["the rounds that are short"] : []),
    ...bay.elsewhereNotices.map((line) => BAY_ELSEWHERE_RE.exec(line)?.[1] ?? line),
  ];
}

export function buildBayStripVsRepairPlan(
  bay: ParsedBayReport,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  fallbackHullRef?: string | null,
): BayStripVsRepairPlan {
  const hullRef = bay.hullRef || fallbackHullRef || null;
  const totalRepairCostMinor = parseBayQuoteCreditsMinor(bay.allQuoteCost);
  const noPrice = bayWorkWithNoPrice(bay);

  const parts: BayStrippablePartRow[] = [];
  let totalIntactPartsValueMinor = 0;
  let strippableCount = 0;
  const leftOut: string[] = [];

  for (const comp of bay.components ?? []) {
    const condLower = (comp.condition ?? "").trim().toLowerCase();
    const isDestroyedOrMissing =
      condLower.includes("destroy") || condLower.includes("missing") || condLower.includes("empty") || condLower.includes("gone");
    const isDamaged =
      isDestroyedOrMissing || condLower.includes("damag") || condLower.includes("jam") || condLower.includes("crippl");
    const matched = partForSlot(comp.name, null, bay, trade);
    let estValueMinor = 0;
    if (matched) {
      const liveBid = bestSaleForGood(trade, matched.partId, 1);
      const baseVal = liveBid ? liveBid.unitMinor : matched.referenceMinor;
      estValueMinor = isDestroyedOrMissing ? 0 : isDamaged ? Math.round(baseVal * 0.4) : baseVal;
    }
    const intact = !isDestroyedOrMissing && !bay.isScrapped;
    if (intact) {
      totalIntactPartsValueMinor += estValueMinor;
      if (!matched) leftOut.push(comp.name);
    }
    const strippable = intact && bay.inWorkshop;
    if (strippable) strippableCount += 1;
    const stripCommand = strippable && hullRef ? buildBayStripCommand(hullRef, comp.name) : null;
    parts.push({
      componentName: comp.name,
      section: comp.section,
      condition: comp.condition,
      matchedPartId: matched?.partId ?? null,
      matchedPartLabel: matched?.label ?? comp.name,
      massKg: matched?.massKg ?? 0,
      estimatedValueMinor: estValueMinor,
      strippable,
      stripCommand,
    });
  }

  parts.sort((a, b) => b.estimatedValueMinor - a.estimatedValueMinor);

  let totalBaleMetalsValueMinor = 0;
  if ((bay.baleAlloysKg ?? 0) > 0) {
    const alloyUnit = bestSaleForGood(trade, "structural_alloys", 1)?.unitMinor ?? GOODS.structural_alloys.reference_minor;
    totalBaleMetalsValueMinor += Math.round(((bay.baleAlloysKg ?? 0) / 1000) * alloyUnit);
  }
  if ((bay.baleFittingsKg ?? 0) > 0) {
    const fitUnit = bestSaleForGood(trade, "industrial_parts", 1)?.unitMinor ?? GOODS.industrial_parts.reference_minor;
    totalBaleMetalsValueMinor += Math.round(((bay.baleFittingsKg ?? 0) / 1000) * fitUnit);
  }

  let verdict: BayStripVsRepairVerdict = "clean";
  let verdictLabel = "No Damage";
  let verdictNote = "Hull is intact — no strip or major repair required.";

  if (bay.hasReport && !bay.nothingNeedsDoing && totalRepairCostMinor > 0) {
    const repairText = `Repair est. (${formatMinorCreditsCompact(totalRepairCostMinor)})`;
    const hardwareText = formatMinorCreditsCompact(totalIntactPartsValueMinor);
    // Work with no price makes the repair dearer, so it can turn the first verdict and not the second. A part that is
    // left out makes the hardware dearer, so it can turn the second and not the first.
    const cheap = totalRepairCostMinor < Math.round(totalIntactPartsValueMinor * 0.8);
    if (cheap && noPrice.length === 0) {
      verdict = "repair";
      verdictLabel = "Repair Worthwhile";
      verdictNote = `${repairText} is economical relative to installed hardware (${hardwareText}).`;
    } else if (!cheap && totalIntactPartsValueMinor > 0 && leftOut.length === 0) {
      verdict = "strip_first";
      verdictLabel = "Strip Parts First";
      verdictNote = `${repairText} approaches or exceeds salvageable hardware (${hardwareText}) — strip intact parts before scrapping.${bay.inWorkshop ? "" : " Parts come off only in a workshop."}`;
    } else {
      verdict = "unknown";
      verdictNote = `${repairText} against ${hardwareText} of known hardware.`;
    }
    if (noPrice.length > 0) verdictNote += ` The repair price leaves out ${noPrice.join(", ")}: the report has no price for that.`;
  } else if (bay.hasDamage && !bay.nothingNeedsDoing) {
    verdict = "unknown";
    verdictNote = "The report has no price for the damage.";
  }
  if (verdict === "unknown") verdictLabel = "No Verdict";
  if (leftOut.length > 0)
    verdictNote += ` The parts total leaves out ${leftOut.join(", ")}: the report does not say which part is there.`;

  return {
    hasReport: bay.hasReport,
    hullRef,
    hullName: bay.hullName,
    totalRepairCostMinor,
    totalIntactPartsValueMinor,
    totalBaleMetalsValueMinor,
    strippableCount,
    verdict,
    verdictLabel,
    verdictNote,
    parts,
  };
}

// ── Wave OU: Mining Haul & Deposit Yield Advisor + Bay Ordnance & Munitions Restock Planner ──

export interface ShippedMiningOreDef {
  oreGood: string;
  label: string;
  volumeLPerTonne: number;
  referenceMinor: number;
  refineRecipeId: string | null;
  refineInQty: number;
  refineOutGood: string | null;
  refineOutQty: number;
}

/** The four ores as they come out of the ground, and what each is milled into. */
export const SHIPPED_MINING_ORES: readonly ShippedMiningOreDef[] = (
  [
    ["metal_ore", "Metal Ore"],
    ["ice_ore", "Ice Ore"],
    ["carbon_ore", "Carbon Ore"],
    ["strategic_ore", "Strategic Ore"],
  ] as const
).map(([oreGood, label]) => {
  const mill = millBatch(oreGood);
  return {
    oreGood,
    label,
    volumeLPerTonne: GOODS[oreGood].volume_l,
    referenceMinor: GOODS[oreGood].reference_minor,
    refineRecipeId: mill?.recipeId ?? null,
    refineInQty: mill?.inQty ?? 0,
    refineOutGood: mill?.outGood ?? null,
    refineOutQty: mill?.outQty ?? 0,
  };
});

export interface MiningOreYieldRow {
  oreGood: string;
  label: string;
  volumeLPerTonne: number;
  liveBidUnitMinor: number;
  isLiveQuote: boolean;
  bestBuyerPort: string;
  maxFullHoldTonnes: number;
  fullHoldRawValueMinor: number;
  /** What the refined hold sells for, before the works fee. */
  fullHoldRefinedValueMinor: number | null;
  stowedTonnes: number;
  stowedRawValueMinor: number;
  worksQuoteCommand: string | null;
}

export interface MiningClaimUrgencySummary {
  totalClaims: number;
  renewalReadyCount: number;
  workFloorRemainingTonnes: number;
  topClaimSite: string | null;
  topClaimBlock: string | null;
  topClaimWorkedPct: number;
  topClaimPlotCommand: string | null;
  topClaimRenewCommand: string | null;
}

export interface MiningYieldAdvisorPlan {
  ores: MiningOreYieldRow[];
  claimsUrgency: MiningClaimUrgencySummary;
  bestOreGood: string | null;
  bestOreLabel: string | null;
  bestFullHoldRevenueMinor: number;
  totalStowedOreValueMinor: number;
  refreshClaimsCommand: string;
}

export function buildMiningYieldAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  miningClaims?: ParsedClaimsPortfolio | null,
): MiningYieldAdvisorPlan {
  const stowed = collectStowedQuantities(trade);
  const fullMassT = Math.max(1, Math.floor((trade?.stowage?.cargoMaxKg ?? UNITS.dray.cargo_kg) / 1_000));
  const fullVolL = Math.max(1_000, Math.trunc(trade?.stowage?.cargoMaxL ?? UNITS.dray.cargo_l));

  const ores: MiningOreYieldRow[] = [];
  let totalStowedOreValueMinor = 0;

  for (const def of SHIPPED_MINING_ORES) {
    const byVolT = Math.max(1, Math.floor(fullVolL / Math.max(1, def.volumeLPerTonne)));
    const maxFullHoldTonnes = Math.max(1, Math.min(fullMassT, byVolT));

    const liveBid = bestSaleForGood(trade, def.oreGood, maxFullHoldTonnes);
    const liveBidUnitMinor = liveBid ? liveBid.unitMinor : def.referenceMinor;
    const isLiveQuote = liveBid !== null;
    const bestBuyerPort = liveBid?.portName ?? "Reference";
    const rawValueMinor = (tonnes: number): number =>
      bestSaleForGood(trade, def.oreGood, tonnes)?.valueMinor ?? def.referenceMinor * tonnes;
    const fullHoldRawValueMinor = rawValueMinor(maxFullHoldTonnes);

    let fullHoldRefinedValueMinor: number | null = null;
    let worksQuoteCommand: string | null = null;
    const stowedTonnes = stowed.get(def.oreGood) ?? 0;
    const stowedRawValueMinor = rawValueMinor(stowedTonnes);
    totalStowedOreValueMinor += stowedRawValueMinor;

    if (def.refineRecipeId && def.refineOutGood && def.refineInQty > 0) {
      const batches = Math.floor(maxFullHoldTonnes / def.refineInQty);
      const outBid = bestSaleForGood(trade, def.refineOutGood, batches * def.refineOutQty);
      if (outBid) {
        const rem = maxFullHoldTonnes - batches * def.refineInQty;
        fullHoldRefinedValueMinor = outBid.valueMinor + rawValueMinor(rem);
      }
      const qBatches = Math.max(1, Math.floor(stowedTonnes / def.refineInQty));
      worksQuoteCommand = `+works/quote ${def.refineRecipeId} ${qBatches}`;
    }

    ores.push({
      oreGood: def.oreGood,
      label: def.label,
      volumeLPerTonne: def.volumeLPerTonne,
      liveBidUnitMinor,
      isLiveQuote,
      bestBuyerPort,
      maxFullHoldTonnes,
      fullHoldRawValueMinor,
      fullHoldRefinedValueMinor,
      stowedTonnes,
      stowedRawValueMinor,
      worksQuoteCommand,
    });
  }

  ores.sort((a, b) => b.fullHoldRawValueMinor - a.fullHoldRawValueMinor);

  const claimList = miningClaims?.claims ?? [];
  let renewalReadyCount = 0;
  let workFloorRemainingTonnes = 0;
  let topClaim: ParsedMiningClaim | null = null;
  for (const cl of claimList) {
    if (cl.canRenew) renewalReadyCount += 1;
    const remT = Math.max(0, cl.floorT - cl.workedT);
    workFloorRemainingTonnes += remT;
    if (!topClaim) topClaim = cl;
    else if (cl.canRenew && !topClaim.canRenew) topClaim = cl;
    else if (cl.canRenew === topClaim.canRenew && cl.workedPct < topClaim.workedPct) topClaim = cl;
  }

  const bestOre = ores[0] ?? null;
  return {
    ores,
    claimsUrgency: {
      totalClaims: claimList.length,
      renewalReadyCount,
      workFloorRemainingTonnes,
      topClaimSite: topClaim?.site ?? null,
      topClaimBlock: topClaim?.block ?? null,
      topClaimWorkedPct: topClaim?.workedPct ?? 0,
      topClaimPlotCommand: topClaim?.plotCommand ?? null,
      topClaimRenewCommand: topClaim?.canRenew ? topClaim.renewCommand : null,
    },
    bestOreGood: bestOre?.oreGood ?? null,
    bestOreLabel: bestOre?.label ?? null,
    bestFullHoldRevenueMinor: bestOre?.fullHoldRawValueMinor ?? 0,
    totalStowedOreValueMinor,
    refreshClaimsCommand: "+claim/list",
  };
}

export interface ShippedMunitionDef {
  goodId: GoodId;
  label: string;
  ledgerUnit: string;
  roundsPerUnit: number;
  massKg: number;
  volumeL: number;
  referenceMinor: number;
  worksRecipeId: string;
  worksOutputUnits: number;
  matchKeywords: readonly string[];
}

/** The seven munitions goods, and the words by which a magazine names its rounds. */
export const SHIPPED_MUNITIONS: readonly ShippedMunitionDef[] = (
  [
    ["ap_30", ["30", "autocannon", "ap_30"]],
    ["ball_762", ["coax", "mg", "762", "machine"]],
    ["he_105", ["105", "cannon", "main_gun", "he_105"]],
    ["missile", ["missile", "rack", "launcher", "atgm"]],
    ["pd_box", ["pdc", "pd_", "point_defense", "rotary"]],
    ["spinal_round", ["spinal", "rail"]],
    ["torpedo", ["torp", "torpedo"]],
  ] as const
).map(([worksRecipeId, matchKeywords]) => {
  const { label, output, output_qty } = RECIPES[worksRecipeId];
  const good = GOODS[output as GoodId];
  return {
    goodId: output as GoodId,
    label,
    ledgerUnit: good.unit,
    roundsPerUnit: good.rounds_per_unit ?? 1,
    massKg: good.mass_kg,
    volumeL: good.volume_l,
    referenceMinor: good.reference_minor,
    worksRecipeId,
    worksOutputUnits: output_qty,
    matchKeywords,
  };
});

export interface MunitionsRestockRow {
  goodId: string;
  label: string;
  ledgerUnit: string;
  roundsPerUnit: number;
  missingRoundsInBay: number;
  unitsNeededForBay: number;
  stowedUnits: number;
  shortfallUnits: number;
  localAskListingId: number | null;
  localAskUnitMinor: number | null;
  localAskQty: number;
  buyShortfallCostMinor: number;
  worksRecipeId: string;
  worksBatchesNeeded: number;
  worksOutputUnitsTotal: number;
  worksWorkUnits: number;
  worksBomReadinessPct: number;
  worksEstimatedCostMinor: number | null;
  verdict: RefitPartSourcingVerdict;
  verdictLabel: string;
  marketQuoteCommand: string | null;
  worksQuoteCommand: string;
}

export interface MunitionsRestockPlan {
  hullRef: string | null;
  hasAnyBayAmmoShortage: boolean;
  totalShortfallUnits: number;
  totalEstimatedBuyCostMinor: number;
  bayRearmCommand: string | null;
  rows: MunitionsRestockRow[];
}

function matchMunitionDef(rawComponentName: string | null | undefined): ShippedMunitionDef | null {
  const s = (rawComponentName ?? "").trim().toLowerCase();
  if (!s) return null;
  for (const m of SHIPPED_MUNITIONS) {
    if (m.goodId === s || m.worksRecipeId === s) return m;
  }
  for (const m of SHIPPED_MUNITIONS) {
    if (m.matchKeywords.some((kw) => s.includes(kw))) return m;
  }
  return null;
}

export function buildMunitionsRestockPlan(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  bay?: ParsedBayReport | null,
  fallbackHullRef?: string | null,
): MunitionsRestockPlan {
  const stowed = collectStowedQuantities(trade);
  const hullRef = bay?.hullRef || fallbackHullRef || null;

  const missingRoundsByGood = new Map<string, number>();
  let hasAnyBayAmmoShortage = Boolean(bay?.hasShortAmmo);
  if (bay?.hasReport) {
    for (const comp of bay.components ?? []) {
      if (comp.ammoCurrent === null || comp.ammoMax === null || comp.ammoMax <= comp.ammoCurrent) continue;
      hasAnyBayAmmoShortage = true;
      const matched = matchMunitionDef(comp.name);
      if (matched) {
        const missing = comp.ammoMax - comp.ammoCurrent;
        missingRoundsByGood.set(matched.goodId, (missingRoundsByGood.get(matched.goodId) ?? 0) + missing);
      }
    }
  }

  const rows: MunitionsRestockRow[] = [];
  let totalShortfallUnits = 0;
  let totalEstimatedBuyCostMinor = 0;

  for (const def of SHIPPED_MUNITIONS) {
    const missingRounds = missingRoundsByGood.get(def.goodId) ?? 0;
    const unitsNeededForBay =
      missingRounds > 0 ? Math.ceil(missingRounds / Math.max(1, def.roundsPerUnit)) : 0;
    const stowedUnits = stowed.get(def.goodId) ?? 0;
    const shortfallUnits = Math.max(0, unitsNeededForBay - stowedUnits);
    totalShortfallUnits += shortfallUnits;

    const matchingAsks = (trade?.asks ?? [])
      .filter((a) => normalizeGoodSlug(a.goodId) === def.goodId && a.quantity > 0 && a.unitPriceMinor > 0)
      .slice()
      .sort((a, b) => a.unitPriceMinor - b.unitPriceMinor);
    const bestAsk = matchingAsks[0] ?? null;
    const localAskListingId = bestAsk?.listingId && bestAsk.listingId > 0 ? bestAsk.listingId : null;
    const localAskUnitMinor = bestAsk ? bestAsk.unitPriceMinor : null;
    const localAskQty = matchingAsks.reduce((acc, a) => acc + Math.max(0, Math.trunc(a.quantity)), 0);

    const targetQtyForQuote = shortfallUnits > 0 ? shortfallUnits : 1;
    const buyShortfallCostMinor = costOfNeed(trade, def.goodId, shortfallUnits);
    totalEstimatedBuyCostMinor += buyShortfallCostMinor;

    const worksBatchesNeeded =
      shortfallUnits > 0 ? Math.max(1, Math.ceil(shortfallUnits / Math.max(1, def.worksOutputUnits))) : 1;
    const bom = buildRecipeProcurementPlan(trade, def.worksRecipeId, worksBatchesNeeded);
    const worksWorkUnits = bom?.totalWorkUnits ?? 122 * worksBatchesNeeded;
    const worksBomReadinessPct = bom?.readinessPct ?? 0;
    const worksEstimatedCostMinor = bom?.allLocallyBuyable ? bom.estimatedShortfallCostMinor : null;

    let verdict: RefitPartSourcingVerdict = "unquoted";
    if (unitsNeededForBay > 0 && shortfallUnits === 0) verdict = "stowed";
    else if (localAskUnitMinor !== null && worksEstimatedCostMinor !== null) {
      const buyBatchEquiv = costOfNeed(trade, def.goodId, worksBatchesNeeded * def.worksOutputUnits);
      verdict = worksEstimatedCostMinor < buyBatchEquiv ? "ask_fee" : "buy_local";
    } else if (localAskUnitMinor !== null) {
      verdict = "buy_local";
    } else if (worksEstimatedCostMinor !== null || worksBomReadinessPct === 100) {
      verdict = "craft_only";
    }

    const verdictLabel =
      verdict === "stowed"
        ? "Stowed Ready"
        : verdict === "ask_fee"
          ? "Quote Works Fee"
          : verdict === "buy_local"
            ? "Buy Local"
            : verdict === "craft_only"
              ? "Craft at Works"
              : "Check Works";

    const quoteQty = bestAsk ? Math.max(1, Math.min(targetQtyForQuote, Math.trunc(bestAsk.quantity))) : 0;
    const marketQuoteCommand =
      localAskListingId !== null && quoteQty > 0 ? `+market/quote ${localAskListingId}=${quoteQty}` : null;
    const worksQuoteCommand =
      worksBatchesNeeded > 1 ? `+works/quote ${def.worksRecipeId} ${worksBatchesNeeded}` : `+works/quote ${def.worksRecipeId}`;

    rows.push({
      goodId: def.goodId,
      label: def.label,
      ledgerUnit: def.ledgerUnit,
      roundsPerUnit: def.roundsPerUnit,
      missingRoundsInBay: missingRounds,
      unitsNeededForBay,
      stowedUnits,
      shortfallUnits,
      localAskListingId,
      localAskUnitMinor,
      localAskQty,
      buyShortfallCostMinor,
      worksRecipeId: def.worksRecipeId,
      worksBatchesNeeded,
      worksOutputUnitsTotal: worksBatchesNeeded * def.worksOutputUnits,
      worksWorkUnits,
      worksBomReadinessPct,
      worksEstimatedCostMinor,
      verdict,
      verdictLabel,
      marketQuoteCommand,
      worksQuoteCommand,
    });
  }

  rows.sort((a, b) => {
    const aNeed = a.unitsNeededForBay > 0 ? 1 : 0;
    const bNeed = b.unitsNeededForBay > 0 ? 1 : 0;
    if (aNeed !== bNeed) return bNeed - aNeed;
    if (a.shortfallUnits !== b.shortfallUnits) return b.shortfallUnits - a.shortfallUnits;
    const aLoc = a.localAskUnitMinor !== null ? 1 : 0;
    const bLoc = b.localAskUnitMinor !== null ? 1 : 0;
    return bLoc - aLoc;
  });

  return {
    hullRef,
    hasAnyBayAmmoShortage,
    totalShortfallUnits,
    totalEstimatedBuyCostMinor,
    bayRearmCommand: buildQuotedBayOrder(bay, ["rearm"]),
    rows,
  };
}

// ── Wave OV: Stowed Cargo Portfolio Liquidation & Cross-Port Arbitrage + Port Locker Rent Advisor ──

export type CargoBestAction = "sell_local" | "haul_remote" | "hold_no_bid";

export interface CargoLiquidationRow {
  goodId: string;
  label: string;
  holdQty: number;
  lockerQty: number;
  totalQty: number;
  localBidListingId: number | null;
  localBidUnitMinor: number | null;
  localBidQty: number;
  /** What `sellLocalCommand` sells: from the hold docked here, into the best bid. */
  localSellQty: number;
  localValueMinor: number;
  /** Units, hold and locker together, that no bid at this port wants. */
  localUnsoldQty: number;
  remoteBestPortId: string | null;
  remoteBestPortName: string | null;
  remoteBestBidMinor: number | null;
  remoteValueMinor: number | null;
  /** Units that the best other port does not want at its best price. */
  remoteUnsoldQty: number;
  haulUpliftMinor: number | null;
  corridorRiskTier: CorridorRiskTier;
  corridorHazardHint: string;
  refineRecipeId: string | null;
  refineBatches: number;
  /** What the refined goods sell for, before the works fee: no part of the best strategy. */
  refinedValueMinor: number | null;
  bestAction: CargoBestAction;
  bestActionLabel: string;
  bestValueMinor: number;
  sellLocalCommand: string | null;
  /** What `sellLockerCommand` sells: from the locker, into a player's own bid. */
  lockerSellQty: number;
  sellLockerCommand: string | null;
  /** What `loadLockerCommand` moves to the hold, to sell it from there into a port house's bid. */
  loadLockerQty: number;
  loadLockerCommand: string | null;
  plotHaulCommand: string | null;
  refineQuoteCommand: string | null;
}

export interface CargoLiquidationPlan {
  totalLocalValueMinor: number;
  totalBestStrategyValueMinor: number;
  totalUnrealizedUpliftMinor: number;
  rows: CargoLiquidationRow[];
}

export type LockerEconomicsStatus = "closed" | "arrears" | "high_drag" | "empty_open" | "healthy";

export interface LockerEconomicsAdvisor {
  isOpen: boolean;
  massKg: number;
  massLimitKg: number;
  volumeL: number;
  volumeLimitL: number;
  utilizationPct: number;
  bindingConstraint: "Mass" | "Volume";
  startedTonnes: number;
  dailyRentMinor: number;
  arrearsMinor: number;
  totalLockerValueMinor: number;
  lockerUnrealizedUpliftMinor: number;
  monthlyRentDragPct: number;
  breakEvenHoldDays: number | null;
  status: LockerEconomicsStatus;
  statusLabel: string;
  advisoryNote: string;
  checkLockerCommand: string;
  openLockerCommand: string | null;
  checkDebtsCommand: string | null;
}

/** What a cargo is best milled into: one good alone, but for alloys, whose fittings take some carbon ore too. */
function primaryRefine(good: string): MillBatch | null {
  if (good !== "structural_alloys") return millBatch(good);
  const { output, output_qty } = RECIPES.fittings;
  return {
    recipeId: "fittings",
    inQty: inputQty("fittings", good),
    outGood: output as GoodId,
    outQty: output_qty,
  };
}

export function buildCargoLiquidationPlan(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): CargoLiquidationPlan {
  const originHub = normalizeCorridorHubId(trade?.venueId || trade?.portName);
  const holdMap = new Map<string, number>();
  const lockerMap = new Map<string, number>();

  for (const row of trade?.stowage?.cargoLines ?? []) {
    const slug = normalizeGoodSlug(row.good);
    const q = Math.max(0, Math.trunc(row.qty || 0));
    if (!slug || q <= 0 || slug === "propellant" || slug === "provisions") continue;
    holdMap.set(slug, (holdMap.get(slug) ?? 0) + q);
  }
  if (trade?.locker?.open) {
    for (const row of trade.locker.items ?? []) {
      const slug = normalizeGoodSlug(row.good);
      const q = Math.max(0, Math.trunc(row.qty || 0));
      if (!slug || q <= 0 || slug === "propellant" || slug === "provisions") continue;
      lockerMap.set(slug, (lockerMap.get(slug) ?? 0) + q);
    }
  }

  const allGoods = new Set<string>([...holdMap.keys(), ...lockerMap.keys()]);
  const rows: CargoLiquidationRow[] = [];
  let totalLocalValueMinor = 0;
  let totalBestStrategyValueMinor = 0;

  for (const slug of allGoods) {
    const holdQty = holdMap.get(slug) ?? 0;
    const lockerQty = lockerMap.get(slug) ?? 0;
    const totalQty = holdQty + lockerQty;
    if (totalQty <= 0) continue;

    // Best funded local bid
    const localBids = (trade?.bids ?? [])
      .filter((b) => b.funded !== false && normalizeGoodSlug(b.goodId) === slug && b.unitPriceMinor > 0)
      .slice()
      .sort((a, b) => b.unitPriceMinor - a.unitPriceMinor);
    const bestLocalBid = localBids[0] ?? null;
    const localBidListingId =
      bestLocalBid?.listingId && bestLocalBid.listingId > 0 ? bestLocalBid.listingId : null;
    const localBidUnitMinor = bestLocalBid ? bestLocalBid.unitPriceMinor : null;
    const localBidQty = bestLocalBid ? Math.max(0, Math.trunc(bestLocalBid.quantity)) : 0;
    const sale = planLocalSale(trade, slug, bestLocalBid);
    const localLevels = localBidLevels(trade, slug);
    const { filledQty: localSoldQty, totalMinor: localValueMinor } = priceFromBook(localLevels, totalQty);

    // Best remote port bid from published bulletins
    const remoteQuotes = (trade?.marketBulletins?.byGood?.[slug] ?? []).filter((q) => !q.isCurrentPort);
    const remote = bestPaying(remoteQuotes, totalQty, quotedBid);
    const remoteSoldQty = remote ? Math.min(totalQty, remote.bidQty) : 0;
    const remoteBestBidMinor = remote?.bestBidMinor ?? null;
    const remoteValueMinor = remoteBestBidMinor !== null ? remoteBestBidMinor * remoteSoldQty : null;
    const remoteUnsoldQty = remote ? totalQty - remoteSoldQty : 0;
    const remoteBestPortId = remote ? normalizeCorridorHubId(remote.portId || remote.venue || remote.portName) : null;
    const remoteBestPortName = remote ? remote.portName || remote.portId || remote.venue : null;
    const haulUpliftMinor =
      remoteValueMinor !== null && localBidUnitMinor !== null
        ? remoteValueMinor - localValueMinor
        : remoteValueMinor;
    const risk = remoteBestPortId
      ? resolveCorridorRisk(originHub, remoteBestPortId)
      : { corridorId: null, riskTier: "low" as CorridorRiskTier, hazardHint: "local lane" };

    // Optional Stage-1 refining valuation
    const refSpec = primaryRefine(slug);
    let refineRecipeId: string | null = null;
    let refineBatches = 0;
    let refinedValueMinor: number | null = null;
    if (refSpec) {
      refineRecipeId = refSpec.recipeId;
      refineBatches = Math.floor(totalQty / refSpec.inQty);
      if (refineBatches > 0) {
        const outBid = bestSaleForGood(trade, refSpec.outGood, refineBatches * refSpec.outQty);
        if (outBid) {
          const rem = totalQty - refineBatches * refSpec.inQty;
          refinedValueMinor = outBid.valueMinor + (bestSaleForGood(trade, slug, rem)?.valueMinor ?? 0);
        }
      }
    }

    let bestAction: CargoBestAction = "hold_no_bid";
    let bestValueMinor = 0;
    if (localValueMinor > 0) {
      bestAction = "sell_local";
      bestValueMinor = localValueMinor;
    }
    if (remoteValueMinor !== null && remoteValueMinor > bestValueMinor) {
      bestAction = "haul_remote";
      bestValueMinor = remoteValueMinor;
    }

    const bestActionLabel =
      bestAction === "haul_remote" ? "Haul Remote" : bestAction === "sell_local" ? "Sell Local" : "No Local Bid";

    const plotHaulCommand = planTo(trade, remoteBestPortId) || null;
    const refineQuoteCommand =
      refineRecipeId && refineBatches > 0 ? `+works/quote ${refineRecipeId} ${refineBatches}` : null;

    totalLocalValueMinor += localValueMinor;
    totalBestStrategyValueMinor += bestValueMinor;

    rows.push({
      goodId: slug,
      label: bestLocalBid?.itemName || slug.replace(/_/g, " "),
      holdQty,
      lockerQty,
      totalQty,
      localBidListingId,
      localBidUnitMinor,
      localBidQty,
      localSellQty: sale.sellQty,
      localValueMinor,
      localUnsoldQty: totalQty - localSoldQty,
      remoteBestPortId,
      remoteBestPortName,
      remoteBestBidMinor,
      remoteValueMinor,
      remoteUnsoldQty,
      haulUpliftMinor,
      corridorRiskTier: risk.riskTier,
      corridorHazardHint: risk.hazardHint,
      refineRecipeId,
      refineBatches,
      refinedValueMinor,
      bestAction,
      bestActionLabel,
      bestValueMinor,
      sellLocalCommand: sale.sellCommand,
      lockerSellQty: sale.lockerSellQty,
      sellLockerCommand: sale.sellLockerCommand,
      loadLockerQty: sale.loadQty,
      loadLockerCommand: sale.loadCommand,
      plotHaulCommand,
      refineQuoteCommand,
    });
  }

  rows.sort((a, b) => b.bestValueMinor - a.bestValueMinor || b.totalQty - a.totalQty);
  return {
    totalLocalValueMinor,
    totalBestStrategyValueMinor,
    totalUnrealizedUpliftMinor: Math.max(0, totalBestStrategyValueMinor - totalLocalValueMinor),
    rows,
  };
}

/** The part of the plan's best value that the hold's stock, or the locker's, stands for. */
function valueShareMinor(
  plan: CargoLiquidationPlan | null | undefined,
  stock: "holdQty" | "lockerQty",
): number {
  return (plan?.rows ?? []).reduce(
    (sum, row) => sum + Math.round((row.bestValueMinor * row[stock]) / row.totalQty),
    0,
  );
}

export function buildLockerEconomicsAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  liquidation?: CargoLiquidationPlan | null,
): LockerEconomicsAdvisor {
  const lk = trade?.locker;
  const isOpen = Boolean(lk?.open);
  const massKg = Math.max(0, Math.trunc(lk?.massKg ?? 0));
  const massLimitKg = Math.max(1_000, Math.trunc(lk?.massLimitKg ?? CONSTANTS.locker_kg));
  const volumeL = Math.max(0, Math.trunc(lk?.volumeL ?? 0));
  const volumeLimitL = Math.max(1_000, Math.trunc(lk?.volumeLimitL ?? CONSTANTS.locker_l));
  const massPct = Math.min(100, Math.round((massKg * 100) / massLimitKg));
  const volPct = Math.min(100, Math.round((volumeL * 100) / volumeLimitL));
  const utilizationPct = Math.max(massPct, volPct);
  const bindingConstraint: "Mass" | "Volume" = volPct > massPct ? "Volume" : "Mass";

  const startedTonnes = massKg > 0 ? Math.ceil(massKg / 1_000) : 0;
  // Server `locker.rs`: 1 cr/IC day per started tonne (100 minor/t/day).
  const dailyRentMinor = isOpen
    ? Math.max(0, Math.trunc(lk?.rateMinor ?? 0)) || startedTonnes * 100
    : 0;
  const arrearsMinor = isOpen ? Math.max(0, Math.trunc(lk?.arrearsMinor ?? 0)) : 0;

  let totalLockerValueMinor = 0;
  let lockerUnrealizedUpliftMinor = 0;
  if (isOpen) {
    const liq = liquidation ?? buildCargoLiquidationPlan(trade);
    totalLockerValueMinor = valueShareMinor(liq, "lockerQty");
    for (const row of liq.rows) {
      if (row.lockerQty <= 0 || row.totalQty <= 0) continue;
      const frac = row.lockerQty / row.totalQty;
      const uplift = Math.max(0, row.bestValueMinor - row.localValueMinor);
      lockerUnrealizedUpliftMinor += Math.round(uplift * frac);
    }
  }

  const monthlyRentDragPct =
    dailyRentMinor > 0 && totalLockerValueMinor > 0
      ? Math.round((dailyRentMinor * 30 * 100) / totalLockerValueMinor)
      : 0;
  const breakEvenHoldDays =
    dailyRentMinor > 0 && lockerUnrealizedUpliftMinor > 0
      ? Math.floor(lockerUnrealizedUpliftMinor / dailyRentMinor)
      : null;

  let status: LockerEconomicsStatus = "closed";
  const unread = isLockerUnread(trade);
  let statusLabel = unread ? "Not Known" : "No Locker";
  let advisoryNote = unread
    ? LOCKER_UNREAD
    : `Open a port locker (+locker/open) to stage up to ${tonnes(CONSTANTS.locker_kg)} t / ${CONSTANTS.locker_l / 1000} m³ at ${CONSTANTS.locker_minor_per_t_day / 100} cr/t per IC day.`;

  if (isOpen) {
    if (arrearsMinor > 0) {
      status = "arrears";
      statusLabel = "Arrears Due";
      advisoryNote = `Locker owes ${formatMinorCreditsCompact(arrearsMinor)} in unpaid rent — fund your account and run +locker to clear arrears.`;
    } else if (massKg === 0 && (lk?.items?.length ?? 0) === 0) {
      status = "empty_open";
      statusLabel = "Empty Locker";
      advisoryNote = "Locker is open and empty (0 cr/day rent while empty). Ready to receive buys or overflow cargo.";
    } else if (monthlyRentDragPct >= 15) {
      status = "high_drag";
      statusLabel = "High Rent Drag";
      advisoryNote = `30-day rent eats ~${monthlyRentDragPct}% of locker inventory value — sell locally or load out soon.`;
    } else {
      status = "healthy";
      statusLabel = "Healthy Storage";
      advisoryNote =
        breakEvenHoldDays !== null
          ? `Storage rent (${formatMinorCreditsCompact(dailyRentMinor)}/day) stays profitable for up to ${breakEvenHoldDays} IC day(s) of holding uplift.`
          : `Storage rent is ${formatMinorCreditsCompact(dailyRentMinor)}/day (${utilizationPct}% ${bindingConstraint.toLowerCase()}-bound).`;
    }
  }

  return {
    isOpen,
    massKg,
    massLimitKg,
    volumeL,
    volumeLimitL,
    utilizationPct,
    bindingConstraint,
    startedTonnes,
    dailyRentMinor,
    arrearsMinor,
    totalLockerValueMinor,
    lockerUnrealizedUpliftMinor,
    monthlyRentDragPct,
    breakEvenHoldDays,
    status,
    statusLabel,
    advisoryNote,
    checkLockerCommand: "+locker",
    openLockerCommand: !isOpen && !unread ? "+locker/open" : null,
    checkDebtsCommand: arrearsMinor > 0 ? "+debts" : null,
  };
}

// ── Wave OW: Active Industry Order Queue Aggregator & Local Market-Making Spread Advisor ──

export interface IndustryQueueMaterialShortfall {
  goodId: string;
  totalNeededQty: number;
  stowedQty: number;
  netShortfallQty: number;
  bestAskListingId: number | null;
  localAvailableQty: number;
  estimatedBuyCostMinor: number | null;
  quoteQty: number;
  marketQuoteCommand: string | null;
}

export interface IndustryQueueOrderSummary {
  orderId: string;
  facility: "works" | "yard";
  recipe: string;
  quantity: number;
  phase: ParsedIndustryOrderCard["phase"];
  /** Whether the stock that a delivery takes from has some of the bill (`deskStockLines`). */
  canDeliverHeld: boolean;
  deliverCommand: string | null;
  /** With a ship docked here, bill goods in the locker can be delivered only once they are in its hold. */
  loadFromLockerCommand: string | null;
  buyCommand: string;
  collectCommand: string;
}

export interface IndustryQueueTrackerPlan {
  activeOrderCount: number;
  readyCount: number;
  needsBillCount: number;
  runningCount: number;
  queuedCount: number;
  deliverableOrderCount: number;
  priorityActionLabel: string | null;
  priorityActionCommand: string | null;
  priorityRequiresConfirm: boolean;
  totalEstimatedShortfallCostMinor: number | null;
  creditsMinor: number;
  affordable: boolean;
  creditShortfallMinor: number;
  orders: IndustryQueueOrderSummary[];
  consolidatedShortfalls: IndustryQueueMaterialShortfall[];
  refreshWorksCommand: string;
  refreshYardCommand: string;
}

export function buildIndustryQueueTracker(
  orders: readonly ParsedIndustryOrderCard[] | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): IndustryQueueTrackerPlan {
  const stowed = collectStowedQuantities(trade);
  const held = unitsByGood(deskStockLines(trade), deliverableUnits);
  const loadable = unitsByGood(shipDockedHere(trade) ? lockerLines(trade) : [], (line) => line.movableQty ?? 0);
  const creditsMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const activeOrders = (orders ?? []).filter((o) => o.phase !== "closed");

  let readyCount = 0;
  let needsBillCount = 0;
  let runningCount = 0;
  let queuedCount = 0;
  let deliverableOrderCount = 0;

  let priorityActionLabel: string | null = null;
  let priorityActionCommand: string | null = null;
  let priorityRequiresConfirm = false;

  const neededByGood = new Map<string, number>();
  const orderSummaries: IndustryQueueOrderSummary[] = [];
  let firstBuy: ParsedIndustryOrderCard | null = null;

  for (const ord of activeOrders) {
    if (ord.phase === "ready") readyCount += 1;
    else if (ord.phase === "needs_bill") needsBillCount += 1;
    else if (ord.phase === "running") runningCount += 1;
    else if (ord.phase === "queued") queuedCount += 1;

    let deliverableLines = 0;
    let firstDeliverCmd: string | null = null;
    let loadFromLockerCommand: string | null = null;
    let goodsCoverBill = (ord.shortfalls ?? []).length > 0;
    const prefix = ord.facility === "yard" ? "+yard" : "+works";

    if (ord.phase === "needs_bill") {
      for (const sf of ord.shortfalls ?? []) {
        const slug = normalizeGoodSlug(sf.goodSlug);
        const req = Math.max(0, Math.trunc(sf.requiredQty || 0));
        if (!slug || req <= 0) continue;
        neededByGood.set(slug, (neededByGood.get(slug) ?? 0) + req);
        const have = held.get(slug) ?? 0;
        if (have < req) loadFromLockerCommand ??= lockerToHoldMove(trade, slug, req - have)?.command ?? null;
        if (have + (loadable.get(slug) ?? 0) < req) goodsCoverBill = false;
        if (have > 0) {
          deliverableLines += 1;
          if (!firstDeliverCmd) {
            firstDeliverCmd = `${prefix}/deliver ${ord.orderId}=${slug} ${Math.min(have, req)}`;
          }
        }
      }
    }

    const canDeliverHeld = deliverableLines > 0;
    if (canDeliverHeld) deliverableOrderCount += 1;
    if (ord.phase === "needs_bill" && ord.buyCommand && !goodsCoverBill) firstBuy ??= ord;
    const deliverCommand =
      deliverableLines >= 2 ? `${prefix}/deliver ${ord.orderId}=all` : firstDeliverCmd;

    orderSummaries.push({
      orderId: ord.orderId,
      facility: ord.facility,
      recipe: ord.recipe,
      quantity: ord.quantity,
      phase: ord.phase,
      canDeliverHeld,
      deliverCommand,
      loadFromLockerCommand,
      buyCommand: ord.buyCommand,
      collectCommand: ord.collectCommand,
    });
  }

  // Pick single highest-leverage next action: Collect > Deliver Held > Load from Locker > Buy Bill, which
  // is never the advice for an order whose goods the player already has.
  const firstReady = orderSummaries.find((o) => o.phase === "ready" && o.collectCommand);
  const firstDeliver = orderSummaries.find((o) => o.canDeliverHeld && o.deliverCommand);
  const firstLoad = orderSummaries.find((o) => o.loadFromLockerCommand);
  if (firstReady) {
    priorityActionLabel = `Collect #${firstReady.orderId} (${firstReady.recipe})`;
    priorityActionCommand = firstReady.collectCommand;
    priorityRequiresConfirm = false;
  } else if (firstDeliver) {
    priorityActionLabel = `Deliver Held to #${firstDeliver.orderId}`;
    priorityActionCommand = firstDeliver.deliverCommand;
    priorityRequiresConfirm = false;
  } else if (firstLoad) {
    priorityActionLabel = `Load Locker Goods for #${firstLoad.orderId}`;
    priorityActionCommand = firstLoad.loadFromLockerCommand;
    priorityRequiresConfirm = false;
  } else if (firstBuy) {
    priorityActionLabel = `Buy Bill for #${firstBuy.orderId}`;
    priorityActionCommand = firstBuy.buyCommand;
    priorityRequiresConfirm = true;
  }

  const consolidatedShortfalls: IndustryQueueMaterialShortfall[] = [];
  let costKnown = true;
  let costSum = 0;

  for (const [slug, totalNeededQty] of neededByGood.entries()) {
    const stowedQty = stowed.get(slug) ?? 0;
    const netShortfallQty = Math.max(0, totalNeededQty - stowedQty);

    const matchingAsks = (trade?.asks ?? [])
      .filter((a) => normalizeGoodSlug(a.goodId) === slug && a.quantity > 0 && a.unitPriceMinor > 0)
      .slice()
      .sort((a, b) => a.unitPriceMinor - b.unitPriceMinor);
    let localAvailableQty = 0;
    for (const a of matchingAsks) localAvailableQty += Math.max(0, Math.trunc(a.quantity));
    const bestAsk = matchingAsks[0] ?? null;
    const bestAskListingId = bestAsk?.listingId && bestAsk.listingId > 0 ? bestAsk.listingId : null;
    const estimatedBuyCostMinor = costOfNeed(trade, slug, netShortfallQty);
    if (estimatedBuyCostMinor === null) costKnown = false;
    else costSum += estimatedBuyCostMinor;

    const quoteQty =
      netShortfallQty > 0 && bestAsk ? Math.max(1, Math.min(netShortfallQty, Math.trunc(bestAsk.quantity))) : 0;
    const marketQuoteCommand =
      bestAskListingId !== null && quoteQty > 0 ? `+market/quote ${bestAskListingId}=${quoteQty}` : null;

    consolidatedShortfalls.push({
      goodId: slug,
      totalNeededQty,
      stowedQty,
      netShortfallQty,
      bestAskListingId,
      localAvailableQty,
      estimatedBuyCostMinor,
      quoteQty,
      marketQuoteCommand,
    });
  }

  consolidatedShortfalls.sort((a, b) => b.netShortfallQty - a.netShortfallQty || b.totalNeededQty - a.totalNeededQty);
  const totalEstimatedShortfallCostMinor = costKnown ? costSum : null;
  const creditShortfallMinor =
    totalEstimatedShortfallCostMinor !== null
      ? Math.max(0, totalEstimatedShortfallCostMinor - creditsMinor)
      : 0;
  const affordable = totalEstimatedShortfallCostMinor !== null && creditShortfallMinor === 0;

  return {
    activeOrderCount: activeOrders.length,
    readyCount,
    needsBillCount,
    runningCount,
    queuedCount,
    deliverableOrderCount,
    priorityActionLabel,
    priorityActionCommand,
    priorityRequiresConfirm,
    totalEstimatedShortfallCostMinor,
    creditsMinor,
    affordable,
    creditShortfallMinor,
    orders: orderSummaries,
    consolidatedShortfalls,
    refreshWorksCommand: "+works",
    refreshYardCommand: "+yard",
  };
}

export type MarketMakerSpreadTier = "wide" | "moderate" | "tight";

export interface MarketMakerSpreadRow {
  goodId: string;
  label: string;
  bestLocalBidMinor: number;
  lowestLocalAskMinor: number;
  localBidDepthQty: number;
  localAskDepthQty: number;
  spreadMinor: number;
  spreadPct: number;
  suggestedBidMinor: number;
  suggestedAskMinor: number;
  suggestedBidCrText: string;
  suggestedAskCrText: string;
  netFlipMarginMinor: number;
  netFlipRoiPct: number;
  stowedQty: number;
  recommendedBidQty: number;
  estFlipProfitMinor: number;
  tier: MarketMakerSpreadTier;
  tierLabel: string;
  depthCommand: string;
  historyCommand: string;
}

function formatPlainCreditsMajor(minor: number): string {
  const safe = Math.max(0, Math.trunc(minor));
  const whole = Math.floor(safe / 100);
  const frac = safe % 100;
  return frac === 0 ? `${whole}` : `${whole}.${String(frac).padStart(2, "0")}`;
}

export function buildMarketMakerSpreadAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  maxRows = 6,
): MarketMakerSpreadRow[] {
  if (!trade?.asks?.length || !trade?.bids?.length) return [];

  const stowed = collectStowedQuantities(trade);
  const creditsMinor = knownCreditsMinor(trade);
  const freeMassT = Math.max(
    1,
    Math.floor(Math.max(1_000, (trade.stowage?.cargoMaxKg ?? UNITS.dray.cargo_kg) - (trade.stowage?.cargoKg ?? 0)) / 1_000),
  );

  const askByGood = new Map<string, { lowestMinor: number; totalQty: number; label: string }>();
  for (const a of trade.asks) {
    const slug = normalizeGoodSlug(a.goodId);
    if (!slug || slug === "propellant" || slug === "provisions" || a.quantity <= 0 || a.unitPriceMinor <= 0) continue;
    const prev = askByGood.get(slug);
    if (!prev) {
      askByGood.set(slug, {
        lowestMinor: a.unitPriceMinor,
        totalQty: Math.trunc(a.quantity),
        label: a.itemName || slug.replace(/_/g, " "),
      });
    } else {
      prev.totalQty += Math.trunc(a.quantity);
      if (a.unitPriceMinor < prev.lowestMinor) prev.lowestMinor = a.unitPriceMinor;
    }
  }

  const bidByGood = new Map<string, { highestMinor: number; totalQty: number; label: string }>();
  for (const b of trade.bids) {
    if (b.funded === false) continue;
    const slug = normalizeGoodSlug(b.goodId);
    if (!slug || slug === "propellant" || slug === "provisions" || b.unitPriceMinor <= 0) continue;
    const qty = Math.max(1, Math.trunc(b.quantity || 1));
    const prev = bidByGood.get(slug);
    if (!prev) {
      bidByGood.set(slug, {
        highestMinor: b.unitPriceMinor,
        totalQty: qty,
        label: b.itemName || slug.replace(/_/g, " "),
      });
    } else {
      prev.totalQty += qty;
      if (b.unitPriceMinor > prev.highestMinor) prev.highestMinor = b.unitPriceMinor;
    }
  }

  const rows: MarketMakerSpreadRow[] = [];
  for (const [slug, ask] of askByGood.entries()) {
    const bid = bidByGood.get(slug);
    if (!bid || ask.lowestMinor <= bid.highestMinor) continue;
    const spreadMinor = ask.lowestMinor - bid.highestMinor;
    const spreadPct = Math.round((spreadMinor * 100) / Math.max(1, bid.highestMinor));
    const tickMinor = spreadMinor >= 400 ? 100 : Math.max(1, Math.floor(spreadMinor / 4));
    const suggestedBidMinor = bid.highestMinor + tickMinor;
    const suggestedAskMinor = ask.lowestMinor - tickMinor;
    if (suggestedAskMinor <= suggestedBidMinor) continue;

    const netFlipMarginMinor = suggestedAskMinor - suggestedBidMinor;
    const netFlipRoiPct = Math.round((netFlipMarginMinor * 100) / Math.max(1, suggestedBidMinor));
    const stowedQty = stowed.get(slug) ?? 0;
    const affordQty = creditsMinor === null ? 10 : affordableUnits(creditsMinor, suggestedBidMinor);
    const recommendedBidQty = Math.min(25, freeMassT, affordQty);
    const estFlipProfitMinor = netFlipMarginMinor * (stowedQty > 0 ? stowedQty : recommendedBidQty);

    const tier: MarketMakerSpreadTier =
      netFlipRoiPct >= 15 ? "wide" : netFlipRoiPct >= 6 ? "moderate" : "tight";
    const tierLabel = tier === "wide" ? "Wide Spread" : tier === "moderate" ? "Moderate Spread" : "Tight Spread";

    rows.push({
      goodId: slug,
      label: ask.label || bid.label,
      bestLocalBidMinor: bid.highestMinor,
      lowestLocalAskMinor: ask.lowestMinor,
      localBidDepthQty: bid.totalQty,
      localAskDepthQty: ask.totalQty,
      spreadMinor,
      spreadPct,
      suggestedBidMinor,
      suggestedAskMinor,
      suggestedBidCrText: formatPlainCreditsMajor(suggestedBidMinor),
      suggestedAskCrText: formatPlainCreditsMajor(suggestedAskMinor),
      netFlipMarginMinor,
      netFlipRoiPct,
      stowedQty,
      recommendedBidQty,
      estFlipProfitMinor,
      tier,
      tierLabel,
      depthCommand: formatMarketDepthCommand(slug),
      historyCommand: formatMarketHistoryCommand(slug),
    });
  }

  rows.sort((a, b) => b.netFlipRoiPct - a.netFlipRoiPct || b.estFlipProfitMinor - a.estFlipProfitMinor);
  return rows.slice(0, Math.max(1, maxRows));
}

// ── Wave OX: Voyage Pre-Flight Fuel/Provisions Readiness Checklist & Debt Solvency Paydown Planner ──

export type VoyagePreflightStatus = "plan_required" | "needs_repair";

export interface VoyagePreflightChecklist {
  originPortId: string;
  destPortId: string;
  destPortName: string;
  havePropellantTonnes: number;
  maxPropellantTonnes: number;
  haveProvisionsDays: number;
  maxProvisionsDays: number;
  hullDamaged: boolean;
  ordnanceShort: boolean;
  status: VoyagePreflightStatus;
  statusLabel: string;
  advisoryNote: string;
  plotRouteCommand: string | null;
  inspectBayCommand: string | null;
  rearmBayCommand: string | null;
}

export interface DebtPaydownItem {
  id: string;
  creditor: string;
  amountText: string;
  amountMinor: number;
  delinquent: boolean;
  affordableNow: boolean;
  payCommand: string;
}

export type SolvencyStatus = "debt_free" | "clearable_now" | "delinquent_urgent" | "servicing";

export interface DebtSolvencyPlan {
  debtCount: number;
  delinquentCount: number;
  totalDebtMinor: number;
  delinquentTotalMinor: number;
  lockerArrearsMinor: number;
  totalObligationsMinor: number;
  creditsMinor: number;
  canClearDelinquentNow: boolean;
  canClearAllNow: boolean;
  shortfallToDebtFreeMinor: number;
  postClearanceCashMinor: number;
  status: SolvencyStatus;
  statusLabel: string;
  priorityDebt: DebtPaydownItem | null;
  orderedDebts: DebtPaydownItem[];
  refreshDebtsCommand: string;
}

/**
 * What the ship carries and what the bay reports. The client holds no true burn for a passage, so
 * this never says a ship is ready to leave: `+ship/plan` prints the server's figures (53a B-027).
 */
export function buildVoyagePreflightChecklist(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  destPortId: string | null | undefined,
  bay?: ParsedBayReport | null,
  fallbackHullRef?: string | null,
): VoyagePreflightChecklist {
  const originHub = normalizeCorridorHubId(trade?.venueId || trade?.portName) || "ceres";
  const rawDest = normalizeCorridorHubId(destPortId);
  const destHub = rawDest && rawDest !== originHub ? rawDest : originHub === "ceres" ? "stickney" : "ceres";
  const plotRouteCommand = planTo(trade, destHub) || null;

  const hullDamaged = Boolean(bay?.hasReport && bay.hasDamage);
  const ordnanceShort = Boolean(bay?.hasReport && bay.hasShortAmmo);
  const hullRef = bay?.hullRef || fallbackHullRef || null;
  const needsRepair = hullDamaged || ordnanceShort;

  return {
    originPortId: originHub,
    destPortId: destHub,
    destPortName: portRef(destHub)?.name ?? destHub,
    havePropellantTonnes: Math.max(0, Math.floor((trade?.stowage?.propellantKg ?? 0) / 1_000)),
    maxPropellantTonnes: Math.max(1, Math.floor((trade?.stowage?.propellantMaxKg ?? UNITS.dray.propellant_kg) / 1_000)),
    haveProvisionsDays: Math.max(0, Math.trunc(trade?.stowage?.provisionsCrewDays ?? 0)),
    maxProvisionsDays: Math.max(1, Math.trunc(trade?.stowage?.provisionsMaxCrewDays ?? lockerCrewDays("dray"))),
    hullDamaged,
    ordnanceShort,
    status: needsRepair ? "needs_repair" : "plan_required",
    statusLabel: needsRepair ? "Repair Recommended" : "Run +ship/plan",
    advisoryNote: `Fuel and stores for this passage are not checked here. Run ${plotRouteCommand ?? "+ship/plan"} for the true burn.`,
    plotRouteCommand,
    inspectBayCommand: hullDamaged && hullRef ? `+bay ${hullRef}` : null,
    rearmBayCommand: buildQuotedBayOrder(bay, ["rearm"]),
  };
}

/**
 * @param debts what `+debts` listed, or null while no list has been read. The list holds the rent of
 *   every locker too, so the open locker's own arrears count only without one.
 */
export function buildDebtSolvencyPlan(
  debts: readonly ParsedDebtCard[] | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): DebtSolvencyPlan {
  const creditsMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const lockerArrearsMinor =
    !debts && trade?.locker?.open ? Math.max(0, Math.trunc(trade.locker.arrearsMinor ?? 0)) : 0;

  const items: DebtPaydownItem[] = [];
  let totalDebtMinor = 0;
  let delinquentCount = 0;
  let delinquentTotalMinor = 0;

  for (const d of debts ?? []) {
    const amt = parseBayQuoteCreditsMinor(d.amountText);
    const delinquent = d.state === "delinquent";
    totalDebtMinor += amt;
    if (delinquent) {
      delinquentCount += 1;
      delinquentTotalMinor += amt;
    }
    items.push({
      id: d.id,
      creditor: d.creditor,
      amountText: d.amountText,
      amountMinor: amt,
      delinquent,
      affordableNow: creditsMinor >= amt,
      payCommand: d.payCommand,
    });
  }

  // Delinquent debts first, then smallest balance (snowball) to eliminate line items fastest.
  items.sort((a, b) => {
    if (a.delinquent !== b.delinquent) return a.delinquent ? -1 : 1;
    return a.amountMinor - b.amountMinor;
  });

  const totalObligationsMinor = totalDebtMinor + lockerArrearsMinor;
  const canClearDelinquentNow = creditsMinor >= delinquentTotalMinor;
  const canClearAllNow = creditsMinor >= totalObligationsMinor;
  const shortfallToDebtFreeMinor = Math.max(0, totalObligationsMinor - creditsMinor);
  const postClearanceCashMinor = Math.max(0, creditsMinor - totalObligationsMinor);

  let status: SolvencyStatus = "debt_free";
  let statusLabel = "Debt Free";
  if (totalObligationsMinor > 0) {
    if (delinquentCount > 0 && !canClearDelinquentNow) {
      status = "delinquent_urgent";
      statusLabel = "Delinquent Hold Risk";
    } else if (canClearAllNow) {
      status = "clearable_now";
      statusLabel = "Clearable Now";
    } else {
      status = "servicing";
      statusLabel = "Servicing Debt";
    }
  }

  return {
    debtCount: items.length,
    delinquentCount,
    totalDebtMinor,
    delinquentTotalMinor,
    lockerArrearsMinor,
    totalObligationsMinor,
    creditsMinor,
    canClearDelinquentNow,
    canClearAllNow,
    shortfallToDebtFreeMinor,
    postClearanceCashMinor,
    status,
    statusLabel,
    priorityDebt: items[0] ?? null,
    orderedDebts: items,
    refreshDebtsCommand: "+debts",
  };
}

// ── Wave OY: Optimal Multi-Commodity Cargo Mix Solver & Haulage Contract Stacking Planner ──

export interface CargoMixAllocationRow {
  goodId: string;
  label: string;
  allocatedQty: number;
  unitAskMinor: number;
  unitRemoteBidMinor: number;
  unitMarginMinor: number;
  massUsedKg: number;
  volumeUsedL: number;
  spendMinor: number;
  expectedProfitMinor: number;
  askListingId: number | null;
  marketQuoteCommand: string | null;
}

export interface OptimalCargoMixPlan {
  originPortId: string;
  destPortId: string;
  destPortName: string;
  freeMassKg: number;
  freeVolumeL: number;
  availableCreditsMinor: number;
  usedMassKg: number;
  usedVolumeL: number;
  massUtilizationPct: number;
  volumeUtilizationPct: number;
  totalSpendMinor: number;
  totalExpectedProfitMinor: number;
  singleGoodBestProfitMinor: number;
  mixProfitBonusMinor: number;
  allocations: CargoMixAllocationRow[];
  plotRouteCommand: string | null;
}

export interface StackedDestinationJob {
  key: string;
  kind: string;
  subject: string;
  payText: string;
  payMinor: number;
  bondMinor: number;
  reservedMassKg: number;
  reservedVolumeL: number;
  primaryLabel: string;
  primaryCommand: string;
}

export interface JobAndTradeStackPlan {
  destPortId: string;
  destPortName: string;
  matchedJobCount: number;
  guaranteedJobPayMinor: number;
  reservedJobMassKg: number;
  reservedJobBondMinor: number;
  speculativeCargoProfitMinor: number;
  combinedVoyageGrossMinor: number;
  stackedJobs: StackedDestinationJob[];
  remainingCargoMix: OptimalCargoMixPlan;
  refreshJobsCommand: string;
}

interface MixCandidate {
  goodId: string;
  label: string;
  askMinor: number;
  bidMinor: number;
  marginMinor: number;
  maxQty: number;
  volL: number;
  listingId: number | null;
}

function greedyFillCargoMix(
  candidates: readonly MixCandidate[],
  order: readonly number[],
  remMassTInit: number,
  remVolLInit: number,
  remCreditsInit: number,
  seedQty?: Map<number, number>,
): { qtys: Map<number, number>; profit: number; massT: number; volL: number; spend: number } {
  const qtys = new Map<number, number>();
  let remMassT = remMassTInit;
  let remVolL = remVolLInit;
  let remCredits = remCreditsInit;
  let profit = 0;
  let massT = 0;
  let volL = 0;
  let spend = 0;

  const take = (idx: number, want: number) => {
    const c = candidates[idx]!;
    const already = qtys.get(idx) ?? 0;
    const bookLeft = Math.max(0, c.maxQty - already);
    const byVol = Math.floor(remVolL / Math.max(1, c.volL));
    const byCred = Math.floor(remCredits / Math.max(1, c.askMinor));
    const add = Math.max(0, Math.min(want, bookLeft, remMassT, byVol, byCred));
    if (add <= 0) return;
    qtys.set(idx, already + add);
    remMassT -= add;
    remVolL -= add * c.volL;
    remCredits -= add * c.askMinor;
    profit += add * c.marginMinor;
    massT += add;
    volL += add * c.volL;
    spend += add * c.askMinor;
  };

  if (seedQty) {
    for (const [idx, q] of seedQty.entries()) take(idx, q);
  }
  for (const idx of order) {
    if (remMassT <= 0 || remVolL <= 0) break;
    take(idx, candidates[idx]!.maxQty);
  }
  return { qtys, profit, massT, volL, spend };
}

export function buildOptimalCargoMixPlan(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  destPortId?: string | null,
  reservedMassKg = 0,
  reservedVolumeL = 0,
  reservedCreditsMinor = 0,
): OptimalCargoMixPlan {
  const originHub = normalizeCorridorHubId(trade?.venueId || trade?.portName) || "ceres";
  const rawDest = normalizeCorridorHubId(destPortId);
  const destHub = rawDest && rawDest !== originHub ? rawDest : originHub === "ceres" ? "stickney" : "ceres";
  const destPortName = portRef(destHub)?.name ?? destHub;

  const freeMassKg = Math.max(
    0,
    Math.trunc((trade?.stowage?.cargoMaxKg ?? UNITS.dray.cargo_kg) - (trade?.stowage?.cargoKg ?? 0) - Math.max(0, reservedMassKg)),
  );
  const freeMassT = Math.floor(freeMassKg / 1_000);
  const freeVolumeL = Math.max(
    0,
    Math.trunc((trade?.stowage?.cargoMaxL ?? UNITS.dray.cargo_l) - (trade?.stowage?.cargoL ?? 0) - Math.max(0, reservedVolumeL)),
  );
  const creditsMinor = knownCreditsMinor(trade);
  const spendableMinor =
    creditsMinor === null
      ? Number.POSITIVE_INFINITY
      : Math.max(0, creditsMinor - Math.max(0, Math.trunc(reservedCreditsMinor)));

  const candidates: MixCandidate[] = [];
  if (trade?.asks?.length && trade?.marketBulletins?.byGood && freeMassT > 0 && freeVolumeL > 0) {
    const bestAskByGood = new Map<string, { askMinor: number; qty: number; label: string; listingId: number | null }>();
    for (const a of trade.asks) {
      const slug = normalizeGoodSlug(a.goodId);
      if (!slug || slug === "propellant" || slug === "provisions" || a.quantity <= 0 || a.unitPriceMinor <= 0) continue;
      const prev = bestAskByGood.get(slug);
      if (!prev || a.unitPriceMinor < prev.askMinor) {
        bestAskByGood.set(slug, {
          askMinor: a.unitPriceMinor,
          qty: Math.trunc(a.quantity),
          label: a.itemName || slug.replace(/_/g, " "),
          listingId: a.listingId && a.listingId > 0 ? a.listingId : null,
        });
      }
    }

    for (const [slug, ask] of bestAskByGood.entries()) {
      const quotes = trade.marketBulletins.byGood[slug] ?? [];
      for (const q of quotes) {
        if (q.isCurrentPort || q.bestBidMinor === null || q.bestBidMinor <= ask.askMinor) continue;
        const qHub = normalizeCorridorHubId(q.portId || q.venue || q.portName);
        if (qHub !== destHub) continue;
        const maxQty = Math.min(ask.qty, q.bidQty);
        if (maxQty <= 0) continue;
        candidates.push({
          goodId: slug,
          label: ask.label,
          askMinor: ask.askMinor,
          bidMinor: q.bestBidMinor,
          marginMinor: q.bestBidMinor - ask.askMinor,
          maxQty,
          volL: unitVolumeLiters(slug),
          listingId: ask.listingId,
        });
        break;
      }
    }
  }

  let singleGoodBestProfitMinor = 0;
  for (let i = 0; i < candidates.length; i++) {
    const res = greedyFillCargoMix(candidates, [i], freeMassT, freeVolumeL, spendableMinor);
    if (res.profit > singleGoodBestProfitMinor) singleGoodBestProfitMinor = res.profit;
  }

  const byMassOrder = candidates.map((_, i) => i).sort((a, b) => candidates[b]!.marginMinor - candidates[a]!.marginMinor);
  const byVolOrder = candidates
    .map((_, i) => i)
    .sort((a, b) => candidates[b]!.marginMinor / candidates[b]!.volL - candidates[a]!.marginMinor / candidates[a]!.volL);
  const byRoiOrder = candidates
    .map((_, i) => i)
    .sort((a, b) => candidates[b]!.marginMinor / candidates[b]!.askMinor - candidates[a]!.marginMinor / candidates[a]!.askMinor);

  let bestPlan = greedyFillCargoMix(candidates, byMassOrder, freeMassT, freeVolumeL, spendableMinor);
  for (const ord of [byVolOrder, byRoiOrder]) {
    const trial = greedyFillCargoMix(candidates, ord, freeMassT, freeVolumeL, spendableMinor);
    if (trial.profit > bestPlan.profit) bestPlan = trial;
  }

  // Exact dense+bulky 2-good boundary vertex solver (maximizes simultaneous mass + volume saturation).
  for (let i = 0; i < candidates.length; i++) {
    for (let j = 0; j < candidates.length; j++) {
      if (i === j) continue;
      const bulky = candidates[i]!;
      const dense = candidates[j]!;
      if (bulky.volL <= dense.volL) continue;
      // Solve q_b * v_b + (M - q_b) * v_d = V  =>  q_b = floor((V - M * v_d) / (v_b - v_d))
      const rawQb = Math.floor((freeVolumeL - freeMassT * dense.volL) / (bulky.volL - dense.volL));
      for (const delta of [0, -1, 1]) {
        const qb = Math.max(0, Math.min(bulky.maxQty, freeMassT, rawQb + delta));
        if (qb <= 0) continue;
        const seed = new Map<number, number>([[i, qb]]);
        const order = [j, ...byMassOrder.filter((k) => k !== i && k !== j)];
        const trial = greedyFillCargoMix(candidates, order, freeMassT, freeVolumeL, spendableMinor, seed);
        if (trial.profit > bestPlan.profit) bestPlan = trial;
      }
    }
  }

  const allocations: CargoMixAllocationRow[] = [];
  for (const [idx, qty] of bestPlan.qtys.entries()) {
    if (qty <= 0) continue;
    const c = candidates[idx]!;
    allocations.push({
      goodId: c.goodId,
      label: c.label,
      allocatedQty: qty,
      unitAskMinor: c.askMinor,
      unitRemoteBidMinor: c.bidMinor,
      unitMarginMinor: c.marginMinor,
      massUsedKg: qty * 1_000,
      volumeUsedL: qty * c.volL,
      spendMinor: qty * c.askMinor,
      expectedProfitMinor: qty * c.marginMinor,
      askListingId: c.listingId,
      marketQuoteCommand: c.listingId !== null ? `+market/quote ${c.listingId}=${qty}` : null,
    });
  }
  allocations.sort((a, b) => b.expectedProfitMinor - a.expectedProfitMinor);

  const usedMassKg = bestPlan.massT * 1_000;
  const usedVolumeL = bestPlan.volL;
  const massUtilizationPct = freeMassKg > 0 ? Math.min(100, Math.round((usedMassKg * 100) / freeMassKg)) : 0;
  const volumeUtilizationPct = freeVolumeL > 0 ? Math.min(100, Math.round((usedVolumeL * 100) / freeVolumeL)) : 0;

  return {
    originPortId: originHub,
    destPortId: destHub,
    destPortName,
    freeMassKg,
    freeVolumeL,
    availableCreditsMinor: creditsMinor === null ? 0 : spendableMinor,
    usedMassKg,
    usedVolumeL,
    massUtilizationPct,
    volumeUtilizationPct,
    totalSpendMinor: bestPlan.spend,
    totalExpectedProfitMinor: bestPlan.profit,
    singleGoodBestProfitMinor,
    mixProfitBonusMinor: Math.max(0, bestPlan.profit - singleGoodBestProfitMinor),
    allocations,
    plotRouteCommand: planTo(trade, destHub) || null,
  };
}

/** What a haul takes of the hold, or null when the size of its good is not known (53a B-258). */
function haulHoldLoad(
  subject: string,
  goodsById?: ReadonlyMap<string, JobBoardGoodMassRef>,
): { massKg: number; volumeL: number } | null {
  const carried = HAUL_CARRY_SUBJECT_RE.exec(subject);
  const { massKg, volumeL, stowage } = resolveHaulGoodSpec(carried?.[2] ?? "", goodsById);
  if (!carried || massKg <= 0 || volumeL <= 0) return null;
  // Fuel goes to the tank and provisions to the stores.
  if (stowage === "stow.propellant" || stowage === "stow.provisions") return { massKg: 0, volumeL: 0 };
  return { massKg: Number(carried[1]) * massKg, volumeL: Number(carried[1]) * volumeL };
}

function jobMatchesDestinationHub(subject: string, destHub: string): boolean {
  return lastVenueIn(subject)?.id === destHub;
}

export function buildJobAndTradeStackPlan(
  jobs: readonly ParsedJobBoardCard[] | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  destPortId?: string | null,
  goodsById?: ReadonlyMap<string, JobBoardGoodMassRef>,
): JobAndTradeStackPlan {
  const originHub = normalizeCorridorHubId(trade?.venueId || trade?.portName) || "ceres";
  const rawDest = normalizeCorridorHubId(destPortId);
  const destHub = rawDest && rawDest !== originHub ? rawDest : originHub === "ceres" ? "stickney" : "ceres";
  const destPortName = portRef(destHub)?.name ?? destHub;

  const creditsMinor = knownCreditsMinor(trade);

  const matching: StackedDestinationJob[] = [];
  for (let i = 0; i < (jobs ?? []).length; i++) {
    const j = jobs![i]!;
    if (!jobMatchesDestinationHub(j.subject, destHub)) continue;
    const payMinor = parseBayQuoteCreditsMinor(j.payText);
    const bondMinor = j.bondText ? parseBayQuoteCreditsMinor(j.bondText) : 0;
    const load = j.kind.toLowerCase() === "haul" ? haulHoldLoad(j.subject, goodsById) : { massKg: 0, volumeL: 0 };
    if (!load) continue;
    matching.push({
      key: j.id || `${j.kind}_${i}`,
      kind: j.kind,
      subject: j.subject,
      payText: j.payText,
      payMinor,
      bondMinor,
      reservedMassKg: load.massKg,
      reservedVolumeL: load.volumeL,
      primaryLabel: j.primaryLabel,
      primaryCommand: j.primaryCommand || j.takeCommand,
    });
  }

  matching.sort((a, b) => b.payMinor - a.payMinor);

  const stackedJobs: StackedDestinationJob[] = [];
  let { freeKg: remMassKg, freeVolumeLiters: remVolumeL } = freeHold(trade ?? {});
  let remCredits = creditsMinor ?? Number.POSITIVE_INFINITY;
  let guaranteedJobPayMinor = 0;
  let reservedJobMassKg = 0;
  let reservedJobVolumeL = 0;
  let reservedJobBondMinor = 0;

  for (const job of matching) {
    if (job.reservedMassKg > remMassKg || job.reservedVolumeL > remVolumeL) continue;
    if (job.bondMinor > remCredits) continue;
    stackedJobs.push(job);
    remMassKg -= job.reservedMassKg;
    remVolumeL -= job.reservedVolumeL;
    remCredits -= job.bondMinor;
    guaranteedJobPayMinor += job.payMinor;
    reservedJobMassKg += job.reservedMassKg;
    reservedJobVolumeL += job.reservedVolumeL;
    reservedJobBondMinor += job.bondMinor;
  }

  const remainingCargoMix = buildOptimalCargoMixPlan(trade, destHub, reservedJobMassKg, reservedJobVolumeL, reservedJobBondMinor);
  return {
    destPortId: destHub,
    destPortName,
    matchedJobCount: stackedJobs.length,
    guaranteedJobPayMinor,
    reservedJobMassKg,
    reservedJobBondMinor,
    speculativeCargoProfitMinor: remainingCargoMix.totalExpectedProfitMinor,
    combinedVoyageGrossMinor: guaranteedJobPayMinor + remainingCargoMix.totalExpectedProfitMinor,
    stackedJobs,
    remainingCargoMix,
    refreshJobsCommand: "+market/jobs",
  };
}

// ── Wave OZ: Facility Capacity & Work-Order Margin Router + Salvage & Restored Hull Deal Advisor ──

export interface RestoredHullDealRow {
  hullId: string;
  hullRef: string;
  hullName: string;
  house: string;
  port: string;
  priceText: string;
  priceMinor: number;
  matchedYardRecipeId: string | null;
  matchedYardWorkUnits: number;
  /** The bulk materials of a new hull, without its parts and the yard fee. */
  estNewBuildMaterialMinor: number | null;
  affordableNow: boolean;
  previewCommand: string;
  buyCommand: string;
}

export interface SalvageClaimActionRow {
  hullId: string;
  hullRef: string;
  hullName: string;
  site: string;
  isFiled: boolean;
  contestCount: number;
  urgencyLabel: string;
  inspectCommand: string;
  claimCommand: string | null;
  blackBoxCommand: string;
}

export interface SalvagePortfolioAdvisorPlan {
  claimCount: number;
  contestedClaimCount: number;
  unfiledClaimCount: number;
  uncontestedFiledCount: number;
  forSaleCount: number;
  affordableDealCount: number;
  claims: SalvageClaimActionRow[];
  forSaleDeals: RestoredHullDealRow[];
  refreshClaimsCommand: string;
  refreshForSaleCommand: string;
}

const HULL_NAME_TO_YARD_RECIPE: ReadonlyArray<{ keywords: readonly string[]; recipeId: RecipeId }> = [
  { keywords: ["dray-p", "dray_p", "prospector dray"], recipeId: "dray_p" },
  { keywords: ["dray"], recipeId: "dray" },
  { keywords: ["prospector"], recipeId: "tv_prospector" },
  { keywords: ["escort"], recipeId: "tv_escort" },
  { keywords: ["tender"], recipeId: "tv_tender" },
  { keywords: ["wrecker"], recipeId: "tv_wrecker" },
  { keywords: ["scout"], recipeId: "scout_mk1" },
  { keywords: ["laser"], recipeId: "line_tank_laser" },
  { keywords: ["thermal"], recipeId: "line_tank_thermal" },
  { keywords: ["eccm"], recipeId: "line_tank_eccm" },
  { keywords: ["ecm"], recipeId: "line_tank_ecm" },
  { keywords: ["line tank", "line_tank"], recipeId: "line_tank" },
  { keywords: ["heavy"], recipeId: "heavy_mk1" },
  { keywords: ["biped mk2", "biped_mk2", "mk2 biped"], recipeId: "biped_mk2" },
  { keywords: ["biped"], recipeId: "biped_mk1" },
  { keywords: ["crawler"], recipeId: "tycho_crawler" },
  { keywords: ["lifter"], recipeId: "tycho_lifter" },
];

function matchYardRecipeForHullName(hullName: string | null | undefined): IndustryRecipeOption | null {
  const s = (hullName ?? "").trim().toLowerCase();
  if (!s) return null;
  for (const row of HULL_NAME_TO_YARD_RECIPE) {
    if (row.keywords.some((kw) => s.includes(kw))) {
      return YARD_RECIPES.find((y) => y.id === row.recipeId) ?? null;
    }
  }
  return null;
}

export function buildSalvagePortfolioAdvisor(
  salvageDesk: ParsedSalvageDesk | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SalvagePortfolioAdvisorPlan {
  const creditsMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const rawClaims = salvageDesk?.claims ?? [];
  const rawSales = salvageDesk?.forSaleHulls ?? [];

  let contestedClaimCount = 0;
  let unfiledClaimCount = 0;
  let uncontestedFiledCount = 0;
  const claims: SalvageClaimActionRow[] = [];

  for (const cl of rawClaims) {
    const filed = cl.claimStage === "filed";
    if (!filed) unfiledClaimCount += 1;
    else if (cl.contestCount > 0) contestedClaimCount += 1;
    else uncontestedFiledCount += 1;

    const urgencyLabel = !filed
      ? "Unfiled Wreck"
      : cl.contestCount > 0
        ? `Contested (${cl.contestCount})`
        : "Uncontested Filed";

    claims.push({
      hullId: cl.hullId,
      hullRef: cl.hullRef,
      hullName: cl.hullName,
      site: cl.site,
      isFiled: filed,
      contestCount: cl.contestCount,
      urgencyLabel,
      inspectCommand: `+salvage/inspect ${cl.hullRef}`,
      claimCommand: !filed ? `+salvage/claim ${cl.hullRef}` : null,
      blackBoxCommand: `+hull/box ${cl.hullRef}`,
    });
  }

  claims.sort((a, b) => {
    if (a.isFiled !== b.isFiled) return a.isFiled ? 1 : -1; // unfiled first so salvor files immediately
    return b.contestCount - a.contestCount;
  });

  let affordableDealCount = 0;
  const forSaleDeals: RestoredHullDealRow[] = [];

  for (const h of rawSales) {
    const priceMinor = parseBayQuoteCreditsMinor(h.priceText);
    const affordableNow = priceMinor > 0 && creditsMinor >= priceMinor;
    if (affordableNow) affordableDealCount += 1;

    const matchedYard = matchYardRecipeForHullName(h.hullName);
    let estNewBuildMaterialMinor: number | null = null;
    if (matchedYard) {
      const costs = parseRecipeInputsSummary(matchedYard.inputsSummary).map((ing) => costOfNeed(trade, ing.goodId, ing.qtyPerBatch));
      estNewBuildMaterialMinor = costs.reduce((sum, cost) => (sum === null || cost === null ? null : sum + cost), 0);
    }

    forSaleDeals.push({
      hullId: h.hullId,
      hullRef: h.hullRef,
      hullName: h.hullName,
      house: h.house,
      port: h.port,
      priceText: h.priceText,
      priceMinor,
      matchedYardRecipeId: matchedYard?.id ?? null,
      matchedYardWorkUnits: matchedYard?.workUnits ?? 0,
      estNewBuildMaterialMinor,
      affordableNow,
      previewCommand: h.previewCommand,
      buyCommand: h.buyCommand,
    });
  }

  forSaleDeals.sort((a, b) => a.priceMinor - b.priceMinor);

  return {
    claimCount: claims.length,
    contestedClaimCount,
    unfiledClaimCount,
    uncontestedFiledCount,
    forSaleCount: forSaleDeals.length,
    affordableDealCount,
    claims,
    forSaleDeals,
    refreshClaimsCommand: "+salvage",
    refreshForSaleCommand: "+salvage/forsale",
  };
}

// ── Wave PA: Multi-Port 3-Leg Triangle Trade Loop Finder & 24-Week Price History Mean-Reversion Advisor ──

export interface TriangleTradeLoopRow {
  id: string;
  originPortId: string;
  originPortName: string;
  portBId: string;
  portBName: string;
  portCId: string;
  portCName: string;
  routeLabel: string;
  leg1: RoundTripCircuitLeg;
  leg2: RoundTripCircuitLeg | null;
  leg3: RoundTripCircuitLeg | null;
  loadedLegsCount: number;
  /** What the cargo earns, before the passage, as in `RoundTripCircuitRow`. */
  grossLoopProfitMinor: number;
  coopSharePermille: number;
  coopShareDeductionMinor: number;
  leg1QuoteCommand: string | null;
  leg1PlotCommand: string | null;
  leg1CorridorRulesCommand: string | null;
}

interface PortAskQuoteEntry {
  askMinor: number;
  askQty: number;
  listingId: number | null;
  label: string;
  portName: string;
}

interface PortBidQuoteEntry {
  bidMinor: number;
  bidQty: number;
  portName: string;
}

function pickBestTriangleLeg(
  fromPortId: string,
  fromPortName: string,
  toPortId: string,
  toPortName: string,
  asksByPort: Map<string, Map<string, PortAskQuoteEntry>>,
  bidsByPort: Map<string, Map<string, PortBidQuoteEntry>>,
  holdKg: number,
  volLiters: number,
  creditsMinor: number | null,
): RoundTripCircuitLeg | null {
  const fromAsks = asksByPort.get(fromPortId);
  const toBids = bidsByPort.get(toPortId);
  if (!fromAsks || !toBids) return null;

  let best: RoundTripCircuitLeg | null = null;
  for (const [slug, ask] of fromAsks.entries()) {
    if (slug === "propellant" || slug === "provisions") continue;
    const bid = toBids.get(slug);
    if (!bid || bid.bidMinor <= ask.askMinor) continue;
    const unitMargin = bid.bidMinor - ask.askMinor;
    const bookCap = Math.min(ask.askQty, bid.bidQty);
    const { qty, reason, volL } = clampLegQuantity(
      slug,
      ask.askMinor,
      bookCap,
      holdKg,
      volLiters,
      creditsMinor,
    );
    if (qty <= 0) continue;
    const legGrossProfitMinor = unitMargin * qty;
    if (!best || legGrossProfitMinor > best.legGrossProfitMinor) {
      best = {
        goodId: slug,
        itemLabel: ask.label,
        buyPortName: fromPortName,
        sellPortName: toPortName,
        buyUnitMinor: ask.askMinor,
        sellUnitMinor: bid.bidMinor,
        unitMarginMinor: unitMargin,
        recommendedQty: qty,
        limitReason: reason,
        volumePerUnitL: volL,
        legGrossProfitMinor,
        buyListingId: ask.listingId,
        marketQuoteCommand: ask.listingId !== null ? `+market/quote ${ask.listingId}=${qty}` : null,
      };
    }
  }
  return best;
}

export function buildTriangleTradeLoopPlan(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  coop?: ParsedCoopStatement | null,
  maxRows = 4,
): TriangleTradeLoopRow[] {
  if (!trade?.marketBulletins?.byGood) return [];
  const originHub = normalizeCorridorHubId(trade.venueId || trade.portName) || "ceres";
  const originPortName = trade.portName?.trim() || portRef(originHub)?.name || originHub;
  const creditsMinor = knownCreditsMinor(trade);

  const { freeKg, freeVolumeLiters } = freeHold(trade);
  const fullHoldKg = Math.max(1_000, Math.trunc(trade.stowage?.cargoMaxKg ?? UNITS.dray.cargo_kg));
  const fullVolumeLiters = Math.max(1_000, Math.trunc(trade.stowage?.cargoMaxL ?? UNITS.dray.cargo_l));

  const activeSharePermille =
    coop && coop.hasStatement && coop.charterStatus === "in_force" && coop.sharePermille > 0
      ? coop.sharePermille
      : 0;

  const asksByPort = new Map<string, Map<string, PortAskQuoteEntry>>();
  const bidsByPort = new Map<string, Map<string, PortBidQuoteEntry>>();
  const portNames = new Map<string, string>();
  portNames.set(originHub, originPortName);

  const setAsk = (portId: string, slug: string, entry: PortAskQuoteEntry): void => {
    let m = asksByPort.get(portId);
    if (!m) {
      m = new Map();
      asksByPort.set(portId, m);
    }
    const prev = m.get(slug);
    if (!prev || entry.askMinor < prev.askMinor || (entry.askMinor === prev.askMinor && entry.listingId !== null && prev.listingId === null)) {
      m.set(slug, entry);
    }
  };
  const setBid = (portId: string, slug: string, entry: PortBidQuoteEntry): void => {
    let m = bidsByPort.get(portId);
    if (!m) {
      m = new Map();
      bidsByPort.set(portId, m);
    }
    const prev = m.get(slug);
    if (!prev || entry.bidMinor > prev.bidMinor) {
      m.set(slug, entry);
    }
  };

  for (const row of trade.asks ?? []) {
    if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
    const slug = normalizeGoodSlug(row.goodId || row.itemName);
    if (!slug) continue;
    setAsk(originHub, slug, {
      askMinor: Math.trunc(row.unitPriceMinor),
      askQty: Math.trunc(row.quantity),
      listingId: typeof row.listingId === "number" && row.listingId > 0 ? Math.trunc(row.listingId) : null,
      label: row.itemName?.trim() || slug.replace(/_/g, " "),
      portName: originPortName,
    });
  }
  for (const row of trade.bids ?? []) {
    if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0 || row.funded === false) continue;
    const slug = normalizeGoodSlug(row.goodId || row.itemName);
    if (!slug) continue;
    setBid(originHub, slug, {
      bidMinor: Math.trunc(row.unitPriceMinor),
      bidQty: Math.trunc(row.quantity),
      portName: originPortName,
    });
  }

  for (const [rawGood, quotes] of Object.entries(trade.marketBulletins.byGood)) {
    const slug = normalizeGoodSlug(rawGood);
    if (!slug || !Array.isArray(quotes)) continue;
    const label = slug.replace(/_/g, " ");
    for (const q of quotes) {
      if (!q) continue;
      const pHub = q.isCurrentPort
        ? originHub
        : normalizeCorridorHubId(q.portId || q.venue || q.portName);
      if (!pHub) continue;
      const pName = q.portName?.trim() || portRef(pHub)?.name || pHub;
      if (!portNames.has(pHub)) portNames.set(pHub, pName);
      if (q.bestAskMinor !== null && q.bestAskMinor !== undefined && q.bestAskMinor > 0) {
        setAsk(pHub, slug, {
          askMinor: Math.trunc(q.bestAskMinor),
          askQty: Math.trunc(q.askQty),
          listingId: null,
          label,
          portName: pName,
        });
      }
      if (q.bestBidMinor !== null && q.bestBidMinor !== undefined && q.bestBidMinor > 0) {
        setBid(pHub, slug, {
          bidMinor: Math.trunc(q.bestBidMinor),
          bidQty: Math.trunc(q.bidQty),
          portName: pName,
        });
      }
    }
  }

  const remoteHubs = [...portNames.keys()].filter((h) => h !== originHub);
  const loops: TriangleTradeLoopRow[] = [];

  for (let bi = 0; bi < remoteHubs.length; bi++) {
    const portB = remoteHubs[bi]!;
    const portBName = portNames.get(portB) ?? portB;
    const leg1 = pickBestTriangleLeg(
      originHub,
      originPortName,
      portB,
      portBName,
      asksByPort,
      bidsByPort,
      freeKg,
      freeVolumeLiters,
      creditsMinor,
    );
    if (!leg1) continue;

    for (let ci = 0; ci < remoteHubs.length; ci++) {
      if (ci === bi) continue;
      const portC = remoteHubs[ci]!;
      const portCName = portNames.get(portC) ?? portC;

      const cashAfterLeg1 = creditsMinor === null ? null : creditsMinor + leg1.legGrossProfitMinor;
      const leg2 = pickBestTriangleLeg(
        portB,
        portBName,
        portC,
        portCName,
        asksByPort,
        bidsByPort,
        fullHoldKg,
        fullVolumeLiters,
        cashAfterLeg1,
      );
      const cashAfterLeg2 = cashAfterLeg1 === null ? null : cashAfterLeg1 + (leg2?.legGrossProfitMinor ?? 0);
      const leg3 = pickBestTriangleLeg(
        portC,
        portCName,
        originHub,
        originPortName,
        asksByPort,
        bidsByPort,
        fullHoldKg,
        fullVolumeLiters,
        cashAfterLeg2,
      );

      const loadedLegsCount = 1 + (leg2 ? 1 : 0) + (leg3 ? 1 : 0);
      if (loadedLegsCount < 2) continue;

      const grossLoopProfitMinor =
        leg1.legGrossProfitMinor +
        (leg2?.legGrossProfitMinor ?? 0) +
        (leg3?.legGrossProfitMinor ?? 0);
      const coopShareDeductionMinor =
        activeSharePermille > 0 && grossLoopProfitMinor > 0
          ? Math.round((grossLoopProfitMinor * activeSharePermille) / 1_000)
          : 0;

      const risk1 = resolveCorridorRisk(originHub, portB);
      loops.push({
        id: `${originHub}_${portB}_${portC}`,
        originPortId: originHub,
        originPortName,
        portBId: portB,
        portBName,
        portCId: portC,
        portCName,
        routeLabel: `${originPortName} -> ${portBName} -> ${portCName} -> ${originPortName}`,
        leg1,
        leg2,
        leg3,
        loadedLegsCount,
        grossLoopProfitMinor,
        coopSharePermille: activeSharePermille,
        coopShareDeductionMinor,
        leg1QuoteCommand: leg1.marketQuoteCommand,
        leg1PlotCommand: planTo(trade, portB) || null,
        leg1CorridorRulesCommand: risk1.corridorId ? `@corridor/rules ${risk1.corridorId}` : null,
      });
    }
  }

  loops.sort((a, b) => b.grossLoopProfitMinor - a.grossLoopProfitMinor);
  return loops.slice(0, Math.max(1, maxRows));
}

export type HistorySignalVerdict = "buy_dip" | "sell_peak" | "fair_band" | "no_history" | "other_port";

export interface HistoryQuickScanGood {
  goodId: string;
  label: string;
  historyCommand: string;
}

export interface HistoryPriceSignalPlan {
  hasHistory: boolean;
  goodId: string | null;
  goodLabel: string;
  sampledWeeks: number;
  askAvgMinor: number | null;
  bidAvgMinor: number | null;
  liveAskMinor: number | null;
  liveBidMinor: number | null;
  liveAskVsAvgPct: number | null;
  liveBidVsAvgPct: number | null;
  askBandPositionPct: number | null;
  stowedQty: number;
  verdict: HistorySignalVerdict;
  verdictLabel: string;
  advisoryNote: string;
  recommendedBuyQty: number;
  buyDipQuoteCommand: string | null;
  recommendedSellQty: number;
  sellPeakCommand: string | null;
  /** The locker's part of the same bid, when it is a player's own. */
  lockerSellQty: number;
  sellLockerCommand: string | null;
  /** The locker's part of a port house's bid, which buys from the hold only. */
  loadLockerQty: number;
  loadLockerCommand: string | null;
  depthCommand: string | null;
  refreshHistoryCommand: string | null;
  quickScanGoods: HistoryQuickScanGood[];
}

export function buildHistoryPriceSignalAdvisor(
  history: ParsedPriceHistory | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  source: MarketHistorySource | null | undefined,
  goodsById?: ReadonlyMap<string, GoodItemDef> | null,
): HistoryPriceSignalPlan {
  const quickScanGoods: HistoryQuickScanGood[] = [];
  const seenScan = new Set<string>();
  const addScan = (slug: string, label: string): void => {
    if (!slug || seenScan.has(slug) || slug === "propellant" || slug === "provisions") return;
    seenScan.add(slug);
    quickScanGoods.push({
      goodId: slug,
      label: label || slug.replace(/_/g, " "),
      historyCommand: `+market/history tacsim:${slug}`,
    });
  };
  for (const row of trade?.asks ?? []) {
    if (quickScanGoods.length >= 4) break;
    const slug = normalizeGoodSlug(row.goodId || row.itemName);
    addScan(slug, row.itemName?.trim() || slug.replace(/_/g, " "));
  }
  for (const slug of ["metals", "volatiles", "structural_alloys", "industrial_parts"]) {
    if (quickScanGoods.length >= 4) break;
    addScan(slug, slug.replace(/_/g, " "));
  }

  const rows = history?.rowsNewestFirst ?? [];
  const hasHistory = Boolean(history?.goodLabel && rows.length >= 2);
  if (!hasHistory || !history?.goodLabel) {
    return {
      hasHistory: false,
      goodId: null,
      goodLabel: "No History Loaded",
      sampledWeeks: rows.length,
      askAvgMinor: null,
      bidAvgMinor: null,
      liveAskMinor: null,
      liveBidMinor: null,
      liveAskVsAvgPct: null,
      liveBidVsAvgPct: null,
      askBandPositionPct: null,
      stowedQty: 0,
      verdict: "no_history",
      verdictLabel: "Load History",
      advisoryNote: "Pick a commodity below to compare live local prices against its 24-week house average.",
      recommendedBuyQty: 0,
      buyDipQuoteCommand: null,
      recommendedSellQty: 0,
      sellPeakCommand: null,
      lockerSellQty: 0,
      sellLockerCommand: null,
      loadLockerQty: 0,
      loadLockerCommand: null,
      depthCommand: null,
      refreshHistoryCommand: quickScanGoods[0]?.historyCommand ?? "+market/history tacsim:metals",
      quickScanGoods,
    };
  }

  const goodLabel = history.goodLabel.trim();
  const goodId = source?.goodId ?? goodCodeNamed(goodLabel, goodsById);
  const at = source && source.venueId !== (trade?.venueId ?? "").trim().toLowerCase() ? source.venueId : null;
  if (!goodId || at) {
    const where = venueNamed(at)?.label ?? at;
    return {
      hasHistory: true,
      goodId,
      goodLabel: where ? `${goodLabel} at ${where}` : goodLabel,
      sampledWeeks: rows.length,
      askAvgMinor: history.askAvgMajor ? Math.round(history.askAvgMajor * 100) : null,
      bidAvgMinor: history.bidAvgMajor ? Math.round(history.bidAvgMajor * 100) : null,
      liveAskMinor: null,
      liveBidMinor: null,
      liveAskVsAvgPct: null,
      liveBidVsAvgPct: null,
      askBandPositionPct: null,
      stowedQty: 0,
      verdict: "other_port",
      verdictLabel: "Not Compared",
      advisoryNote: where
        ? `This is the history of ${where}. The prices here are another port's, so they are not compared with it.`
        : "No good on this board is known by that name, so nothing is compared.",
      recommendedBuyQty: 0,
      buyDipQuoteCommand: null,
      recommendedSellQty: 0,
      sellPeakCommand: null,
      lockerSellQty: 0,
      sellLockerCommand: null,
      loadLockerQty: 0,
      loadLockerCommand: null,
      depthCommand: goodId ? formatMarketDepthCommand(goodId, at) : null,
      refreshHistoryCommand: goodId ? formatMarketHistoryCommand(goodId, at) : null,
      quickScanGoods,
    };
  }
  const stowedQty = collectStowedQuantities(trade).get(goodId) ?? 0;

  let liveAskMinor: number | null = null;
  let liveAskListingId: number | null = null;
  let liveAskQty = 0;
  for (const row of trade?.asks ?? []) {
    if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
    if (normalizeGoodSlug(row.goodId || row.itemName) !== goodId) continue;
    if (liveAskMinor === null || row.unitPriceMinor < liveAskMinor) {
      liveAskMinor = Math.trunc(row.unitPriceMinor);
      liveAskListingId = typeof row.listingId === "number" && row.listingId > 0 ? Math.trunc(row.listingId) : null;
      liveAskQty = Math.trunc(row.quantity);
    }
  }

  let liveBidMinor: number | null = null;
  let liveBid: TradeAnalyzerListingLike | null = null;
  for (const row of trade?.bids ?? []) {
    if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0 || row.funded === false) continue;
    if (normalizeGoodSlug(row.goodId || row.itemName) !== goodId) continue;
    if (liveBidMinor === null || row.unitPriceMinor > liveBidMinor) {
      liveBidMinor = Math.trunc(row.unitPriceMinor);
      liveBid = row;
    }
  }

  const askAvgMinor =
    history.askAvgMajor !== null && history.askAvgMajor > 0
      ? Math.round(history.askAvgMajor * 100)
      : null;
  const bidAvgMinor =
    history.bidAvgMajor !== null && history.bidAvgMajor > 0
      ? Math.round(history.bidAvgMajor * 100)
      : null;

  const refAskMinor =
    liveAskMinor ??
    (rows[0]?.askMajor !== null && rows[0]?.askMajor !== undefined
      ? Math.round(rows[0].askMajor * 100)
      : null);
  const refBidMinor =
    liveBidMinor ??
    (rows[0]?.bidMajor !== null && rows[0]?.bidMajor !== undefined
      ? Math.round(rows[0].bidMajor * 100)
      : null);

  const liveAskVsAvgPct =
    refAskMinor !== null && askAvgMinor !== null && askAvgMinor > 0
      ? Math.round(((refAskMinor - askAvgMinor) * 100) / askAvgMinor)
      : null;
  const liveBidVsAvgPct =
    refBidMinor !== null && bidAvgMinor !== null && bidAvgMinor > 0
      ? Math.round(((refBidMinor - bidAvgMinor) * 100) / bidAvgMinor)
      : null;

  const validAsks = rows.map((r) => r.askMajor).filter((v): v is number => v !== null);
  let askBandPositionPct: number | null = null;
  if (validAsks.length >= 2 && refAskMinor !== null) {
    const minAsk = Math.min(...validAsks) * 100;
    const maxAsk = Math.max(...validAsks) * 100;
    if (maxAsk > minAsk) {
      askBandPositionPct = Math.max(0, Math.min(100, Math.round(((refAskMinor - minAsk) * 100) / (maxAsk - minAsk))));
    } else {
      askBandPositionPct = 50;
    }
  }

  const freeMassT = Math.max(
    1,
    Math.floor(Math.max(1_000, Math.trunc((trade?.stowage?.cargoMaxKg ?? UNITS.dray.cargo_kg) - (trade?.stowage?.cargoKg ?? 0))) / 1_000),
  );
  const recommendedBuyQty =
    liveAskListingId !== null && liveAskMinor !== null
      ? Math.min(10, liveAskQty, freeMassT, affordableUnits(knownCreditsMinor(trade), liveAskMinor))
      : 0;
  const sale = planLocalSale(trade, goodId, liveBid);

  const isBuyDip = liveAskVsAvgPct !== null && liveAskVsAvgPct <= -10;
  const isSellPeak = liveBidVsAvgPct !== null && liveBidVsAvgPct >= 10;

  let verdict: HistorySignalVerdict = "fair_band";
  let verdictLabel = "Fair Band";
  let advisoryNote = `${goodLabel} is trading within ±10% of its ${rows.length}w house average.`;

  if (isSellPeak && (stowedQty > 0 || !isBuyDip || Math.abs(liveBidVsAvgPct!) > Math.abs(liveAskVsAvgPct!))) {
    verdict = "sell_peak";
    verdictLabel = `Sell Peak (+${liveBidVsAvgPct}%)`;
    advisoryNote =
      sale.sellQty > 0
        ? `Live bid sits +${liveBidVsAvgPct}% above ${rows.length}w avg — strong window to offload ${sale.sellQty} unit(s) from the hold.`
        : sale.lockerSellQty > 0
        ? `Live bid sits +${liveBidVsAvgPct}% above ${rows.length}w avg — sell ${sale.lockerSellQty} unit(s) from the locker.`
        : sale.loadQty > 0
        ? `Live bid sits +${liveBidVsAvgPct}% above ${rows.length}w avg — load ${sale.loadQty} unit(s) from the locker into the hold, then sell them.`
        : `Live bid sits +${liveBidVsAvgPct}% above ${rows.length}w avg — bring stock here to lock in elevated bids.`;
  } else if (isBuyDip) {
    verdict = "buy_dip";
    verdictLabel = `Buy Dip (${liveAskVsAvgPct}%)`;
    advisoryNote =
      recommendedBuyQty > 0
        ? `Live ask sits ${liveAskVsAvgPct}% below ${rows.length}w avg — accumulate up to ${recommendedBuyQty} unit(s) for mean reversion.`
        : `Ask sits ${liveAskVsAvgPct}% below ${rows.length}w avg — check local depth to accumulate cheaply.`;
  }

  return {
    hasHistory: true,
    goodId,
    goodLabel,
    sampledWeeks: rows.length,
    askAvgMinor,
    bidAvgMinor,
    liveAskMinor,
    liveBidMinor,
    liveAskVsAvgPct,
    liveBidVsAvgPct,
    askBandPositionPct,
    stowedQty,
    verdict,
    verdictLabel,
    advisoryNote,
    recommendedBuyQty,
    buyDipQuoteCommand:
      liveAskListingId !== null && recommendedBuyQty > 0
        ? `+market/quote ${liveAskListingId}=${recommendedBuyQty}`
        : null,
    recommendedSellQty: sale.sellQty,
    sellPeakCommand: sale.sellCommand,
    lockerSellQty: sale.lockerSellQty,
    sellLockerCommand: sale.sellLockerCommand,
    loadLockerQty: sale.loadQty,
    loadLockerCommand: sale.loadCommand,
    depthCommand: `+market/depth tacsim:${goodId}`,
    refreshHistoryCommand: `+market/history tacsim:${goodId}`,
    quickScanGoods,
  };
}

// ── Wave PB: Crew Payroll & Passage Burn Economics + Governed Core Shop Upgrade & End-User Planner ──

export type PayrollSustainabilityStatus = "solo" | "active";

export interface CrewPayrollBurnPlan {
  crewCount: number;
  activePassengerCount: number;
  readyToBoardPassengerCount: number;
  totalSoulsAboard: number;
  dailyCrewWageMinor: number;
  dailyProvisionsCostMinor: number;
  dailyOperatingBurnMinor: number;
  pendingPassengerFareMinor: number;
  haveProvisionsDays: number;
  provisionsRunwayDays: number;
  cashRunwayDays: number | null;
  status: PayrollSustainabilityStatus;
  statusLabel: string;
  advisoryNote: string;
  refreshCrewCommand: string;
  refreshPassagesCommand: string;
  boardNextPassengerCommand: string | null;
  topUpProvisionsCommand: string | null;
  missingProvisionsDays: number;
}

function parseDailyCrewWageMinor(wageSummary: string | null | undefined): number {
  const s = (wageSummary ?? "").trim();
  if (!s || /no\s+wage/i.test(s)) return 0;
  const raw = parseBayQuoteCreditsMinor(s);
  if (raw <= 0) return 0;
  if (/(?:\/\s*w(?:ee)?k|per\s+(?:ic\s+)?week)/i.test(s)) return Math.round(raw / 7);
  if (/(?:\/\s*h(?:ou)?r|per\s+(?:ic\s+)?hour)/i.test(s)) return raw * 24;
  return raw;
}

export function buildCrewPayrollBurnAdvisor(
  roster: ParsedActiveRoster | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): CrewPayrollBurnPlan {
  const crew = roster?.crew ?? [];
  const passengers = roster?.passengers ?? [];
  const creditsMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));

  let dailyCrewWageMinor = 0;
  for (const c of crew) {
    dailyCrewWageMinor += parseDailyCrewWageMinor(c.wageSummary);
  }

  let activePassengerCount = 0;
  let readyToBoardPassengerCount = 0;
  let pendingPassengerFareMinor = 0;
  let boardNextPassengerCommand: string | null = null;
  for (const p of passengers) {
    if (p.phase === "delivered" || p.phase === "canceled") continue;
    activePassengerCount += 1;
    pendingPassengerFareMinor += parseBayQuoteCreditsMinor(p.fareText);
    if (p.canBoard && p.boardCommand) {
      readyToBoardPassengerCount += 1;
      if (!boardNextPassengerCommand) boardNextPassengerCommand = p.boardCommand;
    }
  }

  const totalSoulsAboard = 1 + crew.length + activePassengerCount;
  const dailyProvisionsCostMinor = costOfNeed(trade, "provisions", totalSoulsAboard);
  const dailyOperatingBurnMinor = dailyCrewWageMinor + dailyProvisionsCostMinor;

  const haveProvisionsDays = Math.max(0, Math.trunc(trade?.stowage?.provisionsCrewDays ?? 0));
  const provisionsRunwayDays = Math.floor(haveProvisionsDays / Math.max(1, totalSoulsAboard));
  const targetProvisionsDays = 14 * totalSoulsAboard;
  const missingProvisionsDays = Math.max(0, targetProvisionsDays - haveProvisionsDays);

  let topUpProvisionsCommand: string | null = null;
  if (missingProvisionsDays > 0 && trade?.asks?.length) {
    let bestProvId: number | null = null;
    let bestProvPrice = Number.MAX_SAFE_INTEGER;
    let bestProvQty = 0;
    for (const row of trade.asks) {
      if (!row || row.quantity <= 0 || row.unitPriceMinor <= 0) continue;
      if (normalizeGoodSlug(row.goodId || row.itemName) !== "provisions") continue;
      if (row.unitPriceMinor < bestProvPrice) {
        bestProvPrice = row.unitPriceMinor;
        bestProvId = typeof row.listingId === "number" && row.listingId > 0 ? Math.trunc(row.listingId) : null;
        bestProvQty = Math.trunc(row.quantity);
      }
    }
    if (bestProvId !== null && bestProvQty > 0) {
      const q = Math.min(missingProvisionsDays, bestProvQty);
      if (q > 0) topUpProvisionsCommand = `+market/quote ${bestProvId}=${q}`;
    }
  }

  const cashRunwayDays =
    dailyOperatingBurnMinor > 0 ? Math.floor(creditsMinor / dailyOperatingBurnMinor) : null;

  let status: PayrollSustainabilityStatus = "solo";
  let statusLabel = "Solo Ops";
  let advisoryNote = `Solo command burning ${formatMinorCreditsCompact(dailyProvisionsCostMinor)}/d in provisions (${provisionsRunwayDays}d galley runway).`;

  if (crew.length > 0 || activePassengerCount > 0) {
    status = "active";
    statusLabel = "Roster Active";
    advisoryNote = `${totalSoulsAboard} aboard burning ${formatMinorCreditsCompact(dailyOperatingBurnMinor)}/d total (${cashRunwayDays ?? 0}d cash runway).`;
  }

  return {
    crewCount: crew.length,
    activePassengerCount,
    readyToBoardPassengerCount,
    totalSoulsAboard,
    dailyCrewWageMinor,
    dailyProvisionsCostMinor,
    dailyOperatingBurnMinor,
    pendingPassengerFareMinor,
    haveProvisionsDays,
    provisionsRunwayDays,
    cashRunwayDays,
    status,
    statusLabel,
    advisoryNote,
    refreshCrewCommand: "+sortie/contract",
    refreshPassagesCommand: "+passage",
    boardNextPassengerCommand,
    topUpProvisionsCommand,
    missingProvisionsDays,
  };
}

export interface CoreUpgradeTierRow {
  coreClass: "I" | "II" | "III";
  title: string;
  roleSummary: string;
  requiresEndUser: boolean;
  blockedByEndUser: boolean;
  heldInHand: boolean;
  quotedPriceMinor: number | null;
  quotedHoursText: string | null;
  netOutlayAfterBuyBackMinor: number | null;
  affordableNow: boolean;
  shortfallMinor: number;
  previewBuyCommand: string;
  buyConfirmCommand: string | null;
}

export interface CoreUpgradePlannerPlan {
  shopLocation: string | null;
  coresInHandCount: number;
  firstCoreInHandRef: string | null;
  firstCoreInHandClass: string | null;
  endUserState: EndUserStandingState | "unknown";
  endUserRegistered: boolean;
  endUserLabel: string;
  buyBackQuoteCoreId: string | null;
  buyBackQuoteMinor: number;
  buyBackConfirmCommand: string | null;
  quoteTradeInCommand: string | null;
  previewFitCommand: string | null;
  standingOffersCount: number;
  refreshCoreShopCommand: string;
  refreshCoreOffersCommand: string;
  checkEndUserCommand: string;
  applyEndUserCommand: string | null;
  applyEndUserRequiresConfirm: boolean;
  tiers: CoreUpgradeTierRow[];
}

export function buildCoreUpgradePlanner(
  coreDesk: ParsedCoreDesk | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  fallbackHullRef = "ship",
): CoreUpgradePlannerPlan {
  const creditsMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const hullRef = (fallbackHullRef ?? "").trim() || "ship";
  const coresInHand = coreDesk?.coresInHand ?? [];
  const firstHand = coresInHand[0] ?? null;

  const eu = coreDesk?.endUserStatus ?? null;
  const endUserState: EndUserStandingState | "unknown" = eu?.state ?? "unknown";
  const endUserRegistered = endUserState === "registered";

  let endUserLabel = "Check Registry";
  let applyEndUserCommand: string | null = null;
  let applyEndUserRequiresConfirm = false;
  if (endUserState === "registered") {
    endUserLabel = eu?.accountId ? `Class III Registered (#${eu.accountId})` : "Class III Registered";
  } else if (endUserState === "suspended") {
    endUserLabel = "End-User Suspended";
  } else if (endUserState === "preview") {
    endUserLabel = eu?.feeText ? `Fee Quoted (${eu.feeText})` : "Registration Quoted";
    applyEndUserCommand = "+enduser/apply go";
    applyEndUserRequiresConfirm = true;
  } else if (endUserState === "unlisted") {
    endUserLabel = "Unlisted (Apply for Class III)";
    applyEndUserCommand = "+enduser/apply";
    applyEndUserRequiresConfirm = false;
  }

  const sellQuote = coreDesk?.sellQuote ?? null;
  const buyBackQuoteMinor = sellQuote ? parseBayQuoteCreditsMinor(sellQuote.priceText) : 0;
  const buyBackConfirmCommand = sellQuote?.confirmCommand ?? null;
  const quoteTradeInCommand =
    !sellQuote && firstHand ? `+core/sell ${firstHand.coreRef}` : null;
  const previewFitCommand = firstHand ? `+core/fit ${firstHand.coreRef}=${hullRef}` : null;

  const buyPreview = coreDesk?.buyPreview ?? null;
  const tiers: CoreUpgradeTierRow[] = CORE_CATALOGUE_TIERS.map((tier) => {
    const heldInHand = coresInHand.some(
      (c) => c.coreClass.toUpperCase() === tier.coreClass,
    );
    const blockedByEndUser = tier.requiresEndUser && !endUserRegistered;
    const isQuoted =
      buyPreview !== null && buyPreview.coreClass.toUpperCase() === tier.coreClass;
    const quotedPriceMinor = isQuoted ? parseBayQuoteCreditsMinor(buyPreview!.priceText) : null;
    const netOutlayAfterBuyBackMinor =
      quotedPriceMinor !== null ? Math.max(0, quotedPriceMinor - buyBackQuoteMinor) : null;
    const shortfallMinor =
      netOutlayAfterBuyBackMinor !== null ? Math.max(0, netOutlayAfterBuyBackMinor - creditsMinor) : 0;
    const affordableNow =
      netOutlayAfterBuyBackMinor !== null && !blockedByEndUser && shortfallMinor === 0;

    return {
      coreClass: tier.coreClass,
      title: tier.title,
      roleSummary: tier.roleSummary,
      requiresEndUser: tier.requiresEndUser,
      blockedByEndUser,
      heldInHand,
      quotedPriceMinor,
      quotedHoursText: isQuoted ? buyPreview!.hoursText : null,
      netOutlayAfterBuyBackMinor,
      affordableNow,
      shortfallMinor,
      previewBuyCommand: `+core/buy ${tier.coreClass}`,
      buyConfirmCommand: isQuoted && !blockedByEndUser ? `+core/buy ${tier.coreClass} go` : null,
    };
  });

  return {
    shopLocation: coreDesk?.shopLocation ?? null,
    coresInHandCount: coresInHand.length,
    firstCoreInHandRef: firstHand?.coreRef ?? null,
    firstCoreInHandClass: firstHand?.coreClass ?? null,
    endUserState,
    endUserRegistered,
    endUserLabel,
    buyBackQuoteCoreId: sellQuote?.coreId ?? null,
    buyBackQuoteMinor,
    buyBackConfirmCommand,
    quoteTradeInCommand,
    previewFitCommand,
    standingOffersCount: coreDesk?.offers?.length ?? 0,
    refreshCoreShopCommand: "+core",
    refreshCoreOffersCommand: "+core/offers",
    checkEndUserCommand: "+enduser/show",
    applyEndUserCommand,
    applyEndUserRequiresConfirm,
    tiers,
  };
}

// ── Wave PC: Ground Mining Prospector Hopper Cycle Planner & Fleet Custody / Bay Readiness Advisor ──

export const PROSPECTOR_HOPPER_MAX_KG = UNITS.tv_prospector.hopper_kg;
export const PROSPECTOR_HOPPER_MAX_L = UNITS.tv_prospector.hopper_l;

/** A full hopper of one ore, by its mass or its volume. */
const rigHopperTonnes = (ore: GoodId): number =>
  Math.min(Math.floor(tonnes(PROSPECTOR_HOPPER_MAX_KG)), Math.floor(PROSPECTOR_HOPPER_MAX_L / GOODS[ore].volume_l));

export interface MiningRigOreCycleRow {
  oreGood: string;
  label: string;
  volumeLPerTonne: number;
  rigHopperTonnes: number;
  hopperConstraint: "mass" | "volume";
  hopperConstraintLabel: string;
  liveBidUnitMinor: number;
  isLiveQuote: boolean;
  rigTripRevenueMinor: number;
  carrierCapacityTonnes: number;
  tripsToFillCarrier: number;
  carrierFillRevenueMinor: number;
}

export interface MiningRigCyclePlannerPlan {
  carrierFreeMassTonnes: number;
  carrierFreeVolumeL: number;
  trackedRigCount: number;
  jammedRigCount: number;
  activeRigLoanCount: number;
  pendingLoanOfferCommand: string | null;
  bestOreGood: string;
  bestOreLabel: string;
  bestRigTripRevenueMinor: number;
  bayAccessOutCommand: string;
  refreshClaimsCommand: string;
  ores: MiningRigOreCycleRow[];
}

export function buildMiningRigCyclePlanner(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  autonomyDesk?: ParsedAutonomyAndCaptivesDesk | null,
): MiningRigCyclePlannerPlan {
  const freeKg = Math.max(
    1_000,
    Math.trunc((trade?.stowage?.cargoMaxKg ?? UNITS.dray.cargo_kg) - (trade?.stowage?.cargoKg ?? 0)),
  );
  const freeMassT = Math.max(1, Math.floor(freeKg / 1_000));
  const freeVolL = Math.max(
    1_000,
    Math.trunc((trade?.stowage?.cargoMaxL ?? UNITS.dray.cargo_l) - (trade?.stowage?.cargoL ?? 0)),
  );

  const ores: MiningRigOreCycleRow[] = [];

  for (const spec of SHIPPED_MINING_ORES) {
    const byMass = Math.floor(PROSPECTOR_HOPPER_MAX_KG / 1_000);
    const byVol = Math.floor(PROSPECTOR_HOPPER_MAX_L / Math.max(1, spec.volumeLPerTonne));
    const rigHopperTonnes = Math.max(1, Math.min(byMass, byVol));
    const hopperConstraint: "mass" | "volume" = byVol < byMass ? "volume" : "mass";
    const hopperConstraintLabel =
      hopperConstraint === "volume" ? `Volume ${PROSPECTOR_HOPPER_MAX_L / 1000}m3` : `Mass ${byMass}t`;

    const carrierCapByVol = Math.floor(freeVolL / Math.max(1, spec.volumeLPerTonne));
    const carrierCapacityTonnes = Math.max(1, Math.min(freeMassT, carrierCapByVol));

    const liveQuote = bestSaleForGood(trade, spec.oreGood, carrierCapacityTonnes);
    const liveBidUnitMinor = liveQuote ? liveQuote.unitMinor : spec.referenceMinor;
    const isLiveQuote = liveQuote !== null;
    const tripsToFillCarrier = Math.max(1, Math.ceil(carrierCapacityTonnes / rigHopperTonnes));
    const rigTripRevenueMinor =
      bestSaleForGood(trade, spec.oreGood, rigHopperTonnes)?.valueMinor ?? rigHopperTonnes * spec.referenceMinor;
    const carrierFillRevenueMinor = liveQuote?.valueMinor ?? carrierCapacityTonnes * spec.referenceMinor;

    ores.push({
      oreGood: spec.oreGood,
      label: spec.label,
      volumeLPerTonne: spec.volumeLPerTonne,
      rigHopperTonnes,
      hopperConstraint,
      hopperConstraintLabel,
      liveBidUnitMinor,
      isLiveQuote,
      rigTripRevenueMinor,
      carrierCapacityTonnes,
      tripsToFillCarrier,
      carrierFillRevenueMinor,
    });
  }

  ores.sort((a, b) => {
    if (b.rigTripRevenueMinor !== a.rigTripRevenueMinor) {
      return b.rigTripRevenueMinor - a.rigTripRevenueMinor;
    }
    return b.carrierFillRevenueMinor - a.carrierFillRevenueMinor;
  });

  const rigPostures = autonomyDesk?.rigPostures ?? [];
  const jammedRigCount = rigPostures.filter((r) => r.delivery === "jammed").length;
  const activeRigLoanCount = (autonomyDesk?.rigLoans ?? []).filter((l) => l.allowed).length;
  const best = ores[0]!;

  return {
    carrierFreeMassTonnes: freeMassT,
    carrierFreeVolumeL: freeVolL,
    trackedRigCount: rigPostures.length,
    jammedRigCount,
    activeRigLoanCount,
    pendingLoanOfferCommand: autonomyDesk?.pendingLoanOffer?.acceptCommand ?? null,
    bestOreGood: best.oreGood,
    bestOreLabel: best.label,
    bestRigTripRevenueMinor: best.rigTripRevenueMinor,
    bayAccessOutCommand: "+tv/bay out",
    refreshClaimsCommand: "+claim/list",
    ores,
  };
}

export type FleetBayReadinessVerdict =
  | "not_inspected"
  | "fleet_ready"
  | "needs_maintenance"
  | "refit_locked"
  | "asset_frozen";

export interface FleetBayReadinessPlan {
  hullRef: string;
  totalAssets: number;
  frozenAssetCount: number;
  activeVaultCount: number;
  activeGrantCount: number;
  bayInspected: boolean;
  hullDamaged: boolean;
  ordnanceShort: boolean;
  pendingBayJobCount: number;
  shipMindSealed: boolean;
  shipMindSummary: string;
  /** Null until a bay report is read: a hull that nobody inspected is not a ready one (53a B-098). */
  readinessScorePct: number | null;
  verdict: FleetBayReadinessVerdict;
  verdictLabel: string;
  blockers: string[];
  refreshAssetsCommand: string;
  inspectBayCommand: string;
  checkMindCommand: string;
  unsealMindPreviewCommand: string | null;
  unsealMindConfirmCommand: string | null;
  rearmBayCommand: string | null;
}

export function buildFleetBayReadinessAdvisor(
  custodyDesk: ParsedFleetCustodyDesk | null | undefined,
  bayReport: ParsedBayReport | null | undefined,
  wreckDesk: ParsedWreckAndLedgerDesk | null | undefined,
  fallbackHullRef = "ship",
): FleetBayReadinessPlan {
  const hullRef = bayReport?.hullRef?.trim() || (fallbackHullRef ?? "").trim() || "ship";
  const assets = custodyDesk?.assets ?? [];
  const vaults = custodyDesk?.vaults ?? [];
  const grants = custodyDesk?.unitGrants ?? [];

  const totalAssets = assets.length;
  const frozenAssetCount = assets.filter((a) => a.frozen).length;
  const activeVaultCount = vaults.filter((v) => v.isActive).length;
  const activeGrantCount = grants.filter((g) => g.isActive).length;

  const bayInspected = Boolean(bayReport?.hasReport);
  const hullDamaged = Boolean(bayReport?.hasReport && bayReport?.hasDamage);
  const ordnanceShort = Boolean(bayReport?.hasReport && bayReport?.hasShortAmmo);
  const pendingBayJobCount = bayReport?.quotedJobs?.length ?? 0;

  const shipMind = wreckDesk?.shipMind ?? null;
  const shipMindSealed = Boolean(shipMind?.refitBlocked);
  const shipMindSummary =
    shipMind && shipMind.state !== "unknown" ? shipMind.summaryText : "Mind berth not checked";

  let score = 100;
  const blockers: string[] = [];
  if (frozenAssetCount > 0) {
    score -= 20;
    blockers.push(`${frozenAssetCount} frozen fleet asset(s)`);
  }
  if (shipMindSealed) {
    score -= 25;
    blockers.push("Ship mind sealed (blocks hull refit)");
  }
  if (hullDamaged) {
    score -= 35;
    blockers.push("Hull/system battle damage in bay");
  }
  if (ordnanceShort) {
    score -= 20;
    blockers.push("Bay ordnance magazines below full load");
  }
  const readinessScorePct = bayInspected ? Math.max(0, Math.min(100, score)) : null;

  let verdict: FleetBayReadinessVerdict = bayInspected ? "fleet_ready" : "not_inspected";
  let verdictLabel = bayInspected ? "Fleet Ready" : "Bay Not Inspected";
  if (frozenAssetCount > 0) {
    verdict = "asset_frozen";
    verdictLabel = "Asset Frozen";
  } else if (shipMindSealed) {
    verdict = "refit_locked";
    verdictLabel = "Refit Lock";
  } else if (hullDamaged || ordnanceShort) {
    verdict = "needs_maintenance";
    verdictLabel = "Bay Work Needed";
  }

  return {
    hullRef,
    totalAssets,
    frozenAssetCount,
    activeVaultCount,
    activeGrantCount,
    bayInspected,
    hullDamaged,
    ordnanceShort,
    pendingBayJobCount,
    shipMindSealed,
    shipMindSummary,
    readinessScorePct,
    verdict,
    verdictLabel,
    blockers,
    refreshAssetsCommand: "@asset/list",
    inspectBayCommand: `+bay ${hullRef}`,
    checkMindCommand: "+ship/mind",
    unsealMindPreviewCommand: shipMindSealed ? "+ship/mind off" : null,
    unsealMindConfirmCommand: shipMindSealed ? "+ship/mind off go" : null,
    rearmBayCommand: buildQuotedBayOrder(bayReport, ["rearm"]),
  };
}

// ── Wave PD: Personal Order Book Competitiveness Auditor & Field Repair Bale Logistics Planner ──

export type PersonalListingCompStatus = "competitive" | "undercut" | "outbid" | "not_compared";

export interface PersonalListingAuditRow {
  listingId: string;
  side: "ask" | "bid";
  goodId: string | null;
  itemName: string;
  quantity: number;
  unitPriceMinor: number;
  totalExposureMinor: number;
  bestCompetitorMinor: number | null;
  gapMinor: number;
  suggestedPriceMinor: number | null;
  status: PersonalListingCompStatus;
  statusLabel: string;
  withdrawCommand: string;
  depthCommand: string;
}

export interface PersonalOrderBookAdvisorPlan {
  listingCount: number;
  undercutCount: number;
  /** Listings at a port whose board is not the one read here. */
  notComparedCount: number;
  openQuoteCount: number;
  totalAskInventoryMinor: number;
  totalEscrowedBidMinor: number;
  slotSummary: string | null;
  refreshMineCommand: string;
  refreshOrdersCommand: string;
  rows: PersonalListingAuditRow[];
}

export function buildPersonalOrderBookAdvisor(
  personalDesk: ParsedPersonalMarketDesk | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  goodsById?: ReadonlyMap<string, GoodItemDef> | null,
): PersonalOrderBookAdvisorPlan {
  const listings = personalDesk?.listings ?? [];
  const openQuoteCount = personalDesk?.quotes?.length ?? 0;
  const here = resolveCanonicalVenuePortId(trade?.venueId);

  let undercutCount = 0;
  let notComparedCount = 0;
  let totalAskInventoryMinor = 0;
  let totalEscrowedBidMinor = 0;
  const rows: PersonalListingAuditRow[] = [];

  for (const item of listings) {
    const qty = Math.max(1, Number.parseInt(item.quantityText.replace(/,/g, ""), 10) || 1);
    const unitMinor = parseBayQuoteCreditsMinor(item.unitPriceText);
    const exposure = qty * unitMinor;
    // Null for a titled object, which is sold by its own name and has no good's book.
    const goodId = goodCodeNamed(item.itemName, goodsById);
    // The server lists what is on sale at every port, and only the board here is read (53a B-083).
    const at = resolveCanonicalVenuePortId(item.venue);
    const onBoardHere = here !== "" && at === here;

    if (item.side === "ask") totalAskInventoryMinor += exposure;
    else totalEscrowedBidMinor += exposure;

    let bestCompetitorMinor: number | null = null;
    if (!onBoardHere) {
      notComparedCount += 1;
    } else if (item.side === "ask") {
      for (const a of trade?.asks ?? []) {
        if (!a || a.quantity <= 0 || a.unitPriceMinor <= 0) continue;
        if (String(a.listingId ?? "") === item.listingId) continue;
        if (normalizeGoodSlug(a.goodId || a.itemName) !== goodId) continue;
        if (bestCompetitorMinor === null || a.unitPriceMinor < bestCompetitorMinor) {
          bestCompetitorMinor = Math.trunc(a.unitPriceMinor);
        }
      }
    } else {
      for (const b of trade?.bids ?? []) {
        if (!b || b.quantity <= 0 || b.unitPriceMinor <= 0 || b.funded === false) continue;
        if (String(b.listingId ?? "") === item.listingId) continue;
        if (normalizeGoodSlug(b.goodId || b.itemName) !== goodId) continue;
        if (bestCompetitorMinor === null || b.unitPriceMinor > bestCompetitorMinor) {
          bestCompetitorMinor = Math.trunc(b.unitPriceMinor);
        }
      }
    }

    let status: PersonalListingCompStatus = onBoardHere ? "competitive" : "not_compared";
    let statusLabel = onBoardHere ? "Top of Book" : "Not Compared";
    let gapMinor = 0;
    let suggestedPriceMinor: number | null = null;

    if (item.side === "ask" && bestCompetitorMinor !== null && unitMinor > bestCompetitorMinor) {
      status = "undercut";
      statusLabel = "Undercut";
      gapMinor = unitMinor - bestCompetitorMinor;
      suggestedPriceMinor = Math.max(100, bestCompetitorMinor - 100);
      undercutCount += 1;
    } else if (item.side === "bid" && bestCompetitorMinor !== null && unitMinor < bestCompetitorMinor) {
      status = "outbid";
      statusLabel = "Outbid";
      gapMinor = bestCompetitorMinor - unitMinor;
      suggestedPriceMinor = bestCompetitorMinor + 100;
      undercutCount += 1;
    }

    rows.push({
      listingId: item.listingId,
      side: item.side,
      goodId,
      itemName: item.itemName,
      quantity: qty,
      unitPriceMinor: unitMinor,
      totalExposureMinor: exposure,
      bestCompetitorMinor,
      gapMinor,
      suggestedPriceMinor,
      status,
      statusLabel,
      withdrawCommand: item.withdrawCommand || `+market/withdraw ${item.listingId}`,
      depthCommand: goodId ? formatMarketDepthCommand(goodId, onBoardHere ? null : at) : `+market/show ${item.listingId}`,
    });
  }

  rows.sort((a, b) => {
    const aBad = a.suggestedPriceMinor !== null ? 1 : 0;
    const bBad = b.suggestedPriceMinor !== null ? 1 : 0;
    if (aBad !== bBad) return bBad - aBad;
    return b.totalExposureMinor - a.totalExposureMinor;
  });

  return {
    listingCount: rows.length,
    undercutCount,
    notComparedCount,
    openQuoteCount,
    totalAskInventoryMinor,
    totalEscrowedBidMinor,
    slotSummary: personalDesk?.slotSummary ?? null,
    refreshMineCommand: "+market/mine",
    refreshOrdersCommand: "+market/orders",
    rows,
  };
}

export type FieldBaleLogisticsStatus = "return_bale" | "take_berth" | "stock_bale" | "ready";

export interface FieldRepairBalePlan {
  hullRef: string;
  hasBale: boolean;
  baleAlloysKg: number;
  baleFittingsKg: number;
  baleTotalKg: number;
  baleLiquidationMinor: number;
  stowedAlloysTonnes: number;
  stowedPartsTonnes: number;
  missingAlloysTonnes: number;
  missingPartsTonnes: number;
  hullDamaged: boolean;
  inWorkshop: boolean;
  awayFromPort: boolean;
  totalRepairCostMinor: number;
  status: FieldBaleLogisticsStatus;
  statusLabel: string;
  advisoryNote: string;
  inspectBayCommand: string;
  takeBerthCommand: string | null;
  returnBaleCommand: string | null;
  quoteAlloysCommand: string | null;
  quotePartsCommand: string | null;
  craftAlloysCommand: string;
  craftPartsCommand: string;
}

export function buildFieldRepairBalePlanner(
  bayReport: ParsedBayReport | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  fallbackHullRef = "ship",
): FieldRepairBalePlan {
  const hullRef = bayReport?.hullRef?.trim() || (fallbackHullRef ?? "").trim() || "ship";
  const baleAlloysKg = Math.max(0, Math.trunc(bayReport?.baleAlloysKg ?? 0));
  const baleFittingsKg = Math.max(0, Math.trunc(bayReport?.baleFittingsKg ?? 0));
  const baleTotalKg = baleAlloysKg + baleFittingsKg;
  const hasBale =
    baleTotalKg > 0 ||
    (bayReport?.baleAlloysKg !== null && bayReport?.baleAlloysKg !== undefined) ||
    (bayReport?.baleFittingsKg !== null && bayReport?.baleFittingsKg !== undefined);

  const alloyBid = bestSaleForGood(trade, "structural_alloys", 1)?.unitMinor ?? GOODS.structural_alloys.reference_minor;
  const partsBid = bestSaleForGood(trade, "industrial_parts", 1)?.unitMinor ?? GOODS.industrial_parts.reference_minor;
  const baleLiquidationMinor =
    Math.round((baleAlloysKg / 1_000) * alloyBid) +
    Math.round((baleFittingsKg / 1_000) * partsBid);

  const stowed = collectStowedQuantities(trade);
  const stowedAlloysTonnes = stowed.get("structural_alloys") ?? 0;
  const stowedPartsTonnes = stowed.get("industrial_parts") ?? 0;

  const missingAlloysTonnes = Math.max(0, 2 - stowedAlloysTonnes - Math.floor(baleAlloysKg / 1_000));
  const missingPartsTonnes = Math.max(0, 1 - stowedPartsTonnes - Math.floor(baleFittingsKg / 1_000));

  const findBestAskQuote = (slug: string, qty: number): string | null => {
    if (qty <= 0 || !trade?.asks?.length) return null;
    let bestId: number | null = null;
    let bestPrice = Number.MAX_SAFE_INTEGER;
    let bestAvail = 0;
    for (const a of trade.asks) {
      if (!a || a.quantity <= 0 || a.unitPriceMinor <= 0) continue;
      if (normalizeGoodSlug(a.goodId || a.itemName) !== slug) continue;
      if (a.unitPriceMinor < bestPrice) {
        bestPrice = a.unitPriceMinor;
        bestId = typeof a.listingId === "number" && a.listingId > 0 ? Math.trunc(a.listingId) : null;
        bestAvail = Math.trunc(a.quantity);
      }
    }
    if (bestId === null || bestAvail <= 0) return null;
    return `+market/quote ${bestId}=${Math.min(qty, bestAvail)}`;
  };

  const hullDamaged = Boolean(bayReport?.hasReport && bayReport?.hasDamage);
  const inWorkshop = Boolean(bayReport?.inWorkshop);
  const inCarrierBay = Boolean(bayReport?.inCarrierBay);
  const awayFromPort = Boolean(bayReport?.awayFromPort);

  let totalRepairCostMinor = 0;
  for (const j of bayReport?.quotedJobs ?? []) {
    totalRepairCostMinor += parseBayQuoteCreditsMinor(j.costText);
  }

  let status: FieldBaleLogisticsStatus = "ready";
  let statusLabel = "Spares Ready";
  let advisoryNote = `Hold carries ${stowedAlloysTonnes}t alloys + ${stowedPartsTonnes}t parts for field patching.`;

  if (hasBale && !hullDamaged && baleTotalKg > 0) {
    status = "return_bale";
    statusLabel = "Return Unused Bale";
    advisoryNote = `Opened bale holds ${baleAlloysKg} kg alloys + ${baleFittingsKg} kg fittings (${formatMinorCreditsCompact(baleLiquidationMinor)}) — return to hold before departure.`;
  } else if (hullDamaged && !inWorkshop && !inCarrierBay && !awayFromPort) {
    status = "take_berth";
    statusLabel = "Berth Required";
    advisoryNote = `Hull shows damage (${formatMinorCreditsCompact(totalRepairCostMinor)} quoted) — claim a workshop berth for repairs.`;
  } else if (!hasBale && (missingAlloysTonnes > 0 || missingPartsTonnes > 0)) {
    status = "stock_bale";
    statusLabel = "Stock Field Spares";
    advisoryNote = `Recommended 2t alloys / 1t parts field kit short by ${missingAlloysTonnes}t alloys and ${missingPartsTonnes}t parts.`;
  }

  return {
    hullRef,
    hasBale,
    baleAlloysKg,
    baleFittingsKg,
    baleTotalKg,
    baleLiquidationMinor,
    stowedAlloysTonnes,
    stowedPartsTonnes,
    missingAlloysTonnes,
    missingPartsTonnes,
    hullDamaged,
    inWorkshop,
    awayFromPort,
    totalRepairCostMinor,
    status,
    statusLabel,
    advisoryNote,
    inspectBayCommand: `+bay ${hullRef}`,
    takeBerthCommand: hullDamaged && !inWorkshop && !inCarrierBay && !awayFromPort ? `+bay/berth ${hullRef}` : null,
    returnBaleCommand: hasBale && baleTotalKg > 0 ? `+bay/return ${hullRef}` : null,
    quoteAlloysCommand: findBestAskQuote("structural_alloys", missingAlloysTonnes),
    quotePartsCommand: findBestAskQuote("industrial_parts", missingPartsTonnes),
    craftAlloysCommand: "+works/quote structural_alloys 1",
    craftPartsCommand: "+works/quote fittings 1",
  };
}

// ── Wave PE: Mind License & AI Fleet Operating Economics + Active Contract & Escort Risk Advisor ──

export type MindLicenseUrgencyStatus =
  | "renewal_urgent"
  | "escrow_waiting"
  | "offer_expiring"
  | "healthy"
  | "empty";

export interface MindLicenseEconomicsPlan {
  holdingsCount: number;
  marketListingsCount: number;
  waitingEscrowCount: number;
  privateOfferCount: number;
  renewalLicenseId: string | null;
  renewalHoursLeft: number | null;
  renewalCostMinor: number;
  renewalAffordable: boolean;
  shipMindSealed: boolean;
  status: MindLicenseUrgencyStatus;
  statusLabel: string;
  advisoryNote: string;
  priorityActionLabel: string | null;
  priorityActionCommand: string | null;
  priorityRequiresConfirm: boolean;
  browseMarketCommand: string;
  refreshHoldingsCommand: string;
}

export function buildMindLicenseEconomicsAdvisor(
  mindDesk: ParsedMindMarketDesk | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  wreckDesk?: ParsedWreckAndLedgerDesk | null,
): MindLicenseEconomicsPlan {
  const creditsMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const holdingsCount = mindDesk?.holdings?.length ?? 0;
  const marketListingsCount = mindDesk?.listings?.length ?? 0;
  const waiting = mindDesk?.waitingPurchases ?? [];
  const offers = mindDesk?.privateTradeOffers ?? [];
  const renewal = mindDesk?.renewalOffer ?? null;
  const shipMindSealed = Boolean(wreckDesk?.shipMind?.refitBlocked);

  const renewalCostMinor = renewal ? parseBayQuoteCreditsMinor(renewal.priceText) : 0;
  const renewalAffordable = renewal !== null && creditsMinor >= renewalCostMinor;
  const renewalHoursLeft = renewal ? renewal.hoursLeft : null;

  let status: MindLicenseUrgencyStatus = holdingsCount > 0 ? "healthy" : "empty";
  let statusLabel = holdingsCount > 0 ? "Licenses Current" : "No Licenses Loaded";
  let advisoryNote =
    holdingsCount > 0
      ? `${holdingsCount} active mind license(s) held with no urgent renewals or waiting escrows.`
      : "Refresh holdings or browse the mind market to provision autonomous rig and ship minds.";
  let priorityActionLabel: string | null = null;
  let priorityActionCommand: string | null = null;
  let priorityRequiresConfirm = false;

  if (renewal && renewal.payCommand) {
    status = "renewal_urgent";
    statusLabel = `Renewal Due (${renewal.hoursLeft}h)`;
    advisoryNote = renewalAffordable
      ? `License #${renewal.licenseId} renews for ${formatMinorCreditsCompact(renewalCostMinor)} (${renewal.termDays}+${renewal.graceDays}d) — cash covers renewal.`
      : `License #${renewal.licenseId} needs ${formatMinorCreditsCompact(renewalCostMinor)} (${renewal.hoursLeft}h left) — short ${formatMinorCreditsCompact(Math.max(0, renewalCostMinor - creditsMinor))}.`;
    priorityActionLabel = `Pay Renewal #${renewal.licenseId}`;
    priorityActionCommand = renewal.payCommand;
    priorityRequiresConfirm = true;
  } else if (waiting.length > 0 && waiting[0]?.completeCommand) {
    const first = waiting[0]!;
    status = "escrow_waiting";
    statusLabel = `Escrow Waiting (${waiting.length})`;
    advisoryNote = `Payment for listing ${first.code} is held in escrow — complete claim to issue the license.`;
    priorityActionLabel = `Claim ${first.code}`;
    priorityActionCommand = first.completeCommand;
    priorityRequiresConfirm = true;
  } else if (offers.length > 0 && offers[0]?.acceptCommand) {
    const first = offers[0]!;
    status = "offer_expiring";
    statusLabel = `Private Offer (${first.minutesLeft}m)`;
    advisoryNote = `${first.kind === "resale" ? "Resale" : "Charter"} offer on #${first.subjectId} for ${first.priceText} expires in ${first.minutesLeft}m.`;
    priorityActionLabel = `Accept #${first.subjectId}`;
    priorityActionCommand = first.acceptCommand;
    priorityRequiresConfirm = true;
  }

  return {
    holdingsCount,
    marketListingsCount,
    waitingEscrowCount: waiting.length,
    privateOfferCount: offers.length,
    renewalLicenseId: renewal?.licenseId ?? null,
    renewalHoursLeft,
    renewalCostMinor,
    renewalAffordable,
    shipMindSealed,
    status,
    statusLabel,
    advisoryNote,
    priorityActionLabel,
    priorityActionCommand,
    priorityRequiresConfirm,
    browseMarketCommand: "+minds",
    refreshHoldingsCommand: "+minds/holdings",
  };
}

export type ContractPortfolioRiskStatus = "active_commitments" | "clear";

export interface ActiveContractPortfolioPlan {
  totalActiveCount: number;
  haulCount: number;
  escortCount: number;
  surveyCount: number;
  retrievalCount: number;
  urgentCount: number;
  status: ContractPortfolioRiskStatus;
  statusLabel: string;
  advisoryNote: string;
  priorityContractLabel: string | null;
  priorityContractCommand: string | null;
  refreshHaulsCommand: string;
  refreshEscortsCommand: string;
  findEscortsCommand: string;
}

export function buildActiveContractPortfolioAdvisor(
  portfolio: ParsedActiveContractsPortfolio | null | undefined,
): ActiveContractPortfolioPlan {
  const contracts = portfolio?.contracts ?? [];
  let haulCount = 0;
  let escortCount = 0;
  let surveyCount = 0;
  let retrievalCount = 0;
  let urgentCount = 0;
  let topContract: ParsedActiveContractCard | null = null;

  for (const c of contracts) {
    if (c.kind === "Haul") haulCount += 1;
    else if (c.kind === "Escort") escortCount += 1;
    else if (c.kind === "Survey") surveyCount += 1;
    else if (c.kind === "Retrieval") retrievalCount += 1;
    if (c.isUrgentOrActive) urgentCount += 1;
    if (!topContract && c.primaryCommand) topContract = c;
    else if (c.isUrgentOrActive && c.primaryCommand && topContract && !topContract.isUrgentOrActive) {
      topContract = c;
    }
  }

  let status: ContractPortfolioRiskStatus = "clear";
  let statusLabel = "No Active Contracts";
  let advisoryNote = "No open haul, escort, survey, or retrieval obligations loaded.";

  if (contracts.length > 0) {
    status = "active_commitments";
    statusLabel = `${contracts.length} Active Contract(s)`;
    advisoryNote = `Tracking ${haulCount} haul · ${escortCount} escort · ${surveyCount} survey · ${retrievalCount} retrieval commitment(s).`;
  }

  return {
    totalActiveCount: contracts.length,
    haulCount,
    escortCount,
    surveyCount,
    retrievalCount,
    urgentCount,
    status,
    statusLabel,
    advisoryNote,
    priorityContractLabel: topContract?.primaryLabel ?? null,
    priorityContractCommand: topContract?.primaryCommand ?? null,
    refreshHaulsCommand: "+haul",
    refreshEscortsCommand: "+escort",
    findEscortsCommand: "+market/jobs escort",
  };
}

// ── Wave PF: Treasury Liquidity & Governance Action Advisor + Wreck Salvage Recovery Logistics Planner ──

export type TreasuryLiquidityStatus =
  | "delinquent_obligation"
  | "approval_waiting"
  | "contract_action"
  | "liquid"
  | "empty";

export interface TreasuryLiquidityAdvisorPlan {
  accountCount: number;
  totalTreasuryBalanceMinor: number;
  activeHoldCount: number;
  totalHeldCapitalMinor: number;
  freeLiquidCapitalMinor: number;
  actionableApprovalCount: number;
  delinquentObligationCount: number;
  openContractCount: number;
  status: TreasuryLiquidityStatus;
  statusLabel: string;
  advisoryNote: string;
  priorityActionLabel: string | null;
  priorityActionCommand: string | null;
  priorityRequiresConfirm: boolean;
  refreshAccountsCommand: string;
  refreshApprovalsCommand: string;
  refreshObligationsCommand: string;
}

export function buildTreasuryLiquidityAdvisor(
  treasuryDesk: ParsedTreasuryGovernanceDesk | null | undefined,
): TreasuryLiquidityAdvisorPlan {
  const accounts = treasuryDesk?.accounts ?? [];
  const holds = treasuryDesk?.holds ?? [];
  const approvals = treasuryDesk?.approvals ?? [];
  const obligations = treasuryDesk?.obligations ?? [];
  const contracts = treasuryDesk?.contracts ?? [];

  let totalTreasuryBalanceMinor = 0;
  for (const acc of accounts) {
    totalTreasuryBalanceMinor += parseBayQuoteCreditsMinor(acc.balanceText);
  }

  let activeHoldCount = 0;
  let totalHeldCapitalMinor = 0;
  for (const h of holds) {
    if (!h.isActive) continue;
    activeHoldCount += 1;
    totalHeldCapitalMinor += parseBayQuoteCreditsMinor(h.amountText);
  }
  const freeLiquidCapitalMinor = Math.max(0, totalTreasuryBalanceMinor - totalHeldCapitalMinor);

  const actionableApprovals = approvals.filter((a) => a.canDecide);
  const delinquentObligations = obligations.filter((o) => o.isDelinquent);
  const openContracts = contracts.filter((c) => !c.isNotice);

  let status: TreasuryLiquidityStatus = accounts.length > 0 ? "liquid" : "empty";
  let statusLabel = accounts.length > 0 ? "Treasury Liquid" : "Load Treasury";
  let advisoryNote =
    accounts.length > 0
      ? `${accounts.length} account(s) holding ${formatMinorCreditsCompact(totalTreasuryBalanceMinor)} (${formatMinorCreditsCompact(freeLiquidCapitalMinor)} unencumbered).`
      : "Refresh accounts, approvals, and obligations to monitor treasury liquidity.";
  let priorityActionLabel: string | null = null;
  let priorityActionCommand: string | null = null;
  let priorityRequiresConfirm = false;

  if (delinquentObligations.length > 0 && delinquentObligations[0]?.reinstateCommand) {
    const ob = delinquentObligations[0]!;
    status = "delinquent_obligation";
    statusLabel = `Delinquent Oblig. (${delinquentObligations.length})`;
    advisoryNote = `Obligation #${ob.id} (${ob.amountText}) is delinquent — reinstate before creditor seizure.`;
    priorityActionLabel = `Reinstate #${ob.id}`;
    priorityActionCommand = ob.reinstateCommand;
    priorityRequiresConfirm = true;
  } else if (actionableApprovals.length > 0 && actionableApprovals[0]?.approveCommand) {
    const ap = actionableApprovals[0]!;
    status = "approval_waiting";
    statusLabel = `Approvals Needed (${actionableApprovals.length})`;
    advisoryNote = `Request #${ap.id} from ${ap.requester} awaits your co-signature (${ap.approvalCount} approval(s) so far).`;
    priorityActionLabel = `Approve #${ap.id}`;
    priorityActionCommand = ap.approveCommand;
    priorityRequiresConfirm = true;
  } else if (openContracts.length > 0) {
    const ct = openContracts[0]!;
    status = "contract_action";
    statusLabel = `Contracts (${openContracts.length})`;
    advisoryNote = `Contract #${ct.id} "${ct.name}" is ${ct.state} — inspect or accept terms.`;
    if (ct.acceptCommand) {
      priorityActionLabel = `Accept #${ct.id}`;
      priorityActionCommand = ct.acceptCommand;
      priorityRequiresConfirm = true;
    } else if (ct.showCommand) {
      priorityActionLabel = `Inspect #${ct.id}`;
      priorityActionCommand = ct.showCommand;
      priorityRequiresConfirm = false;
    }
  }

  return {
    accountCount: accounts.length,
    totalTreasuryBalanceMinor,
    activeHoldCount,
    totalHeldCapitalMinor,
    freeLiquidCapitalMinor,
    actionableApprovalCount: actionableApprovals.length,
    delinquentObligationCount: delinquentObligations.length,
    openContractCount: openContracts.length,
    status,
    statusLabel,
    advisoryNote,
    priorityActionLabel,
    priorityActionCommand,
    priorityRequiresConfirm,
    refreshAccountsCommand: "@account/list",
    refreshApprovalsCommand: "@econ/approvals",
    refreshObligationsCommand: "@obligation/list",
  };
}

export type WreckRecoveryLogisticsStatus =
  | "quarantined"
  | "wrecks_available"
  | "pools_active"
  | "idle";

export interface WreckRecoverySiteSummary {
  wreckId: string;
  siteId: string;
  endpointId: string;
  listLotsCommand: string;
}

export interface WreckRecoveryLogisticsPlan {
  wreckSiteCount: number;
  activePoolCount: number;
  heldReservationCount: number;
  quarantined: boolean;
  quarantineReason: string | null;
  recommendedDestEndpointId: string | null;
  status: WreckRecoveryLogisticsStatus;
  statusLabel: string;
  advisoryNote: string;
  refreshWrecksCommand: string;
  refreshVaultsCommand: string;
  inspectDestPoolCommand: string | null;
  topWreckListLotsCommand: string | null;
  sites: WreckRecoverySiteSummary[];
}

export function buildWreckRecoveryLogisticsAdvisor(
  wreckDesk: ParsedWreckAndLedgerDesk | null | undefined,
  custodyDesk?: ParsedFleetCustodyDesk | null,
  trade?: TradeAnalyzerSnapshotLike | null,
): WreckRecoveryLogisticsPlan {
  const sites: WreckRecoverySiteSummary[] = (wreckDesk?.wreckSites ?? []).map((ws) => ({
    wreckId: ws.wreckId,
    siteId: ws.siteId,
    endpointId: ws.endpointId,
    listLotsCommand: ws.listLotsCommand,
  }));
  const activePoolCount = wreckDesk?.poolRows?.length ?? 0;
  const heldReservationCount = wreckDesk?.reservations?.length ?? 0;
  const quarantineReason = wreckDesk?.quarantineReason ?? null;
  const quarantined = Boolean(quarantineReason);

  let recommendedDestEndpointId: string | null = null;
  if (trade?.locker?.open && trade.locker.vaultId) {
    recommendedDestEndpointId = String(trade.locker.vaultId);
  } else {
    const activeVault = (custodyDesk?.vaults ?? []).find((v) => v.isActive) ?? custodyDesk?.vaults?.[0] ?? null;
    if (activeVault?.id) recommendedDestEndpointId = activeVault.id;
  }

  let status: WreckRecoveryLogisticsStatus = "idle";
  let statusLabel = "No Wrecks Tracked";
  let advisoryNote = "Run @salvage/status to scan nearby wreck endpoints or check vaults for destination stowage.";

  if (quarantined) {
    status = "quarantined";
    statusLabel = "Endpoint Quarantined";
    advisoryNote = `Inventory endpoint is quarantined (${quarantineReason}) — resolve hold before moving pooled lots.`;
  } else if (sites.length > 0) {
    status = "wrecks_available";
    statusLabel = `${sites.length} Wreck Site(s)`;
    advisoryNote = recommendedDestEndpointId
      ? `${sites.length} wreck endpoint(s) accessible — inspect lots and recover into vault #${recommendedDestEndpointId}.`
      : `${sites.length} wreck endpoint(s) accessible — list vaults to choose a recovery destination endpoint.`;
  } else if (activePoolCount > 0 || heldReservationCount > 0) {
    status = "pools_active";
    statusLabel = `${activePoolCount} Pool(s) · ${heldReservationCount} Res`;
    advisoryNote = `Endpoint ledger tracks ${activePoolCount} commodity pool(s) and ${heldReservationCount} reservation(s).`;
  }

  return {
    wreckSiteCount: sites.length,
    activePoolCount,
    heldReservationCount,
    quarantined,
    quarantineReason,
    recommendedDestEndpointId,
    status,
    statusLabel,
    advisoryNote,
    refreshWrecksCommand: "@salvage/status",
    refreshVaultsCommand: "@vault/list",
    inspectDestPoolCommand: recommendedDestEndpointId ? `@inv/show ${recommendedDestEndpointId}` : null,
    topWreckListLotsCommand: sites[0]?.listLotsCommand ?? null,
    sites,
  };
}

// ── Wave PG: Dray <-> Prospector Variant Refit Economics & Carrier Journey Departure Readiness Advisor ──

export interface HullVariantRefitAdvisorPlan {
  hullRef: string;
  currentVariant: CoopDrydockReadiness["currentVariant"];
  allDrydockChecksGreen: boolean;
  passedCheckCount: number;
  totalCheckCount: number;
  failedCheckLabels: string[];
  bestMiningHoldRevenueMinor: number;
  recommendationLabel: string;
  advisoryNote: string;
  canRefitProspector: boolean;
  canRefitStandard: boolean;
  refitProspectorCommand: string | null;
  refitStandardCommand: string | null;
  inspectBayCommand: string;
}

export function buildHullVariantRefitAdvisor(
  drydock: CoopDrydockReadiness | null | undefined,
  miningYield?: MiningYieldAdvisorPlan | null,
  fallbackHullRef = "ship",
): HullVariantRefitAdvisorPlan {
  const hullRef = (fallbackHullRef ?? "").trim() || "ship";
  const currentVariant = drydock?.currentVariant ?? "unknown";
  const checks = drydock?.checks ?? [];
  const failedCheckLabels = checks.filter((c) => !c.ok).map((c) => `${c.label}: ${c.detail}`);
  const passedCheckCount = checks.length - failedCheckLabels.length;
  const allDrydockChecksGreen = Boolean(drydock?.allChecksGreen);

  const bestMiningHoldRevenueMinor = Math.max(0, Math.trunc(miningYield?.bestFullHoldRevenueMinor ?? 0));

  // The refit is permanent, and freight has no price here (`PASSAGE_NOT_KNOWN`), so the card recommends nothing.
  const recommendationLabel = currentVariant === "other" ? "Non-Dray Hull" : "Not Compared";
  const canRefitProspector = Boolean(drydock?.canRefitProspector);
  const canRefitStandard = Boolean(drydock?.canRefitStandard);

  let advisoryNote =
    failedCheckLabels.length > 0
      ? `Drydock blocked (${failedCheckLabels.length} gate(s)): ${failedCheckLabels[0]}.`
      : `All ${checks.length} drydock gates green — ready for permanent Dray / Dray-P re-dressing.`;
  if (currentVariant === "other") {
    advisoryNote = "Co-op drydock re-dressing applies to Dray and Prospector Dray hulls.";
  }

  return {
    hullRef,
    currentVariant,
    allDrydockChecksGreen,
    passedCheckCount,
    totalCheckCount: checks.length,
    failedCheckLabels,
    bestMiningHoldRevenueMinor,
    recommendationLabel,
    advisoryNote,
    canRefitProspector,
    canRefitStandard,
    refitProspectorCommand: canRefitProspector ? "+coop/refit prospector" : null,
    refitStandardCommand: canRefitStandard ? "+coop/refit standard" : null,
    inspectBayCommand: `+bay ${hullRef}`,
  };
}

export type CarrierJourneyReadinessStatus =
  | "anomaly"
  | "planned_unchecked"
  | "en_route"
  | "idle";

export interface CarrierJourneyAdvisorPlan {
  activeJourneyCount: number;
  hasPlannedJourney: boolean;
  hasAnomaly: boolean;
  anomalyText: string | null;
  currentCarrier: string | null;
  routeId: string | null;
  destination: string | null;
  cursorLeg: number;
  totalLegs: number;
  remainingLegs: number;
  remainingTransitSeconds: number;
  status: CarrierJourneyReadinessStatus;
  statusLabel: string;
  advisoryNote: string;
  refreshJourneysCommand: string;
  showTopJourneyCommand: string | null;
  commitDepartCommand: string | null;
}

export function buildCarrierJourneyAdvisor(
  journeyDesk: ParsedJourneyAndMindWorkshopDesk | null | undefined,
): CarrierJourneyAdvisorPlan {
  const journeys = journeyDesk?.journeys ?? [];
  const detail = journeyDesk?.journeyDetail ?? null;

  const hasPlannedJourney = Boolean(detail?.isPlanned);
  const anomalyText = detail?.anomaly?.trim() || null;
  const hasAnomaly = Boolean(anomalyText);
  const currentCarrier = detail?.carrier || journeys[0]?.carrier || null;
  const routeId = detail?.routeId || journeys[0]?.routeId || null;
  const destination = detail?.destination ?? null;
  const cursorLeg = detail?.cursor ?? journeys[0]?.cursor ?? 0;
  const totalLegs = detail?.totalLegs ?? journeys[0]?.totalLegs ?? 0;
  const remainingLegs = Math.max(0, totalLegs - cursorLeg);

  let remainingTransitSeconds = 0;
  if (detail?.legs?.length) {
    for (const leg of detail.legs) {
      if (!leg.completed && leg.secs > 0) remainingTransitSeconds += leg.secs;
    }
  }

  const commitDepartCommand = detail?.commitDepartCommand ?? null;
  const showTopJourneyCommand =
    journeys[0]?.showCommand || (currentCarrier ? `@journey/show ${currentCarrier}` : null);

  let status: CarrierJourneyReadinessStatus = "idle";
  let statusLabel = "No Active Journey";
  let advisoryNote = "Run @journey to check carrier transit schedules or plot a multi-leg departure.";

  if (hasAnomaly) {
    status = "anomaly";
    statusLabel = "Journey Anomaly";
    advisoryNote = `Active journey anomaly reported: ${anomalyText}.`;
  } else if (hasPlannedJourney && commitDepartCommand) {
    // Nothing on the client can clear a departure, so a planned journey is never shown as ready.
    status = "planned_unchecked";
    statusLabel = "Planned — Check Supplies";
    advisoryNote = `Planned route ${routeId || ""} (${remainingLegs} leg(s), ~${Math.round(remainingTransitSeconds / 60)}m real). Fuel and stores are not checked here: run +ship/plan before you commit.`;
  } else if (journeys.length > 0 || (detail && !detail.isPlanned)) {
    status = "en_route";
    statusLabel = `In Transit (${cursorLeg}/${totalLegs})`;
    advisoryNote = `${currentCarrier || "Carrier"} on ${routeId || "route"} — ${remainingLegs} leg(s) remaining (~${Math.round(remainingTransitSeconds / 60)}m).`;
  }

  return {
    activeJourneyCount: journeys.length,
    hasPlannedJourney,
    hasAnomaly,
    anomalyText,
    currentCarrier,
    routeId,
    destination,
    cursorLeg,
    totalLegs,
    remainingLegs,
    remainingTransitSeconds,
    status,
    statusLabel,
    advisoryNote,
    refreshJourneysCommand: "@journey",
    showTopJourneyCommand,
    commitDepartCommand,
  };
}

// ── Wave PH: System-Wide Commodity Spread Matrix & Industrial Supply-Chain Bottleneck Analyzer ──

export type CommoditySpreadRole = "ore" | "refined" | "refit" | "supplies" | "other";

export interface CommoditySpreadMatrixRow {
  goodSlug: string;
  role: CommoditySpreadRole;
  roleLabel: string;
  portCount: number;
  cheapestAskPortId: string | null;
  cheapestAskPortName: string | null;
  cheapestAskMinor: number | null;
  cheapestAskQty: number;
  bestBidPortId: string | null;
  bestBidPortName: string | null;
  bestBidMinor: number | null;
  bestBidQty: number;
  unitSpreadMinor: number;
  spreadPct: number;
  maxHoldUnits: number;
  executableUnits: number;
  estFullHoldProfitMinor: number;
  estExecutableProfitMinor: number;
  plotSourceCommand: string | null;
  plotSellCommand: string | null;
  depthCommand: string;
}

export type CommoditySpreadMatrixStatus = "arbitrage_ready" | "sourcing_only" | "no_bulletins";

export interface CommoditySpreadMatrixPlan {
  rows: CommoditySpreadMatrixRow[];
  totalGoodsScanned: number;
  profitableGoodCount: number;
  bestOpportunity: CommoditySpreadMatrixRow | null;
  cheapestOreSummary: string | null;
  cheapestRefitSummary: string | null;
  status: CommoditySpreadMatrixStatus;
  statusLabel: string;
  advisoryNote: string;
  refreshBulletinCommand: string;
}

function classifyCommoditySpreadRole(slug: string): { role: CommoditySpreadRole; label: string } {
  const s = slug.trim().toLowerCase();
  if (s === "metal_ore" || s === "ice_ore" || s === "carbon_ore" || s === "strategic_ore") {
    return { role: "ore", label: "Ore" };
  }
  if (s === "metals" || s === "volatiles" || s === "carbon_feedstock") {
    return { role: "refined", label: "Refined" };
  }
  if (s === "structural_alloys" || s === "industrial_parts" || s === "instrument_boards") {
    return { role: "refit", label: "Refit/Parts" };
  }
  if (s === "propellant" || s === "provisions") {
    return { role: "supplies", label: "Supplies" };
  }
  return { role: "other", label: "Cargo" };
}

function normalizeSpreadPortKey(rawPortId: string | null | undefined, rawPortName?: string | null): string {
  const raw = (rawPortId || rawPortName || "").trim().toLowerCase();
  const named = venueNamed(raw);
  if (named) return named.id;
  const firstWord = raw.split(/[\s/_-]+/)[0] || "";
  if (CORRIDOR_VENUE_WORD_SET.has(firstWord)) return firstWord;
  return raw;
}

/** One port's price for a good, and the units that trade at it. */
interface SpreadSide extends PricedUnits {
  portId: string | null;
  portName: string | null;
}

export function buildCommoditySpreadMatrixAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): CommoditySpreadMatrixPlan {
  const byGood = trade?.marketBulletins?.byGood;
  const cargoMaxKg =
    trade?.stowage?.cargoMaxKg && trade.stowage.cargoMaxKg > 0 ? trade.stowage.cargoMaxKg : UNITS.dray.cargo_kg;
  const cargoMaxL =
    trade?.stowage?.cargoMaxL && trade.stowage.cargoMaxL > 0 ? trade.stowage.cargoMaxL : UNITS.dray.cargo_l;

  const rows: CommoditySpreadMatrixRow[] = [];
  if (byGood) {
    for (const [rawGood, quotes] of Object.entries(byGood)) {
      if (!quotes || quotes.length === 0) continue;
      const slug = rawGood.trim().toLowerCase().replace(/^tacsim:/, "");
      if (!slug) continue;

      const unitVolL = GOOD_PACKED_VOLUME_L_PER_TONNE[slug] ?? 1000;
      const byMass = Math.max(1, Math.floor(cargoMaxKg / 1000));
      const byVol = Math.max(1, Math.floor(cargoMaxL / Math.max(1, unitVolL)));
      const maxHoldUnits = Math.max(1, Math.min(byMass, byVol));

      const sides = (minorOf: "bestAskMinor" | "bestBidMinor", qtyOf: "askQty" | "bidQty"): SpreadSide[] =>
        quotes
          .map((q) => {
            const portId = normalizeSpreadPortKey(q.portId, q.portName) || null;
            const portName = (q.portName || q.portId || "").trim() || portId;
            return { portId, portName, unitMinor: q[minorOf] ?? 0, qty: Math.trunc(q[qtyOf]) };
          })
          .filter((side) => side.unitMinor > 0 && side.qty > 0);
      const asks = sides("bestAskMinor", "askQty").sort((a, b) => a.unitMinor - b.unitMinor);
      const bids = sides("bestBidMinor", "bidQty").sort((a, b) => b.unitMinor - a.unitMinor);

      // With no profit to make, the cheapest ask stands beside the highest bid of another port.
      let ask = asks[0];
      let bid = bids.find((b) => b.portId !== ask?.portId) ?? bids[0];
      let estExecutableProfitMinor = 0;
      // Else by what the load earns: one good price for a unit or two never hides the port for the rest.
      for (const from of asks) {
        for (const to of bids) {
          if (!from.portId || !to.portId || from.portId === to.portId) continue;
          const earnedMinor = (to.unitMinor - from.unitMinor) * Math.min(maxHoldUnits, from.qty, to.qty);
          if (earnedMinor <= estExecutableProfitMinor) continue;
          estExecutableProfitMinor = earnedMinor;
          ask = from;
          bid = to;
        }
      }
      const unitSpreadMinor =
        ask?.portId && bid?.portId && ask.portId !== bid.portId ? bid.unitMinor - ask.unitMinor : 0;
      const spreadPct = ask && unitSpreadMinor > 0 ? Math.round((unitSpreadMinor * 100) / ask.unitMinor) : 0;
      const executableUnits = Math.min(maxHoldUnits, ask?.qty ?? maxHoldUnits, bid?.qty ?? maxHoldUnits);

      const { role, label: roleLabel } = classifyCommoditySpreadRole(slug);
      rows.push({
        goodSlug: slug,
        role,
        roleLabel,
        portCount: quotes.length,
        cheapestAskPortId: ask?.portId ?? null,
        cheapestAskPortName: ask?.portName ?? null,
        cheapestAskMinor: ask?.unitMinor ?? null,
        cheapestAskQty: ask?.qty ?? 0,
        bestBidPortId: bid?.portId ?? null,
        bestBidPortName: bid?.portName ?? null,
        bestBidMinor: bid?.unitMinor ?? null,
        bestBidQty: bid?.qty ?? 0,
        unitSpreadMinor,
        spreadPct,
        maxHoldUnits,
        executableUnits,
        estFullHoldProfitMinor: Math.max(0, unitSpreadMinor) * maxHoldUnits,
        estExecutableProfitMinor,
        plotSourceCommand: planTo(trade, ask?.portId) || null,
        plotSellCommand: planTo(trade, bid?.portId) || null,
        depthCommand: `+market/depth tacsim:${slug}`,
      });
    }
  }

  rows.sort((a, b) => {
    if (b.estExecutableProfitMinor !== a.estExecutableProfitMinor) {
      return b.estExecutableProfitMinor - a.estExecutableProfitMinor;
    }
    if (b.unitSpreadMinor !== a.unitSpreadMinor) {
      return b.unitSpreadMinor - a.unitSpreadMinor;
    }
    return a.goodSlug.localeCompare(b.goodSlug);
  });

  const profitableGoodCount = rows.filter((r) => r.unitSpreadMinor > 0).length;
  const bestOpportunity = rows.find((r) => r.unitSpreadMinor > 0) ?? null;

  const cheapestOre = rows
    .filter((r) => r.role === "ore" && r.cheapestAskMinor !== null)
    .sort((a, b) => (a.cheapestAskMinor ?? 0) - (b.cheapestAskMinor ?? 0))[0];
  const cheapestOreSummary = cheapestOre
    ? `${cheapestOre.goodSlug} @ ${cheapestOre.cheapestAskPortName || cheapestOre.cheapestAskPortId} (${formatMinorCreditsCompact(cheapestOre.cheapestAskMinor!)})`
    : null;

  const cheapestRefit = rows
    .filter((r) => r.role === "refit" && r.cheapestAskMinor !== null)
    .sort((a, b) => (a.cheapestAskMinor ?? 0) - (b.cheapestAskMinor ?? 0))[0];
  const cheapestRefitSummary = cheapestRefit
    ? `${cheapestRefit.goodSlug} @ ${cheapestRefit.cheapestAskPortName || cheapestRefit.cheapestAskPortId} (${formatMinorCreditsCompact(cheapestRefit.cheapestAskMinor!)})`
    : null;

  let status: CommoditySpreadMatrixStatus = "no_bulletins";
  let statusLabel = "No Bulletins";
  let advisoryNote = "Dock or refresh exchange bulletins (+market/list) to compare system-wide spreads and sourcing ports.";

  if (bestOpportunity) {
    status = "arbitrage_ready";
    statusLabel = `${profitableGoodCount} Spread(s) Live`;
    advisoryNote = `Top spread: ${bestOpportunity.goodSlug} (${bestOpportunity.cheapestAskPortName} -> ${bestOpportunity.bestBidPortName}, +${formatMinorCreditsCompact(bestOpportunity.unitSpreadMinor)}/t, +${bestOpportunity.spreadPct}%, ~${formatMinorCreditsCompact(bestOpportunity.estExecutableProfitMinor)} executable).`;
  } else if (rows.length > 0) {
    status = "sourcing_only";
    statusLabel = `${rows.length} Good(s) Indexed`;
    advisoryNote = "No positive cross-port arbitrage spreads found — use cheapest source rows to stage ore and refit parts.";
  }

  return {
    rows,
    totalGoodsScanned: rows.length,
    profitableGoodCount,
    bestOpportunity,
    cheapestOreSummary,
    cheapestRefitSummary,
    status,
    statusLabel,
    advisoryNote,
    refreshBulletinCommand: "+market/list",
  };
}

export type SupplyChainCoverageStatus =
  | "covered_hold"
  | "stage_from_locker"
  | "buy_local"
  | "source_remote"
  | "mine_or_craft";

export interface SupplyChainMaterialRow {
  goodSlug: string;
  requiredQty: number;
  holdQty: number;
  lockerQty: number;
  onHandTotalQty: number;
  shortfallQty: number;
  sources: string[];
  /** What the asks here have of the shortfall, and what that costs. */
  localFillQty: number;
  estLocalFillCostMinor: number | null;
  coverageStatus: SupplyChainCoverageStatus;
  coverageLabel: string;
  actionLabel: string | null;
  actionCommand: string | null;
}

export type SupplyChainBottleneckStatus =
  | "all_covered"
  | "stage_locker"
  | "procurement_needed"
  | "cash_shortfall"
  | "no_demand";

export interface SupplyChainBottleneckPlan {
  materials: SupplyChainMaterialRow[];
  totalMaterialsCount: number;
  coveredCount: number;
  needsLockerStageCount: number;
  shortfallMaterialCount: number;
  totalLocalProcurementMinor: number;
  cashMinor: number;
  cashGapMinor: number;
  readinessPct: number;
  status: SupplyChainBottleneckStatus;
  statusLabel: string;
  advisoryNote: string;
  topActionLabel: string | null;
  topActionCommand: string | null;
}

export function buildSupplyChainBottleneckAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  industryBoard: ParsedIndustryBoard | null | undefined,
  bayReport?: ParsedBayReport | null,
): SupplyChainBottleneckPlan {
  const demandMap = new Map<string, { requiredQty: number; sources: string[] }>();
  const addDemand = (rawSlug: string, qty: number, source: string) => {
    const slug = (rawSlug || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const cleanQty = Math.trunc(qty);
    if (!slug || !Number.isFinite(cleanQty) || cleanQty <= 0) return;
    const prev = demandMap.get(slug);
    if (prev) {
      prev.requiredQty += cleanQty;
      if (!prev.sources.includes(source)) prev.sources.push(source);
    } else {
      demandMap.set(slug, { requiredQty: cleanQty, sources: [source] });
    }
  };

  // An order that waits for the quoted goods has their bill already (53a B-255).
  const quoted = industryBoard?.latestQuote;
  const ordered = industryBoard?.orders?.some(
    (ord) => ord.phase === "needs_bill" && ord.recipe === quoted?.recipe && ord.facility === quoted?.facility,
  );
  if (industryBoard?.latestQuote?.billItems?.length && !ordered) {
    const qLabel = `${industryBoard.latestQuote.facility === "yard" ? "Yard" : "Works"} quote: ${industryBoard.latestQuote.recipe}`;
    for (const item of industryBoard.latestQuote.billItems) {
      addDemand(item.goodSlug, item.requiredQty, qLabel);
    }
  }
  if (industryBoard?.orders?.length) {
    for (const ord of industryBoard.orders) {
      if (ord.phase === "needs_bill" && ord.shortfalls.length > 0) {
        const oLabel = `Order #${ord.orderId} (${ord.recipe})`;
        for (const sf of ord.shortfalls) {
          addDemand(sf.goodSlug, sf.requiredQty, oLabel);
        }
      }
    }
  }
  if (bayReport?.hasReport && bayReport.hasDamage) {
    if (bayReport.baleAlloysKg === null || bayReport.baleAlloysKg <= 0) {
      addDemand("structural_alloys", 1, "Bay repair spares");
    }
    if (bayReport.baleFittingsKg === null || bayReport.baleFittingsKg <= 0) {
      addDemand("industrial_parts", 1, "Bay fitting spares");
    }
  }

  const holdMap = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const slug = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (!slug || c.qty <= 0) continue;
    holdMap.set(slug, (holdMap.get(slug) ?? 0) + Math.trunc(c.qty));
  }
  const lockerMap = new Map<string, number>();
  for (const c of trade?.locker?.items ?? []) {
    const slug = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (!slug || c.qty <= 0) continue;
    lockerMap.set(slug, (lockerMap.get(slug) ?? 0) + Math.trunc(c.qty));
  }

  const cashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));

  const materials: SupplyChainMaterialRow[] = [];
  let coveredCount = 0;
  let needsLockerStageCount = 0;
  let shortfallMaterialCount = 0;
  let totalLocalProcurementMinor = 0;

  for (const [slug, req] of demandMap.entries()) {
    const holdQty = holdMap.get(slug) ?? 0;
    const lockerQty = lockerMap.get(slug) ?? 0;
    const onHandTotalQty = holdQty + lockerQty;
    const shortfallQty = Math.max(0, req.requiredQty - onHandTotalQty);

    const localAsks = asksHere(trade, slug);
    const { filledQty: localFillQty, totalMinor: localFillMinor } = priceFromBook(localAsks, shortfallQty);
    const estLocalFillCostMinor = localFillQty > 0 ? localFillMinor : null;
    // The rest comes from the cheapest other port that has it all, else from the cheapest.
    const others = otherPortsSelling(trade, slug).filter((q) => CORRIDOR_VENUE_WORD_SET.has(q.portId));
    const source = others.find((q) => q.qty >= shortfallQty - localFillQty) ?? others[0] ?? null;

    let coverageStatus: SupplyChainCoverageStatus;
    let coverageLabel: string;
    let actionLabel: string | null = null;
    let actionCommand: string | null = null;

    const isRawOre =
      slug === "metal_ore" || slug === "ice_ore" || slug === "carbon_ore" || slug === "strategic_ore";

    if (holdQty >= req.requiredQty) {
      coverageStatus = "covered_hold";
      coverageLabel = "In Hold";
      coveredCount += 1;
    } else if (onHandTotalQty >= req.requiredQty) {
      coverageStatus = "stage_from_locker";
      coverageLabel = "Stage from Locker";
      needsLockerStageCount += 1;
      const move = lockerToHoldMove(trade, slug, req.requiredQty - holdQty);
      if (move) {
        actionLabel = `Load ${move.qty}t`;
        actionCommand = move.command;
      } else {
        actionLabel = "Check Locker";
        actionCommand = "+locker";
      }
    } else if (localFillQty >= shortfallQty || (localFillQty > 0 && !trade?.venueId)) {
      coverageStatus = "buy_local";
      // Aboard, the bulletin counts only the units at its best price, so more can be on sale (53a B-041).
      coverageLabel =
        localFillQty >= shortfallQty ? `Buy ${shortfallQty}t Local` : `${localFillQty}t at Bulletin Price, Rest Not Read`;
      shortfallMaterialCount += 1;
      totalLocalProcurementMinor += localFillMinor;
      // One order takes one seller. The first is for the cheapest listing, so that the cost above holds.
      const firstQty = Math.min(shortfallQty, localAsks[0]!.qty);
      actionLabel = `Quote ${firstQty}t`;
      actionCommand = trade?.venueId ? `+market/buy ${slug} ${firstQty}` : null;
    } else if (source) {
      coverageStatus = "source_remote";
      coverageLabel = `${localFillQty > 0 ? `${localFillQty}t Local, Rest` : "Source"} @ ${source.portName}`;
      shortfallMaterialCount += 1;
      totalLocalProcurementMinor += localFillMinor;
      actionLabel = `Plan -> ${source.portName}`;
      actionCommand = planTo(trade, source.portId) || null;
    } else {
      coverageStatus = "mine_or_craft";
      coverageLabel = `${localFillQty > 0 ? `${localFillQty}t Local, ` : ""}${isRawOre ? "Mine Ore" : "Check Depth"}`;
      shortfallMaterialCount += 1;
      totalLocalProcurementMinor += localFillMinor;
      actionLabel = "Market Depth";
      actionCommand = `+market/depth tacsim:${slug}`;
    }

    materials.push({
      goodSlug: slug,
      requiredQty: req.requiredQty,
      holdQty,
      lockerQty,
      onHandTotalQty,
      shortfallQty,
      sources: req.sources,
      localFillQty,
      estLocalFillCostMinor,
      coverageStatus,
      coverageLabel,
      actionLabel,
      actionCommand,
    });
  }

  // Sort unresolved shortfalls first, then locker staging, then covered
  const statusRank: Record<SupplyChainCoverageStatus, number> = {
    mine_or_craft: 0,
    source_remote: 1,
    buy_local: 2,
    stage_from_locker: 3,
    covered_hold: 4,
  };
  materials.sort((a, b) => {
    const r = statusRank[a.coverageStatus] - statusRank[b.coverageStatus];
    if (r !== 0) return r;
    if (b.shortfallQty !== a.shortfallQty) return b.shortfallQty - a.shortfallQty;
    return a.goodSlug.localeCompare(b.goodSlug);
  });

  const totalMaterialsCount = materials.length;
  const cashGapMinor = Math.max(0, totalLocalProcurementMinor - cashMinor);
  const readinessPct =
    totalMaterialsCount > 0
      ? Math.round(((coveredCount + needsLockerStageCount * 0.6) * 100) / totalMaterialsCount)
      : 100;

  const topActionRow = materials.find((m) => m.actionCommand !== null) ?? null;

  let status: SupplyChainBottleneckStatus = "no_demand";
  let statusLabel = "No Active BOM";
  let advisoryNote = "Quote a +works / +yard recipe or inspect +bay damage to audit material coverage across hold, locker, and exchange.";

  if (totalMaterialsCount > 0) {
    if (shortfallMaterialCount === 0 && needsLockerStageCount === 0) {
      status = "all_covered";
      statusLabel = "100% In Hold";
      advisoryNote = `All ${totalMaterialsCount} demanded material(s) are loaded in your ship hold and ready for delivery.`;
    } else if (shortfallMaterialCount === 0 && needsLockerStageCount > 0) {
      status = "stage_locker";
      statusLabel = `Stage ${needsLockerStageCount} From Locker`;
      advisoryNote = `${needsLockerStageCount} material(s) are covered in your port locker — transfer them into hold before submitting.`;
    } else if (cashGapMinor > 0) {
      status = "cash_shortfall";
      statusLabel = `Short ${formatMinorCreditsCompact(cashGapMinor)}`;
      advisoryNote = `${shortfallMaterialCount} material(s) short (~${formatMinorCreditsCompact(totalLocalProcurementMinor)} local buy), exceeding liquid cash by ${formatMinorCreditsCompact(cashGapMinor)}.`;
    } else {
      status = "procurement_needed";
      statusLabel = `${shortfallMaterialCount} Shortfall(s)`;
      advisoryNote = `${shortfallMaterialCount} material(s) short across hold + locker${totalLocalProcurementMinor > 0 ? ` (~${formatMinorCreditsCompact(totalLocalProcurementMinor)} to buy what is priced here)` : ""}.`;
    }
  }

  return {
    materials,
    totalMaterialsCount,
    coveredCount,
    needsLockerStageCount,
    shortfallMaterialCount,
    totalLocalProcurementMinor,
    cashMinor,
    cashGapMinor,
    readinessPct,
    status,
    statusLabel,
    advisoryNote,
    topActionLabel: topActionRow?.actionLabel ?? null,
    topActionCommand: topActionRow?.actionCommand ?? null,
  };
}

// ── Wave PI: Mining Claim Work-Floor & Renewal Cash-Reserve Planner + Multi-Leg Loop Autopilot Sequencer ──

/** The Registry's fee for a term of a claim, and for the stake, and what a term must mine to be renewed. */
export const CLAIM_TERM_FEE_MINOR = CONSTANTS.claim_term_minor;
export const CLAIM_STAKE_FEE_MINOR = CONSTANTS.claim_stake_minor;
export const CLAIM_STANDARD_FLOOR_T = CONSTANTS.claim_floor_t;
export const CLAIM_REGISTRAR_PAPER_FLOOR_T = CONSTANTS.claim_paper_floor_t;
export const PROSPECTOR_STANDARD_TRIP_T = tonnes(PROSPECTOR_HOPPER_MAX_KG);

export type ClaimWorkFloorRowStatus = "ready_to_renew" | "needs_work";

export interface ClaimWorkFloorRow {
  site: string;
  block: string;
  untilText: string;
  workedT: number;
  floorT: number;
  workedPct: number;
  remainingTonnes: number;
  estProspectorTrips: number;
  isPaperedFloor: boolean;
  canRenew: boolean;
  renewalFeeMinor: number;
  status: ClaimWorkFloorRowStatus;
  plotCommand: string;
  renewPreviewCommand: string;
  renewCommitCommand: string;
}

export type ClaimWorkFloorReserveStatus =
  | "no_claims"
  | "renew_ready"
  | "reserve_shortfall"
  | "work_floor_needed";

export interface ClaimWorkFloorReservePlan {
  claims: ClaimWorkFloorRow[];
  claimsCount: number;
  claimsCap: number;
  openClaimSlots: number;
  readyToRenewCount: number;
  needsWorkCount: number;
  totalRemainingTonnes: number;
  totalProspectorTripsRemaining: number;
  totalRenewalReserveMinor: number;
  readyNowFeeMinor: number;
  cashMinor: number;
  reserveCashGapMinor: number;
  contestableRegistryCount: number;
  topContestableCommand: string | null;
  status: ClaimWorkFloorReserveStatus;
  statusLabel: string;
  advisoryNote: string;
  refreshClaimsCommand: string;
  topActionLabel: string | null;
  topActionCommand: string | null;
  topRenewCommitCommand: string | null;
}

export function buildClaimWorkFloorReserveAdvisor(
  claimsPortfolio: ParsedClaimsPortfolio | null | undefined,
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): ClaimWorkFloorReservePlan {
  const cashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const claimsCap = claimsPortfolio && claimsPortfolio.claimsCap > 0 ? claimsPortfolio.claimsCap : 2;
  const rows: ClaimWorkFloorRow[] = [];

  for (const c of claimsPortfolio?.claims ?? []) {
    const floorT = c.floorT > 0 ? c.floorT : CLAIM_STANDARD_FLOOR_T;
    const workedT = Math.max(0, c.workedT);
    const remainingTonnes = Math.max(0, floorT - workedT);
    const estProspectorTrips = Math.ceil(remainingTonnes / PROSPECTOR_STANDARD_TRIP_T);
    const canRenew = c.canRenew || workedT >= floorT;
    const baseRenew = (c.renewCommand || "").trim().replace(/\s+go$/i, "");
    rows.push({
      site: c.site,
      block: c.block,
      untilText: c.untilText,
      workedT,
      floorT,
      workedPct: Math.min(100, Math.round((workedT * 100) / Math.max(1, floorT))),
      remainingTonnes,
      estProspectorTrips,
      isPaperedFloor: floorT >= CLAIM_REGISTRAR_PAPER_FLOOR_T,
      canRenew,
      renewalFeeMinor: CLAIM_TERM_FEE_MINOR,
      status: canRenew ? "ready_to_renew" : "needs_work",
      plotCommand: planTo(trade, resolveGroundSiteVenueKey(c.site)),
      renewPreviewCommand: baseRenew,
      renewCommitCommand: baseRenew ? `${baseRenew} go` : "",
    });
  }

  // Prioritize claims ready to renew first, then claims closest to hitting their work floor
  rows.sort((a, b) => {
    if (a.canRenew !== b.canRenew) return a.canRenew ? -1 : 1;
    if (a.remainingTonnes !== b.remainingTonnes) return a.remainingTonnes - b.remainingTonnes;
    return `${a.site}:${a.block}`.localeCompare(`${b.site}:${b.block}`);
  });

  const claimsCount = rows.length;
  const openClaimSlots = Math.max(0, claimsCap - claimsCount);
  const readyToRenewCount = rows.filter((r) => r.canRenew).length;
  const needsWorkCount = claimsCount - readyToRenewCount;
  const totalRemainingTonnes = rows.reduce((sum, r) => sum + r.remainingTonnes, 0);
  const totalProspectorTripsRemaining = rows.reduce((sum, r) => sum + r.estProspectorTrips, 0);
  const totalRenewalReserveMinor = claimsCount * CLAIM_TERM_FEE_MINOR;
  const readyNowFeeMinor = readyToRenewCount * CLAIM_TERM_FEE_MINOR;
  const reserveCashGapMinor = Math.max(0, totalRenewalReserveMinor - cashMinor);

  const contestables = (claimsPortfolio?.registryBlocks ?? []).filter(
    (b) => b.contestable && Boolean(b.contestCommand),
  );
  const contestableRegistryCount = contestables.length;
  const topContestableCommand = contestables[0]?.contestCommand ?? null;

  let status: ClaimWorkFloorReserveStatus = "no_claims";
  let statusLabel = "No Active Claims";
  let advisoryNote = `You hold 0/${claimsCap} claims (${formatMinorCreditsCompact(CLAIM_STAKE_FEE_MINOR)} stake + ${formatMinorCreditsCompact(CLAIM_TERM_FEE_MINOR)} term). Run +claim/list or prospect a ground site.`;
  let topActionLabel: string | null = null;
  let topActionCommand: string | null = null;
  let topRenewCommitCommand: string | null = null;

  if (claimsCount > 0) {
    const firstReady = rows.find((r) => r.canRenew) ?? null;
    const firstWork = rows.find((r) => !r.canRenew) ?? null;

    if (firstReady && cashMinor >= CLAIM_TERM_FEE_MINOR) {
      status = "renew_ready";
      statusLabel = `${readyToRenewCount} Ready to Renew`;
      advisoryNote = `${firstReady.site} block ${firstReady.block} met its ${firstReady.floorT}t work floor — renew for ${formatMinorCreditsCompact(CLAIM_TERM_FEE_MINOR)} (reserve ${formatMinorCreditsCompact(totalRenewalReserveMinor)} for ${claimsCount} claim(s)).`;
      topActionLabel = `Preview Renew ${firstReady.block}`;
      topActionCommand = firstReady.renewPreviewCommand;
      topRenewCommitCommand = firstReady.renewCommitCommand;
    } else if (reserveCashGapMinor > 0) {
      status = "reserve_shortfall";
      statusLabel = `Short ${formatMinorCreditsCompact(reserveCashGapMinor)}`;
      advisoryNote = `Need ${formatMinorCreditsCompact(totalRenewalReserveMinor)} reserve across ${claimsCount} claim(s) (short ${formatMinorCreditsCompact(reserveCashGapMinor)})${totalRemainingTonnes > 0 ? ` and ${totalRemainingTonnes}t (~${totalProspectorTripsRemaining} rig trips)` : ""}.`;
      if (firstReady) {
        topActionLabel = `Preview Renew ${firstReady.block}`;
        topActionCommand = firstReady.renewPreviewCommand;
      } else if (firstWork?.plotCommand) {
        topActionLabel = `Plot ${firstWork.site}`;
        topActionCommand = firstWork.plotCommand;
      }
    } else {
      status = "work_floor_needed";
      statusLabel = `${totalRemainingTonnes}t Left (~${totalProspectorTripsRemaining} trips)`;
      advisoryNote = `${needsWorkCount} claim(s) need ${totalRemainingTonnes}t mined (~${totalProspectorTripsRemaining} Prospector trips at ${PROSPECTOR_STANDARD_TRIP_T}t) to qualify for renewal; cash covers ${formatMinorCreditsCompact(totalRenewalReserveMinor)} reserve.`;
      if (firstWork?.plotCommand) {
        topActionLabel = `Plot ${firstWork.site}`;
        topActionCommand = firstWork.plotCommand;
      }
    }
  } else if (topContestableCommand) {
    advisoryNote = `${contestableRegistryCount} contestable block(s) spotted on registry — preview contest priority before staking.`;
    topActionLabel = "Preview Contest";
    topActionCommand = topContestableCommand;
  }

  return {
    claims: rows,
    claimsCount,
    claimsCap,
    openClaimSlots,
    readyToRenewCount,
    needsWorkCount,
    totalRemainingTonnes,
    totalProspectorTripsRemaining,
    totalRenewalReserveMinor,
    readyNowFeeMinor,
    cashMinor,
    reserveCashGapMinor,
    contestableRegistryCount,
    topContestableCommand,
    status,
    statusLabel,
    advisoryNote,
    refreshClaimsCommand: "+claim/list",
    topActionLabel,
    topActionCommand,
    topRenewCommitCommand,
  };
}

export type LoopAutopilotSourceKind = "triangle" | "round_trip" | "none";
export type LoopAutopilotStatus =
  | "ready_to_queue"
  | "plan_held"
  | "queue_slots_short"
  | "capital_shortfall"
  | "no_loop";

export interface LoopAutopilotSequencePlan {
  sourceKind: LoopAutopilotSourceKind;
  routeLabel: string;
  /** What the cargo earns, before the passage. */
  grossProfitMinor: number;
  leg1CapitalNeededMinor: number;
  cashMinor: number;
  capitalGapMinor: number;
  commands: string[];
  orderCount: number;
  remainingQueueSlots: number;
  slotsShortfall: number;
  planHeld: boolean;
  canQueueAll: boolean;
  status: LoopAutopilotStatus;
  statusLabel: string;
  advisoryNote: string;
  refreshOrdersCommand: string;
  resumePlanCommand: string | null;
  firstOrderCommand: string | null;
}

function appendAutopilotLegCommands(
  out: string[],
  leg: RoundTripCircuitLeg | null | undefined,
  destPortId: string,
  includeConsumableFill: boolean,
): void {
  const dest = (destPortId || "").trim().toLowerCase();
  if (!dest) return;
  if (
    leg &&
    leg.recommendedQty > 0 &&
    leg.goodId &&
    isStandingOrderEligibleGood(leg.goodId)
  ) {
    const cmds = buildArbitrageLoopCommands({
      goodSlug: leg.goodId,
      quantity: leg.recommendedQty,
      askUnitPriceMinor: leg.buyUnitMinor,
      destPortId: dest,
      remoteUnitBidMinor: leg.sellUnitMinor,
      includeConsumableFill,
    });
    if (cmds.length > 0) {
      out.push(...cmds);
      return;
    }
  }
  if (includeConsumableFill) {
    out.push("+ship/order buy propellant fill short=partial");
    out.push("+ship/order buy provisions fill short=partial");
  }
  const dep = formatSailingOrderLegCommand({ action: "depart", destPortId: dest });
  if (dep) out.push(dep);
}

export function buildLoopAutopilotSequencer(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  sailingPlan: ParsedSailingPlan | null | undefined,
  circuits: readonly RoundTripCircuitRow[] | null | undefined,
  triangles: readonly TriangleTradeLoopRow[] | null | undefined,
  includeConsumableFill = true,
): LoopAutopilotSequencePlan {
  const cashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const remainingQueueSlots = sailingPlan ? Math.max(0, sailingPlan.remainingSlots) : 16;
  const planHeld = sailingPlan?.planState === "held";

  const topTri = triangles?.[0] ?? null;
  const topCir = circuits?.[0] ?? null;

  let sourceKind: LoopAutopilotSourceKind = "none";
  let routeLabel = "";
  let grossProfitMinor = 0;
  let leg1CapitalNeededMinor = 0;
  const commands: string[] = [];

  const chooseTriangle =
    topTri !== null &&
    (topCir === null || topTri.grossLoopProfitMinor >= topCir.grossLoopProfitMinor);

  if (chooseTriangle && topTri) {
    sourceKind = "triangle";
    routeLabel = topTri.routeLabel;
    grossProfitMinor = topTri.grossLoopProfitMinor;
    leg1CapitalNeededMinor =
      topTri.leg1 && topTri.leg1.recommendedQty > 0
        ? topTri.leg1.buyUnitMinor * topTri.leg1.recommendedQty
        : 0;
    appendAutopilotLegCommands(commands, topTri.leg1, topTri.portBId, includeConsumableFill);
    appendAutopilotLegCommands(commands, topTri.leg2, topTri.portCId, false);
    appendAutopilotLegCommands(commands, topTri.leg3, topTri.originPortId, false);
  } else if (topCir) {
    sourceKind = "round_trip";
    routeLabel = `${topCir.originPortName} -> ${topCir.destPortName} -> ${topCir.originPortName}`;
    grossProfitMinor = topCir.grossLoopProfitMinor;
    leg1CapitalNeededMinor =
      topCir.outbound && topCir.outbound.recommendedQty > 0
        ? topCir.outbound.buyUnitMinor * topCir.outbound.recommendedQty
        : 0;
    appendAutopilotLegCommands(commands, topCir.outbound, topCir.destPortId, includeConsumableFill);
    appendAutopilotLegCommands(commands, topCir.backhaul, topCir.originPortId, false);
  }

  const orderCount = commands.length;
  const slotsShortfall = Math.max(0, orderCount - remainingQueueSlots);
  const capitalGapMinor = Math.max(0, leg1CapitalNeededMinor - cashMinor);
  const canQueueAll = orderCount > 0 && !planHeld && slotsShortfall === 0 && capitalGapMinor === 0;

  let status: LoopAutopilotStatus = "no_loop";
  let statusLabel = "No Profitable Loop";
  let advisoryNote = "Refresh exchange bulletins (+market/list) to compile an automated multi-leg +ship/order loop.";

  if (orderCount > 0) {
    if (planHeld) {
      status = "plan_held";
      statusLabel = "Plan Held";
      advisoryNote = `Sailing plan is held${sailingPlan?.holdReason ? ` (${sailingPlan.holdReason})` : ""} — resolve or +ship/order resume before queueing ${orderCount} orders for ${routeLabel}.`;
    } else if (slotsShortfall > 0) {
      status = "queue_slots_short";
      statusLabel = `Need ${slotsShortfall} More Slot(s)`;
      advisoryNote = `${routeLabel} requires ${orderCount} sailing orders, but only ${remainingQueueSlots}/${MAX_SAILING_PLAN_ORDERS} slots are free.`;
    } else if (capitalGapMinor > 0) {
      status = "capital_shortfall";
      statusLabel = `Short ${formatMinorCreditsCompact(capitalGapMinor)}`;
      advisoryNote = `Leg 1 cargo purchase needs ${formatMinorCreditsCompact(leg1CapitalNeededMinor)} (short ${formatMinorCreditsCompact(capitalGapMinor)}) before launching ${routeLabel}.`;
    } else {
      status = "ready_to_queue";
      statusLabel = `Ready (${orderCount} orders)`;
      advisoryNote = `Compiled ${orderCount} protected +ship/order step(s) for ${routeLabel} (cargo +${formatMinorCreditsCompact(grossProfitMinor)}). ${PASSAGE_NOT_KNOWN}`;
    }
  }

  return {
    sourceKind,
    routeLabel,
    grossProfitMinor,
    leg1CapitalNeededMinor,
    cashMinor,
    capitalGapMinor,
    commands,
    orderCount,
    remainingQueueSlots,
    slotsShortfall,
    planHeld,
    canQueueAll,
    status,
    statusLabel,
    advisoryNote,
    refreshOrdersCommand: "+ship/orders",
    resumePlanCommand: planHeld ? "+ship/order resume" : null,
    firstOrderCommand: commands[0] ?? null,
  };
}

// ── Wave PJ: Portfolio Net Worth & Working Capital Ledger + Bay Repair & Refit Cashflow Sequencer ──

export type NetWorthAllocationStatus =
  | "distressed"
  | "capital_trapped"
  | "cash_heavy"
  | "balanced"
  | "empty";

export interface NetWorthAllocationPlan {
  liquidCashMinor: number;
  holdCargoMinor: number;
  lockerCargoMinor: number;
  personalBookMinor: number;
  treasuryFreeMinor: number;
  grossAssetsMinor: number;
  liabilitiesMinor: number;
  coopBuyoutLiabilityMinor: number;
  netWorthMinor: number;
  idleCapitalMinor: number;
  liquidityPct: number;
  idleCapitalPct: number;
  debtToAssetsPct: number;
  status: NetWorthAllocationStatus;
  statusLabel: string;
  advisoryNote: string;
  checkDebtsCommand: string;
  checkLockerCommand: string;
  checkMineCommand: string;
  checkAccountsCommand: string;
}

export function buildNetWorthAllocationAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  cargoLiquidation?: CargoLiquidationPlan | null,
  lockerEcon?: LockerEconomicsAdvisor | null,
  personalBook?: PersonalOrderBookAdvisorPlan | null,
  debtSolvency?: DebtSolvencyPlan | null,
  treasuryLiq?: TreasuryLiquidityAdvisorPlan | null,
  coopBuyout?: CoopBuyoutForecast | null,
): NetWorthAllocationPlan {
  const liquidCashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const lockerCargoMinor = Math.max(0, Math.trunc(lockerEcon?.totalLockerValueMinor ?? 0));
  const holdCargoMinor = valueShareMinor(cargoLiquidation, "holdQty");
  const personalBookMinor = Math.max(
    0,
    Math.trunc(
      (personalBook?.totalAskInventoryMinor ?? 0) + (personalBook?.totalEscrowedBidMinor ?? 0),
    ),
  );
  const treasuryFreeMinor = Math.max(0, Math.trunc(treasuryLiq?.freeLiquidCapitalMinor ?? 0));
  const grossAssetsMinor =
    liquidCashMinor + holdCargoMinor + lockerCargoMinor + personalBookMinor + treasuryFreeMinor;

  const liabilitiesMinor = Math.max(
    0,
    Math.trunc(debtSolvency?.totalObligationsMinor ?? lockerEcon?.arrearsMinor ?? 0),
  );
  const coopBuyoutLiabilityMinor =
    coopBuyout && coopBuyout.hasCharter && coopBuyout.charterStatus === "in_force"
      ? Math.max(0, Math.trunc(coopBuyout.buyoutMinor))
      : 0;
  const netWorthMinor = grossAssetsMinor - liabilitiesMinor;

  let undercutExposureMinor = 0;
  for (const row of personalBook?.rows ?? []) {
    if (row.status === "undercut" || row.status === "outbid") {
      undercutExposureMinor += Math.max(0, Math.trunc(row.totalExposureMinor));
    }
  }
  const idleCapitalMinor = lockerCargoMinor + undercutExposureMinor;

  const liquidityPct =
    grossAssetsMinor > 0
      ? Math.round(((liquidCashMinor + treasuryFreeMinor) * 100) / grossAssetsMinor)
      : 0;
  const idleCapitalPct =
    grossAssetsMinor > 0 ? Math.round((idleCapitalMinor * 100) / grossAssetsMinor) : 0;
  const debtToAssetsPct =
    grossAssetsMinor > 0
      ? Math.round((liabilitiesMinor * 100) / grossAssetsMinor)
      : liabilitiesMinor > 0
        ? 100
        : 0;

  let status: NetWorthAllocationStatus = "empty";
  let statusLabel = "No Assets";
  let advisoryNote = "Dock or refresh exchange, locker, and treasury feeds to compute your full balance sheet.";

  if ((debtSolvency && debtSolvency.delinquentCount > 0) || liabilitiesMinor > liquidCashMinor) {
    status = "distressed";
    statusLabel = "Liquidity Stress";
    advisoryNote = `Immediate obligations (${formatMinorCreditsCompact(liabilitiesMinor)}) strain liquid cash (${formatMinorCreditsCompact(liquidCashMinor)}) — liquidate hold/locker stock or pay delinquent debts.`;
  } else if (grossAssetsMinor > 0 && idleCapitalPct >= 40) {
    status = "capital_trapped";
    statusLabel = `${idleCapitalPct}% Idle Capital`;
    advisoryNote = `${formatMinorCreditsCompact(idleCapitalMinor)} sits idle in port locker or undercut listings (${idleCapitalPct}% of assets) — reprice or haul it into active loops.`;
  } else if (grossAssetsMinor > 0 && liquidityPct >= 80) {
    status = "cash_heavy";
    statusLabel = `${liquidityPct}% Liquid Cash`;
    advisoryNote = `${formatMinorCreditsCompact(liquidCashMinor + treasuryFreeMinor)} sits in cash (${liquidityPct}% of assets) — deploy working capital into high-spread trade loops or ore refining.`;
  } else if (grossAssetsMinor > 0) {
    status = "balanced";
    statusLabel = `Net ${formatMinorCreditsCompact(netWorthMinor)}`;
    advisoryNote = `Balanced capital: ${liquidityPct}% liquid, ${idleCapitalPct}% idle, ${debtToAssetsPct}% debt-to-assets${coopBuyoutLiabilityMinor > 0 ? ` (Co-op buyout ${formatMinorCreditsCompact(coopBuyoutLiabilityMinor)})` : ""}.`;
  }

  return {
    liquidCashMinor,
    holdCargoMinor,
    lockerCargoMinor,
    personalBookMinor,
    treasuryFreeMinor,
    grossAssetsMinor,
    liabilitiesMinor,
    coopBuyoutLiabilityMinor,
    netWorthMinor,
    idleCapitalMinor,
    liquidityPct,
    idleCapitalPct,
    debtToAssetsPct,
    status,
    statusLabel,
    advisoryNote,
    checkDebtsCommand: "+debts",
    checkLockerCommand: "+locker",
    checkMineCommand: "+market/mine",
    checkAccountsCommand: "@account/list",
  };
}

export interface RefitCashflowStep {
  orderToken: string;
  description: string;
  kind: string;
  jobCostMinor: number;
  minutes: number;
  cumulativeCostMinor: number;
  cashAfterMinor: number;
  fundedByCash: boolean;
  blockedByPart: boolean;
  missingPartNotice: string | null;
  singleOrderCommand: string | null;
}

export type RefitCashflowStatus =
  | "all_funded"
  | "partial_funded"
  | "parts_blocked"
  | "cash_blocked"
  | "no_quotes";

export interface RefitCashflowSequencePlan {
  hullRef: string;
  steps: RefitCashflowStep[];
  totalJobCount: number;
  affordableJobCount: number;
  blockedByPartCount: number;
  unaffordableJobCount: number;
  totalSequenceCostMinor: number;
  affordableBatchCostMinor: number;
  cashMinor: number;
  remainingCashAfterAffordableMinor: number;
  totalShortfallMinor: number;
  firstLiquidityBreakJob: string | null;
  status: RefitCashflowStatus;
  statusLabel: string;
  advisoryNote: string;
  inspectBayCommand: string;
  maxAffordableOrderCommand: string | null;
}

export function buildRefitCashflowSequencer(
  bayReport: ParsedBayReport | null | undefined,
  creditsMinor: number,
  fallbackHullRef?: string | null,
): RefitCashflowSequencePlan {
  const hullRef = (bayReport?.hullRef || fallbackHullRef || "ship").trim() || "ship";
  const cashMinor = Math.max(0, Math.trunc(creditsMinor || 0));
  const rawJobs = bayReport?.quotedJobs ?? [];

  const decorated = rawJobs.map((j) => {
    const cost =
      parseBayQuoteCreditsMinor(j.costText) +
      (j.storePartCostText ? parseBayQuoteCreditsMinor(j.storePartCostText) : 0);
    const mins = parseBayQuoteMinutes(j.hoursText);
    const blocked = Boolean(j.storePartUnavailable);
    return { job: j, cost, mins, blocked };
  });

  // What waits for a part comes last, and the cheapest job comes first.
  decorated.sort((a, b) => {
    if (a.blocked !== b.blocked) return a.blocked ? 1 : -1;
    if (a.cost !== b.cost) return a.cost - b.cost;
    return a.job.orderToken.localeCompare(b.job.orderToken);
  });

  const steps: RefitCashflowStep[] = [];
  const affordableTokens: string[] = [];
  let runningAffordableSpend = 0;
  let totalSequenceCostMinor = 0;
  let affordableJobCount = 0;
  let blockedByPartCount = 0;
  let unaffordableJobCount = 0;
  let firstLiquidityBreakJob: string | null = null;

  let storePartOrdered = false;
  for (const d of decorated) {
    const waitsForPart = d.blocked || (storePartOrdered && Boolean(d.job.storePartCostText));
    totalSequenceCostMinor += d.cost;
    let fundedByCash = false;
    let cumulativeForRow = runningAffordableSpend + d.cost;

    if (waitsForPart) {
      blockedByPartCount += 1;
      fundedByCash = runningAffordableSpend + d.cost <= cashMinor;
    } else if (runningAffordableSpend + d.cost <= cashMinor) {
      runningAffordableSpend += d.cost;
      cumulativeForRow = runningAffordableSpend;
      fundedByCash = true;
      affordableJobCount += 1;
      if (d.job.storePartCostText) storePartOrdered = true;
      if (d.job.orderToken && !affordableTokens.includes(d.job.orderToken)) {
        affordableTokens.push(d.job.orderToken);
      }
    } else {
      unaffordableJobCount += 1;
      if (!firstLiquidityBreakJob) firstLiquidityBreakJob = d.job.description;
    }

    steps.push({
      orderToken: d.job.orderToken,
      description: d.job.description,
      kind: d.job.kind,
      jobCostMinor: d.cost,
      minutes: d.mins,
      cumulativeCostMinor: cumulativeForRow,
      cashAfterMinor: cashMinor - cumulativeForRow,
      fundedByCash,
      blockedByPart: waitsForPart,
      missingPartNotice: d.job.storePartUnavailable ?? (waitsForPart ? "An order fits one part from the stores." : null),
      singleOrderCommand:
        !d.blocked && d.job.orderToken
          ? buildBaySelectiveOrderCommand(hullRef, [d.job.orderToken])
          : null,
    });
  }

  const totalJobCount = steps.length;
  const affordableBatchCostMinor = runningAffordableSpend;
  const remainingCashAfterAffordableMinor = Math.max(0, cashMinor - affordableBatchCostMinor);
  const totalShortfallMinor = Math.max(0, totalSequenceCostMinor - cashMinor);
  const maxAffordableOrderCommand =
    affordableTokens.length > 0 ? buildBaySelectiveOrderCommand(hullRef, affordableTokens) : null;

  let status: RefitCashflowStatus = "no_quotes";
  let statusLabel = "No Quoted Repairs";
  let advisoryNote = `Run +bay ${hullRef} in a workshop or carrier bay to sequence repair jobs against cashflow.`;

  if (totalJobCount > 0) {
    if (affordableJobCount === totalJobCount) {
      status = "all_funded";
      statusLabel = `All ${totalJobCount} Funded`;
      advisoryNote = `All ${totalJobCount} quoted repair job(s) (${formatMinorCreditsCompact(affordableBatchCostMinor)}) fit inside liquid cash with ${formatMinorCreditsCompact(remainingCashAfterAffordableMinor)} left over.`;
    } else if (affordableJobCount > 0) {
      status = "partial_funded";
      statusLabel = `Fund ${affordableJobCount}/${totalJobCount} Now`;
      advisoryNote = `${affordableJobCount} repair(s) fit now, cheapest first (${formatMinorCreditsCompact(affordableBatchCostMinor)})${blockedByPartCount > 0 ? `; ${blockedByPartCount} waiting for a workshop part` : ""}${firstLiquidityBreakJob ? `; cash breaks at "${firstLiquidityBreakJob}"` : ""}.`;
    } else if (blockedByPartCount === totalJobCount) {
      status = "parts_blocked";
      statusLabel = "Missing Parts";
      advisoryNote = `All ${totalJobCount} quoted repair job(s) require parts missing from workshop stores — source spares first.`;
    } else {
      status = "cash_blocked";
      statusLabel = `Short ${formatMinorCreditsCompact(totalShortfallMinor)}`;
      advisoryNote = `Cash (${formatMinorCreditsCompact(cashMinor)}) cannot cover even the cheapest repair${firstLiquidityBreakJob ? ` ("${firstLiquidityBreakJob}")` : ""} — short ${formatMinorCreditsCompact(totalShortfallMinor)} overall.`;
    }
  }

  return {
    hullRef,
    steps,
    totalJobCount,
    affordableJobCount,
    blockedByPartCount,
    unaffordableJobCount,
    totalSequenceCostMinor,
    affordableBatchCostMinor,
    cashMinor,
    remainingCashAfterAffordableMinor,
    totalShortfallMinor,
    firstLiquidityBreakJob,
    status,
    statusLabel,
    advisoryNote,
    inspectBayCommand: `+bay ${hullRef}`,
    maxAffordableOrderCommand,
  };
}

// ── Wave PK: Bay Workshop Tariff Multiplier Auditor & Order-Book Depth VWAP Slippage Calculator ──

/** The base tariff of a bay: what each job costs before the operator's rate, and how long it takes. */
export const WORKSHOP_TARIFF_STRUCTURAL_PT_MINOR = TARIFF.cost_per_structural_point_repair;
export const WORKSHOP_TARIFF_STRUCTURAL_PT_IC_SECS = TARIFF.duration_ic_per_structural_point_repair;
export const WORKSHOP_TARIFF_RECONSTRUCT_MINOR = TARIFF.base_cost_reconstruct_section;
export const WORKSHOP_TARIFF_RECONSTRUCT_IC_SECS = TARIFF.base_duration_ic_reconstruct_section;
export const WORKSHOP_TARIFF_REPAIR_COMP_MINOR = TARIFF.cost_repair_component;
export const WORKSHOP_TARIFF_REPAIR_COMP_IC_SECS = TARIFF.duration_ic_repair_component;
export const WORKSHOP_TARIFF_REPLACE_COMP_MINOR = TARIFF.labor_cost_replace_component;
export const WORKSHOP_TARIFF_REPLACE_COMP_IC_SECS = TARIFF.duration_ic_replace_component;
export const WORKSHOP_TARIFF_AMMO_ROUND_MINOR = TARIFF.cost_per_ammo_round;
export const WORKSHOP_TARIFF_REARM_IC_SECS = TARIFF.duration_ic_rearm_component;
export const WORKSHOP_TARIFF_MIN_MULT_PERMILLE = TARIFF.min_multiplier_permille;
export const WORKSHOP_TARIFF_MAX_MULT_PERMILLE = TARIFF.max_multiplier_permille;

const tariffHours = (secs: number): string => `${secs / 3600}h`;
/** What the bay asks for an hour of work at the base rate. */
const TARIFF_HOUR_CR = (WORKSHOP_TARIFF_REPAIR_COMP_MINOR * 36) / WORKSHOP_TARIFF_REPAIR_COMP_IC_SECS;

export type WorkshopTariffVerdict =
  | "bargain"
  | "standard"
  | "markup"
  | "estimate_only"
  | "undamaged";

export interface WorkshopTariffAuditPlan {
  hullRef: string;
  structuralPointsMissing: number;
  destroyedSectionsCount: number;
  damagedComponentsCount: number;
  destroyedComponentsCount: number;
  missingAmmoRounds: number;
  baselineTariffMinor: number;
  minBandMinor: number;
  maxBandMinor: number;
  estBaselineIcMinutes: number;
  actualQuotedLaborMinor: number | null;
  impliedMultiplierPermille: number | null;
  impliedMultiplierLabel: string;
  verdict: WorkshopTariffVerdict;
  verdictLabel: string;
  advisoryNote: string;
  inspectBayCommand: string;
  altWorkshopPlanCommand: string | null;
}

/**
 * The labor of the quoted jobs. Each job's own line is its labor, and the line for all the work has the parts and the
 * rounds in it too. A workshop's rate is on labor alone (53a B-077).
 */
function bayLaborMinor(bay: ParsedBayReport | null | undefined): number {
  return (bay?.quotedJobs ?? []).reduce((sum, job) => sum + parseBayQuoteCreditsMinor(job.costText), 0);
}

/** What the workshop tariff bills for a part in this condition (53a B-239). The server's words are damaged, jammed, destroyed and missing. */
function componentWork(condition: string | null | undefined): "replace" | "repair" | null {
  const cond = (condition ?? "").toLowerCase();
  if (/destroy|wreck|ruin|missing/.test(cond)) return "replace";
  return /damag|degrad|impair|jam|fault/.test(cond) ? "repair" : null;
}

export function buildWorkshopTariffAuditor(
  bayReport: ParsedBayReport | null | undefined,
  trade?: TradeAnalyzerSnapshotLike | null,
  fallbackHullRef?: string | null,
): WorkshopTariffAuditPlan {
  const hullRef = (bayReport?.hullRef || fallbackHullRef || "ship").trim() || "ship";
  const curPort = normalizeSpreadPortKey(trade?.venueId, null);
  const altPort = curPort === "ceres" ? "stickney" : "ceres";

  let structuralPointsMissing = 0;
  let destroyedSectionsCount = 0;
  let damagedComponentsCount = 0;
  let destroyedComponentsCount = 0;
  let missingAmmoRounds = 0;
  let rearmCompCount = 0;

  if (bayReport?.hasReport) {
    for (const sec of bayReport.sections ?? []) {
      const missing = Math.max(0, sec.max - sec.current);
      structuralPointsMissing += missing;
      const cond = (sec.condition || "").toLowerCase();
      if (sec.current <= 0 || cond.includes("destroy") || cond.includes("wreck") || cond.includes("shell")) {
        destroyedSectionsCount += 1;
      }
    }
    for (const comp of bayReport.components ?? []) {
      const work = componentWork(comp.condition);
      if (work === "replace") destroyedComponentsCount += 1;
      else if (work === "repair") damagedComponentsCount += 1;
      if (comp.ammoCurrent !== null && comp.ammoMax !== null && comp.ammoMax > comp.ammoCurrent) {
        missingAmmoRounds += comp.ammoMax - comp.ammoCurrent;
        rearmCompCount += 1;
      }
    }
  }

  const baselineTariffMinor =
    structuralPointsMissing * WORKSHOP_TARIFF_STRUCTURAL_PT_MINOR +
    destroyedSectionsCount * WORKSHOP_TARIFF_RECONSTRUCT_MINOR +
    damagedComponentsCount * WORKSHOP_TARIFF_REPAIR_COMP_MINOR +
    destroyedComponentsCount * WORKSHOP_TARIFF_REPLACE_COMP_MINOR +
    missingAmmoRounds * WORKSHOP_TARIFF_AMMO_ROUND_MINOR;

  const estIcSecs =
    structuralPointsMissing * WORKSHOP_TARIFF_STRUCTURAL_PT_IC_SECS +
    destroyedSectionsCount * WORKSHOP_TARIFF_RECONSTRUCT_IC_SECS +
    damagedComponentsCount * WORKSHOP_TARIFF_REPAIR_COMP_IC_SECS +
    destroyedComponentsCount * WORKSHOP_TARIFF_REPLACE_COMP_IC_SECS +
    rearmCompCount * WORKSHOP_TARIFF_REARM_IC_SECS;
  const estBaselineIcMinutes = Math.round(estIcSecs / 60);

  const minBandMinor = Math.round((baselineTariffMinor * WORKSHOP_TARIFF_MIN_MULT_PERMILLE) / 1000);
  const maxBandMinor = Math.round((baselineTariffMinor * WORKSHOP_TARIFF_MAX_MULT_PERMILLE) / 1000);

  let actualQuotedLaborMinor: number | null = null;
  if (bayReport?.hasReport) actualQuotedLaborMinor = bayLaborMinor(bayReport) || null;

  let impliedMultiplierPermille: number | null = null;
  if (actualQuotedLaborMinor !== null && baselineTariffMinor > 0) {
    impliedMultiplierPermille = Math.round((actualQuotedLaborMinor * 1000) / baselineTariffMinor);
  }
  const impliedMultiplierLabel =
    impliedMultiplierPermille !== null
      ? `${(impliedMultiplierPermille / 1000).toFixed(2)}x`
      : "1.00x est";

  let verdict: WorkshopTariffVerdict = "undamaged";
  let verdictLabel = "No Repair Needed";
  let advisoryNote = `Run +bay ${hullRef} to benchmark local workshop pricing against the ${(WORKSHOP_TARIFF_MIN_MULT_PERMILLE / 1000).toFixed(2)}x–${(WORKSHOP_TARIFF_MAX_MULT_PERMILLE / 1000).toFixed(2)}x standard tariff.`;
  let altWorkshopPlanCommand: string | null = null;

  if (baselineTariffMinor > 0 || actualQuotedLaborMinor !== null) {
    if (impliedMultiplierPermille !== null) {
      if (impliedMultiplierPermille <= 850) {
        verdict = "bargain";
        verdictLabel = `Bargain (${impliedMultiplierLabel})`;
        advisoryNote = `Quoted labor ${formatMinorCreditsCompact(actualQuotedLaborMinor!)} beats 1.00x baseline (${formatMinorCreditsCompact(baselineTariffMinor)}) — great workshop rate to repair now.`;
      } else if (impliedMultiplierPermille <= 1250) {
        verdict = "standard";
        verdictLabel = `Fair Tariff (${impliedMultiplierLabel})`;
        advisoryNote = `Quoted labor ${formatMinorCreditsCompact(actualQuotedLaborMinor!)} tracks standard 1.00x schedule (${formatMinorCreditsCompact(baselineTariffMinor)}, ~${Math.round(estBaselineIcMinutes / 60)}h IC).`;
      } else {
        verdict = "markup";
        verdictLabel = `High Markup (${impliedMultiplierLabel})`;
        altWorkshopPlanCommand = planTo(trade, altPort) || null;
        advisoryNote = `Quoted labor ${formatMinorCreditsCompact(actualQuotedLaborMinor!)} is ${impliedMultiplierLabel} of baseline (${formatMinorCreditsCompact(baselineTariffMinor)}) — consider limping to ${altPort} if flight-safe.`;
      }
    } else {
      verdict = "estimate_only";
      verdictLabel = `Est ${formatMinorCreditsCompact(baselineTariffMinor)}`;
      advisoryNote = `Pre-quote tariff band: ${formatMinorCreditsCompact(minBandMinor)} (${WORKSHOP_TARIFF_MIN_MULT_PERMILLE / 1000}x) – ${formatMinorCreditsCompact(maxBandMinor)} (${WORKSHOP_TARIFF_MAX_MULT_PERMILLE / 1000}x), baseline ${formatMinorCreditsCompact(baselineTariffMinor)} (~${estBaselineIcMinutes}m IC).`;
    }
  }

  return {
    hullRef,
    structuralPointsMissing,
    destroyedSectionsCount,
    damagedComponentsCount,
    destroyedComponentsCount,
    missingAmmoRounds,
    baselineTariffMinor,
    minBandMinor,
    maxBandMinor,
    estBaselineIcMinutes,
    actualQuotedLaborMinor,
    impliedMultiplierPermille,
    impliedMultiplierLabel,
    verdict,
    verdictLabel,
    advisoryNote,
    inspectBayCommand: `+bay ${hullRef}`,
    altWorkshopPlanCommand,
  };
}

export type MarketDepthLiquidityGrade = "deep" | "moderate" | "thin_slippage" | "no_depth";

export interface MarketDepthSlippagePlan {
  hasDepth: boolean;
  goodSlug: string;
  venue: string;
  targetHoldQty: number;
  totalBookQty: number;
  filledQty: number;
  bookExhausted: boolean;
  topPriceMinor: number;
  vwapMinor: number;
  worstFillMinor: number;
  totalCostMinor: number;
  slippageBps: number;
  lowSlippageQty: number;
  liquidityGrade: MarketDepthLiquidityGrade;
  gradeLabel: string;
  advisoryNote: string;
  refreshDepthCommand: string;
  safeBuyQuoteCommand: string | null;
}

export function buildMarketDepthSlippageAdvisor(
  depthBook: ParsedMarketDepthBook | null | undefined,
  trade?: TradeAnalyzerSnapshotLike | null,
): MarketDepthSlippagePlan {
  const slug = (depthBook?.goodCode || "").trim().toLowerCase().replace(/^tacsim:/, "");
  const venue = (depthBook?.venue || trade?.venueId || "").trim().toLowerCase();
  const refreshDepthCommand = slug
    ? `+market/depth tacsim:${slug}`
    : "+market/depth tacsim:metals";

  if (!depthBook || !depthBook.hasData || !slug || depthBook.levels.length === 0) {
    return {
      hasDepth: false,
      goodSlug: slug,
      venue,
      targetHoldQty: 0,
      totalBookQty: 0,
      filledQty: 0,
      bookExhausted: false,
      topPriceMinor: 0,
      vwapMinor: 0,
      worstFillMinor: 0,
      totalCostMinor: 0,
      slippageBps: 0,
      lowSlippageQty: 0,
      liquidityGrade: "no_depth",
      gradeLabel: "No Depth Loaded",
      advisoryNote: `Run ${refreshDepthCommand} to inspect multi-level VWAP slippage before sweeping a full hold.`,
      refreshDepthCommand,
      safeBuyQuoteCommand: null,
    };
  }

  const cargoMaxKg =
    trade?.stowage?.cargoMaxKg && trade.stowage.cargoMaxKg > 0 ? trade.stowage.cargoMaxKg : UNITS.dray.cargo_kg;
  const cargoMaxL =
    trade?.stowage?.cargoMaxL && trade.stowage.cargoMaxL > 0 ? trade.stowage.cargoMaxL : UNITS.dray.cargo_l;
  const unitVolL = GOOD_PACKED_VOLUME_L_PER_TONNE[slug] ?? 1_000;
  const targetHoldQty = Math.max(
    1,
    Math.min(Math.floor(cargoMaxKg / 1_000), Math.floor(cargoMaxL / Math.max(1, unitVolL))),
  );

  const sorted = depthBook.levels
    .filter((l) => l.priceMinor > 0 && l.quantity > 0)
    .slice()
    .sort((a, b) => a.priceMinor - b.priceMinor);

  if (sorted.length === 0) {
    return {
      hasDepth: false,
      goodSlug: slug,
      venue,
      targetHoldQty,
      totalBookQty: 0,
      filledQty: 0,
      bookExhausted: true,
      topPriceMinor: 0,
      vwapMinor: 0,
      worstFillMinor: 0,
      totalCostMinor: 0,
      slippageBps: 0,
      lowSlippageQty: 0,
      liquidityGrade: "no_depth",
      gradeLabel: "Empty Book",
      advisoryNote: `Order book for ${slug} at ${venue || "port"} has no priced depth levels.`,
      refreshDepthCommand,
      safeBuyQuoteCommand: null,
    };
  }

  const topPriceMinor = sorted[0]!.priceMinor;
  const lowSlipCeilingMinor = Math.round(topPriceMinor * 1.02); // +2% low-slippage threshold
  let totalBookQty = 0;
  let filledQty = 0;
  let totalCostMinor = 0;
  let worstFillMinor = topPriceMinor;
  let lowSlippageQty = 0;

  for (const lvl of sorted) {
    totalBookQty += lvl.quantity;
    if (lvl.priceMinor <= lowSlipCeilingMinor) {
      lowSlippageQty += lvl.quantity;
    }
    if (filledQty < targetHoldQty) {
      const take = Math.min(lvl.quantity, targetHoldQty - filledQty);
      filledQty += take;
      totalCostMinor += take * lvl.priceMinor;
      worstFillMinor = lvl.priceMinor;
    }
  }

  const clampedLowSlipQty = Math.min(targetHoldQty, lowSlippageQty);
  const vwapMinor = filledQty > 0 ? Math.round(totalCostMinor / filledQty) : topPriceMinor;
  const slippageBps =
    topPriceMinor > 0 ? Math.max(0, Math.round(((vwapMinor - topPriceMinor) * 10_000) / topPriceMinor)) : 0;
  const bookExhausted = filledQty < targetHoldQty;

  let liquidityGrade: MarketDepthLiquidityGrade = "deep";
  let gradeLabel = `Deep (${(slippageBps / 100).toFixed(2)}% slip)`;
  let advisoryNote = `${slug} depth absorbs ${filledQty}/${targetHoldQty}t at VWAP ${formatMinorCreditsCompact(vwapMinor)} vs top ${formatMinorCreditsCompact(topPriceMinor)} (+${(slippageBps / 100).toFixed(2)}%).`;

  if (bookExhausted || slippageBps > 500) {
    liquidityGrade = "thin_slippage";
    gradeLabel = bookExhausted
      ? `Thin (${filledQty}/${targetHoldQty}t)`
      : `High Slip (+${(slippageBps / 100).toFixed(1)}%)`;
    advisoryNote = `Sweeping ${targetHoldQty}t of ${slug} pushes VWAP to ${formatMinorCreditsCompact(vwapMinor)} (+${(slippageBps / 100).toFixed(1)}%, worst ${formatMinorCreditsCompact(worstFillMinor)}) — cap buy at ${Math.max(1, clampedLowSlipQty)}t within +2% or post a limit bid.`;
  } else if (slippageBps > 100) {
    liquidityGrade = "moderate";
    gradeLabel = `Moderate (+${(slippageBps / 100).toFixed(1)}%)`;
    advisoryNote = `Full ${targetHoldQty}t sweep of ${slug} averages ${formatMinorCreditsCompact(vwapMinor)} (+${(slippageBps / 100).toFixed(1)}% above top ${formatMinorCreditsCompact(topPriceMinor)}); ${Math.max(1, clampedLowSlipQty)}t fits within +2%.`;
  }

  const safeBuyQty = Math.max(1, clampedLowSlipQty);
  const safeBuyQuoteCommand = `+market/buy ${slug} ${safeBuyQty}`;

  return {
    hasDepth: true,
    goodSlug: slug,
    venue,
    targetHoldQty,
    totalBookQty,
    filledQty,
    bookExhausted,
    topPriceMinor,
    vwapMinor,
    worstFillMinor,
    totalCostMinor,
    slippageBps,
    lowSlippageQty: clampedLowSlipQty,
    liquidityGrade,
    gradeLabel,
    advisoryNote,
    refreshDepthCommand,
    safeBuyQuoteCommand,
  };
}

// ── Wave PL: Shipyard Hull Self-Smelt BOM Advisor & Workshop Recipe Throughput (cr/WU) Optimizer ──

interface HullSelfSmeltSpec {
  hullId: string;
  label: string;
  alloysQty: number;
  partsQty: number;
  yardWu: number;
}

const HULL_SELF_SMELT_SPECS: readonly HullSelfSmeltSpec[] = (
  [
    ["tv_prospector", "Prospector rig"],
    ["tv_tender", "Tender rig"],
    ["tv_wrecker", "Wrecker rig"],
    ["scout_mk1", "Mk1 scout car"],
    ["line_tank", "Line tank"],
    ["heavy_mk1", "Mk1 heavy tank"],
    ["biped_mk1", "Mk1 biped"],
    ["dray", "Dray carrier"],
  ] as const
).map(([hullId, label]) => {
  const { alloysQty, partsQty, workUnits } = yardBill(hullId);
  return { hullId, label, alloysQty, partsQty, yardWu: workUnits };
});

export interface HullSelfSmeltRow {
  hullId: string;
  label: string;
  alloysQty: number;
  partsQty: number;
  yardWu: number;
  fittingsBatches: number;
  alloyBatches: number;
  metalsBatches: number;
  metalOreTonnes: number;
  carbonOreTonnes: number;
  prospectorTripsToMine: number;
  totalWorksWu: number;
  totalAllWu: number;
  buyFinishedBomMinor: number;
  /** The ore alone, before the works fee. */
  buyRawOreSmeltMinor: number;
  yardQuoteCommand: string;
  smeltMetalsCommand: string;
}

export interface HullSelfSmeltPlan {
  rows: HullSelfSmeltRow[];
  bestProspectorRow: HullSelfSmeltRow | null;
  status: "ask_fee" | "buy_finished";
  statusLabel: string;
  advisoryNote: string;
}

/** The reference price of any good, or null when it has none here: no card makes one up (53a B-076). */
function refPriceMinor(slug: string): number | null {
  return goodRef(slug)?.reference_minor ?? null;
}

/**
 * The asks for `slug` at this port, cheapest first, each with its units. A ship's rooms have no exchange, so aboard it is
 * the bulletin's row for the port where the ship is docked.
 */
function asksHere(trade: TradeAnalyzerSnapshotLike | null | undefined, slug: string): PricedUnits[] {
  const listed = (trade?.asks ?? [])
    .filter((a) => a.unitPriceMinor > 0 && a.quantity > 0 && normalizeGoodSlug(a.goodId).replace(/^tacsim:/, "") === slug)
    .map((a) => ({ unitMinor: a.unitPriceMinor, qty: Math.trunc(a.quantity) }))
    .sort((a, b) => a.unitMinor - b.unitMinor);
  if (listed.length > 0) return listed;
  const here = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  return (trade?.marketBulletins?.byGood?.[slug] ?? [])
    .filter((q) => q.isCurrentPort || (!trade?.venueId && here !== "" && normalizeSpreadPortKey(q.portId, q.portName) === here))
    .filter((q) => (q.bestAskMinor ?? 0) > 0)
    .map((q) => ({ unitMinor: q.bestAskMinor!, qty: q.askQty }));
}

/**
 * What `qty` units cost, down the asks here, then the other ports' best asks, and past them at the reference price (53a
 * B-041). Null when the asks fall short and the good has no reference price.
 */
function costOfNeed(trade: TradeAnalyzerSnapshotLike | null | undefined, slug: GoodId, qty: number): number;
function costOfNeed(trade: TradeAnalyzerSnapshotLike | null | undefined, slug: string, qty: number): number | null;
function costOfNeed(trade: TradeAnalyzerSnapshotLike | null | undefined, slug: string, qty: number): number | null {
  const refMinor = refPriceMinor(slug);
  const rest = refMinor === null ? [] : [{ unitMinor: refMinor, qty: Number.POSITIVE_INFINITY }];
  const { filledQty, totalMinor } = priceFromBook([...asksHere(trade, slug), ...otherPortsSelling(trade, slug), ...rest], qty);
  return filledQty >= qty ? totalMinor : null;
}

/** What the goods of one batch cost, before the works fee. */
const batchInputCost = (trade: TradeAnalyzerSnapshotLike | null | undefined, recipeId: RecipeId): number =>
  RECIPES[recipeId].inputs.reduce((sum, input) => sum + costOfNeed(trade, input.good as GoodId, input.qty), 0);

/** What each of `qty` units costs down the cheapest known asks at any port, or null when none is known (53a B-041). */
function sourceUnitMinor(trade: TradeAnalyzerSnapshotLike | null | undefined, slug: string, qty: number): number | null {
  const book = [...asksHere(trade, slug), ...otherPortsSelling(trade, slug)].sort((a, b) => a.unitMinor - b.unitMinor);
  const { filledQty, totalMinor } = priceFromBook(book, qty);
  return filledQty > 0 ? Math.round(totalMinor / filledQty) : null;
}

/** The one bid that pays the most for `qty` units, here or at another port, else the catalog's price. */
function resolveGoodBestBidMinorWithRef(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  slug: GoodId,
  qty: number,
): { bidMinor: number; bidQty: number; portName: string; isLive: boolean } {
  const here = trade?.portName?.trim() || trade?.venueId?.trim() || "Local";
  const offers = [
    ...localBidLevels(trade, slug).map((level) => ({ ...level, portName: here })),
    ...(trade?.marketBulletins?.byGood?.[slug] ?? []).map((q) => ({
      ...quotedBid(q),
      portName: (q.portName || q.portId || "").trim() || here,
    })),
  ];
  const best = bestPaying(offers, qty, (offer) => offer);
  return {
    bidMinor: best?.unitMinor ?? GOODS[slug].reference_minor,
    bidQty: best?.qty ?? Number.POSITIVE_INFINITY,
    portName: best?.portName ?? "Reference",
    isLive: best !== null,
  };
}

export function buildHullSelfSmeltAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): HullSelfSmeltPlan {
  const rows: HullSelfSmeltRow[] = [];
  for (const spec of HULL_SELF_SMELT_SPECS) {
    const { fittings, structural_alloys: alloys, metals } = RECIPES;
    const fittingsBatches = Math.ceil(spec.partsQty / fittings.output_qty);
    const totalAlloysNeeded = spec.alloysQty + fittingsBatches * inputQty("fittings", "structural_alloys");
    const alloyBatches = Math.ceil(totalAlloysNeeded / alloys.output_qty);
    const metalsBatches = Math.ceil((alloyBatches * inputQty("structural_alloys", "metals")) / metals.output_qty);
    const metalOreTonnes = metalsBatches * inputQty("metals", "metal_ore");
    const carbonOreTonnes = fittingsBatches * inputQty("fittings", "carbon_ore");
    const prospectorTripsToMine =
      Math.ceil(metalOreTonnes / rigHopperTonnes("metal_ore")) + Math.ceil(carbonOreTonnes / rigHopperTonnes("carbon_ore"));
    const totalWorksWu =
      fittingsBatches * fittings.work_units + alloyBatches * alloys.work_units + metalsBatches * metals.work_units;
    const totalAllWu = totalWorksWu + spec.yardWu;

    const buyFinishedBomMinor =
      costOfNeed(trade, "structural_alloys", spec.alloysQty) + costOfNeed(trade, "industrial_parts", spec.partsQty);
    const buyRawOreSmeltMinor =
      costOfNeed(trade, "metal_ore", metalOreTonnes) + costOfNeed(trade, "carbon_ore", carbonOreTonnes);

    rows.push({
      hullId: spec.hullId,
      label: spec.label,
      alloysQty: spec.alloysQty,
      partsQty: spec.partsQty,
      yardWu: spec.yardWu,
      fittingsBatches,
      alloyBatches,
      metalsBatches,
      metalOreTonnes,
      carbonOreTonnes,
      prospectorTripsToMine,
      totalWorksWu,
      totalAllWu,
      buyFinishedBomMinor,
      buyRawOreSmeltMinor,
      yardQuoteCommand: `+yard/quote ${spec.hullId}`,
      smeltMetalsCommand: `+works/quote metals ${metalsBatches}`,
    });
  }

  const bestProspectorRow = rows.find((r) => r.hullId === "tv_prospector") ?? null;
  // Ore that costs as much as the finished goods loses before any fee.
  const oreIsLess = rows.some((r) => r.buyRawOreSmeltMinor < r.buyFinishedBomMinor);

  return {
    rows,
    bestProspectorRow,
    status: oreIsLess ? "ask_fee" : "buy_finished",
    statusLabel: oreIsLess ? "Quote Works Fee" : "Buy Finished BOM",
    advisoryNote:
      oreIsLess && bestProspectorRow
        ? `Self-smelting a ${bestProspectorRow.label} takes ${bestProspectorRow.prospectorTripsToMine} rig trips: ${bestProspectorRow.metalOreTonnes}t metal + ${bestProspectorRow.carbonOreTonnes}t carbon ore, ${formatMinorCreditsCompact(bestProspectorRow.buyRawOreSmeltMinor)} ${BEFORE_WORKS_FEE} on ${bestProspectorRow.totalWorksWu} WU. The finished goods cost ${formatMinorCreditsCompact(bestProspectorRow.buyFinishedBomMinor)}.`
        : "Finished alloys and industrial parts currently trade below raw ore smelting cost — buy finished BOM directly.",
  };
}

interface WorksThroughputRecipeSpec {
  recipeId: string;
  label: string;
  category: "refining" | "ordnance";
  workUnits: number;
  inputs: ReadonlyArray<{ good: GoodId; qty: number }>;
  outputGood: GoodId;
  outputQty: number;
}

/** All the works recipes that make a good, and no part. */
const WORKS_THROUGHPUT_RECIPES: readonly WorksThroughputRecipeSpec[] = WORKS_RECIPES.filter(
  (option) => option.category === "refining" || option.category === "munitions",
).map((option) => {
  const { label, inputs, output, output_qty, work_units } = RECIPES[option.id as RecipeId];
  return {
    recipeId: option.id,
    label,
    category: option.category === "munitions" ? "ordnance" : "refining",
    workUnits: work_units,
    inputs: inputs as readonly { good: GoodId; qty: number }[],
    outputGood: output as GoodId,
    outputQty: output_qty,
  };
});

export interface WorkshopThroughputRow {
  recipeId: string;
  label: string;
  category: "refining" | "ordnance";
  workUnits: number;
  outputGood: string;
  outputQty: number;
  inputCostMinor: number;
  outputValueMinor: number;
  netMarginMinor: number;
  netMinorPerWorkUnit: number;
  stowedCraftableBatches: number;
  bestOutputPortName: string;
  isLiveOutputBid: boolean;
  quoteCommand: string;
}

export interface WorkshopThroughputPlan {
  rows: WorkshopThroughputRow[];
  topRecipe: WorkshopThroughputRow | null;
  topCraftableNow: WorkshopThroughputRow | null;
  /** Recipes whose output sells for more than their inputs, before the works fee. */
  aboveInputCount: number;
  status: "inputs_ready" | "buy_inputs" | "below_input_cost";
  statusLabel: string;
  advisoryNote: string;
}

export function buildWorkshopThroughputOptimizer(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): WorkshopThroughputPlan {
  const onHand = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (s && c.qty > 0) onHand.set(s, (onHand.get(s) ?? 0) + Math.trunc(c.qty));
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (s && c.qty > 0) onHand.set(s, (onHand.get(s) ?? 0) + Math.trunc(c.qty));
  }

  const rows: WorkshopThroughputRow[] = [];
  for (const r of WORKS_THROUGHPUT_RECIPES) {
    let inputCostMinor = 0;
    let craftable = Number.POSITIVE_INFINITY;
    for (const ing of r.inputs) {
      inputCostMinor += costOfNeed(trade, ing.good, ing.qty);
      const have = onHand.get(ing.good) ?? 0;
      craftable = Math.min(craftable, Math.floor(have / Math.max(1, ing.qty)));
    }
    const stowedCraftableBatches = Number.isFinite(craftable) ? Math.max(0, craftable) : 0;
    const outBid = resolveGoodBestBidMinorWithRef(trade, r.outputGood, r.outputQty);
    const outputValueMinor = outBid.bidMinor * Math.min(r.outputQty, outBid.bidQty);
    const netMarginMinor = outputValueMinor - inputCostMinor;
    const netMinorPerWorkUnit = Math.round(netMarginMinor / Math.max(1, r.workUnits));
    const quoteBatches = Math.max(1, stowedCraftableBatches);

    rows.push({
      recipeId: r.recipeId,
      label: r.label,
      category: r.category,
      workUnits: r.workUnits,
      outputGood: r.outputGood,
      outputQty: r.outputQty,
      inputCostMinor,
      outputValueMinor,
      netMarginMinor,
      netMinorPerWorkUnit,
      stowedCraftableBatches,
      bestOutputPortName: outBid.portName,
      isLiveOutputBid: outBid.isLive,
      quoteCommand: `+works/quote ${r.recipeId} ${quoteBatches}`,
    });
  }

  rows.sort((a, b) => {
    if (b.netMinorPerWorkUnit !== a.netMinorPerWorkUnit) {
      return b.netMinorPerWorkUnit - a.netMinorPerWorkUnit;
    }
    if (b.netMarginMinor !== a.netMarginMinor) return b.netMarginMinor - a.netMarginMinor;
    return a.recipeId.localeCompare(b.recipeId);
  });

  const aboveInputCount = rows.filter((r) => r.netMarginMinor > 0).length;
  const topRecipe = rows.find((r) => r.netMarginMinor > 0) ?? null;
  const topCraftableNow =
    rows.find((r) => r.netMarginMinor > 0 && r.stowedCraftableBatches > 0) ?? null;

  let status: WorkshopThroughputPlan["status"] = "below_input_cost";
  let statusLabel = "Negative Margins";
  let advisoryNote = "No Works recipes show positive spread over current input costs — hold ore or check another port.";

  if (topCraftableNow) {
    status = "inputs_ready";
    statusLabel = `${topCraftableNow.recipeId} (${formatMinorCreditsCompact(topCraftableNow.netMinorPerWorkUnit)}/WU ${BEFORE_WORKS_FEE})`;
    advisoryNote = `Highest on-hand slot yield: ${topCraftableNow.label} (${topCraftableNow.stowedCraftableBatches} batch(es) ready): ${formatMinorCreditsCompact(topCraftableNow.netMarginMinor)}/batch, ${formatMinorCreditsCompact(topCraftableNow.netMinorPerWorkUnit)}/WU ${BEFORE_WORKS_FEE}. The quote has the fee.`;
  } else if (topRecipe) {
    status = "buy_inputs";
    statusLabel = `Top ${topRecipe.recipeId} (${formatMinorCreditsCompact(topRecipe.netMinorPerWorkUnit)}/WU ${BEFORE_WORKS_FEE})`;
    advisoryNote = `Best workshop cr/WU: ${topRecipe.label} (${formatMinorCreditsCompact(topRecipe.netMarginMinor)}/batch across ${topRecipe.workUnits} WU = ${formatMinorCreditsCompact(topRecipe.netMinorPerWorkUnit)}/WU ${BEFORE_WORKS_FEE}; output @ ${topRecipe.bestOutputPortName}). The quote has the fee.`;
  }

  return {
    rows,
    topRecipe,
    topCraftableNow,
    aboveInputCount,
    status,
    statusLabel,
    advisoryNote,
  };
}

// ── Wave PM: 16-Part Refit Module Craft-vs-Buy Advisor & Multi-Port Fuel Bunkering Economics ──

export type ModuleCraftFamily = "weapon" | "sensor" | "plant" | "core";

interface ModuleCraftSpec {
  recipeId: string;
  label: string;
  family: ModuleCraftFamily;
  workUnits: number;
  inputs: ReadonlyArray<{ good: GoodId; qty: number }>;
  outputPartId: string;
  outputQty: number;
  retailRefMinor: number;
  /** The dockmasters at Ceres and Stickney buy no core. */
  hasDockmasterBuyback: boolean;
}

const MODULE_CRAFT_SPECS: readonly ModuleCraftSpec[] = (
  [
    ["mount_105", "105mm cannon"],
    ["mount_30", "30mm autocannon"],
    ["mount_laser", "Mk1 laser"],
    ["rack_lr", "LR missile rack"],
    ["mount_mg", "Coax MG"],
    ["sight_visual", "Visual sight"],
    ["sight_thermal", "Thermal sight"],
    ["pod_ecm", "ECM pod"],
    ["pod_eccm", "ECCM pod"],
    ["plant_light", "Light plant"],
    ["plant_vehicle", "Vehicle plant"],
    ["plant_walker", "Walker plant"],
    ["plant_hauler", "Hauler plant"],
    ["module_doctrine", "Doctrine core"],
    ["module_line", "Line core"],
    ["module_command", "Command core"],
  ] as const
).map(([recipeId, label]) => {
  const { partId, outputQty, workUnits, referenceMinor, buybackMinor } = partMade(recipeId);
  return {
    recipeId,
    label: outputQty > 1 ? `${label} (x${outputQty})` : label,
    family: partId.split(".")[2] as ModuleCraftFamily,
    workUnits,
    inputs: RECIPES[recipeId].inputs as readonly { good: GoodId; qty: number }[],
    outputPartId: partId,
    outputQty,
    retailRefMinor: referenceMinor,
    hasDockmasterBuyback: buybackMinor > 0,
  };
});

export interface ModuleCraftVsBuyRow {
  recipeId: string;
  label: string;
  family: ModuleCraftFamily;
  workUnits: number;
  outputPartId: string;
  outputQty: number;
  inputCostMinor: number;
  unitCraftCostMinor: number;
  retailPartValueMinor: number;
  /** 0 for a core module, which no port buys. */
  dockmasterBuybackUnitMinor: number;
  /** How many of the batch the port buys now. The rest sell at 1 an IC day (53a B-236). */
  sellableQty: number;
  /** Whether a bid for the part is on the board read here. Without one, the figures are of a port that buys it. */
  bidHere: boolean;
  batchRetailMarginMinor: number;
  batchBuybackMarginMinor: number;
  marginPerWuMinor: number;
  stowedCraftableBatches: number;
  quoteCommand: string;
}

export interface ModuleCraftVsBuyPlan {
  rows: ModuleCraftVsBuyRow[];
  topBuybackModule: ModuleCraftVsBuyRow | null;
  topCraftableNow: ModuleCraftVsBuyRow | null;
  /** Parts whose buyback pays more than their inputs, before the works fee. */
  aboveInputCount: number;
  status: "inputs_ready" | "buy_inputs" | "none";
  statusLabel: string;
  advisoryNote: string;
}

export function buildModuleCraftVsBuyAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): ModuleCraftVsBuyPlan {
  const onHand = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (s && c.qty > 0) onHand.set(s, (onHand.get(s) ?? 0) + Math.trunc(c.qty));
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (s && c.qty > 0) onHand.set(s, (onHand.get(s) ?? 0) + Math.trunc(c.qty));
  }

  const rows: ModuleCraftVsBuyRow[] = [];
  for (const sp of MODULE_CRAFT_SPECS) {
    let inputCostMinor = 0;
    let craftable = Number.POSITIVE_INFINITY;
    for (const ing of sp.inputs) {
      inputCostMinor += costOfNeed(trade, ing.good, ing.qty);
      const have = onHand.get(ing.good) ?? 0;
      craftable = Math.min(craftable, Math.floor(have / Math.max(1, ing.qty)));
    }
    const stowedCraftableBatches = Number.isFinite(craftable) ? Math.max(0, craftable) : 0;
    const unitCraftCostMinor = Math.round(inputCostMinor / Math.max(1, sp.outputQty));
    const retailPartValueMinor = sp.retailRefMinor;
    const sale = sp.hasDockmasterBuyback
      ? portPartSale(trade, sp.outputPartId, Math.round(retailPartValueMinor * 0.6), sp.outputQty)
      : { buybackUnitMinor: 0, sellableQty: 0, bidHere: false, batchBuybackMinor: 0 };
    const batchRetailMarginMinor = retailPartValueMinor * sp.outputQty - inputCostMinor;
    const batchBuybackMarginMinor = sale.batchBuybackMinor - inputCostMinor;
    const marginPerWuMinor = Math.round(batchBuybackMarginMinor / Math.max(1, sp.workUnits));

    rows.push({
      recipeId: sp.recipeId,
      label: sp.label,
      family: sp.family,
      workUnits: sp.workUnits,
      outputPartId: sp.outputPartId,
      outputQty: sp.outputQty,
      inputCostMinor,
      unitCraftCostMinor,
      retailPartValueMinor,
      dockmasterBuybackUnitMinor: sale.buybackUnitMinor,
      sellableQty: sale.sellableQty,
      bidHere: sale.bidHere,
      batchRetailMarginMinor,
      batchBuybackMarginMinor,
      marginPerWuMinor,
      stowedCraftableBatches,
      quoteCommand: `+works/quote ${sp.recipeId} 1`,
    });
  }

  rows.sort((a, b) => {
    if (b.marginPerWuMinor !== a.marginPerWuMinor) return b.marginPerWuMinor - a.marginPerWuMinor;
    return b.batchBuybackMarginMinor - a.batchBuybackMarginMinor;
  });

  const aboveInputCount = rows.filter((r) => r.batchBuybackMarginMinor > 0).length;
  const topBuybackModule = rows.find((r) => r.batchBuybackMarginMinor > 0) ?? null;
  const topCraftableNow =
    rows.find((r) => r.batchBuybackMarginMinor > 0 && r.stowedCraftableBatches > 0) ?? null;

  const sells = (r: ModuleCraftVsBuyRow): string =>
    !r.bidHere
      ? `The Dockmasters at Ceres and Stickney each buy up to ${PART_BUYBACK_CAP}, then 1 an IC day.`
      : `The Dockmaster buys ${r.sellableQty} of ${r.outputQty} now${r.sellableQty < r.outputQty ? ", then 1 an IC day" : ""}.`;

  let status: ModuleCraftVsBuyPlan["status"] = "none";
  let statusLabel = "No Margin";
  let advisoryNote = "Check raw materials to craft weapon, sensor, plant, or core refit modules.";

  if (topCraftableNow) {
    status = "inputs_ready";
    statusLabel = `${topCraftableNow.recipeId} (${formatMinorCreditsCompact(topCraftableNow.marginPerWuMinor)}/WU ${BEFORE_WORKS_FEE})`;
    advisoryNote = `The inputs of ${topCraftableNow.label} are here: ${formatMinorCreditsCompact(topCraftableNow.inputCostMinor)} -> Dockmaster floor ${formatMinorCreditsCompact(topCraftableNow.batchBuybackMarginMinor + topCraftableNow.inputCostMinor)}, a difference of ${formatMinorCreditsCompact(topCraftableNow.batchBuybackMarginMinor)} ${BEFORE_WORKS_FEE}. ${sells(topCraftableNow)} The quote has the fee.`;
  } else if (topBuybackModule) {
    status = "buy_inputs";
    statusLabel = `Top ${topBuybackModule.recipeId} (${formatMinorCreditsCompact(topBuybackModule.marginPerWuMinor)}/WU ${BEFORE_WORKS_FEE})`;
    advisoryNote = `Highest-yield refit part: ${topBuybackModule.label} (${formatMinorCreditsCompact(topBuybackModule.unitCraftCostMinor)}/ea of inputs vs ${formatMinorCreditsCompact(topBuybackModule.retailPartValueMinor)} retail, ${formatMinorCreditsCompact(topBuybackModule.marginPerWuMinor)}/WU at Dockmaster floor ${BEFORE_WORKS_FEE}). ${sells(topBuybackModule)} The quote has the fee.`;
  }

  return {
    rows,
    topBuybackModule,
    topCraftableNow,
    aboveInputCount,
    status,
    statusLabel,
    advisoryNote,
  };
}

export type FuelBunkeringVerdict =
  | "no_ship"
  | "tanks_full"
  | "stores_short"
  | "not_sold_here"
  | "not_read"
  | "part_here"
  | "bunker_now"
  | "buy_minimum_only"
  | "fair_local";

export interface FuelBunkeringPlan {
  fuelCurrentT: number;
  fuelMaxT: number;
  fuelMissingT: number;
  storesCurrentDays: number;
  storesMaxDays: number;
  storesMissingDays: number;
  localFuelMarkupPct: number;
  fuelFillSavingsMinor: number;
  verdict: FuelBunkeringVerdict;
  verdictLabel: string;
  advisoryNote: string;
  buyFuelCommand: string | null;
  buyStoresCommand: string | null;
  planCheapestFuelPortCommand: string | null;
}

interface PortAsk extends PricedUnits {
  portId: string;
  portName: string;
}

/** The other ports whose bulletin has `slug` on offer, the cheapest first. */
function otherPortsSelling(trade: TradeAnalyzerSnapshotLike | null | undefined, slug: string): PortAsk[] {
  const here = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  return (trade?.marketBulletins?.byGood?.[slug] ?? [])
    .filter((q) => !q.isCurrentPort && (q.bestAskMinor ?? 0) > 0)
    .map((q) => ({
      portId: normalizeSpreadPortKey(q.portId, q.portName),
      portName: (q.portName || q.portId || "").trim(),
      unitMinor: q.bestAskMinor!,
      qty: q.askQty,
    }))
    .filter((q) => q.portId !== here)
    .sort((a, b) => a.unitMinor - b.unitMinor);
}

/** Where to buy what is not sold here: one passage away before further off. */
function whereSold(trade: TradeAnalyzerSnapshotLike | null | undefined, ports: readonly PortAsk[]): PortAsk | null {
  return ports.find((q) => trade?.clearedVenues?.includes(q.portId)) ?? ports[0] ?? null;
}

/**
 * What one `+market/buy` gets of `qty` units: it takes one seller, the cheapest that has the whole amount
 * (`crates/mush-market/src/buy.rs`), so it can ask for no more than one of them has. Null when nobody sells it.
 */
function oneSellerBuy(asks: readonly PricedUnits[], qty: number): PricedUnits | null {
  const most = Math.min(qty, Math.max(0, ...asks.map((ask) => ask.qty)));
  const seller = asks.find((ask) => ask.qty >= most);
  return seller ? { unitMinor: seller.unitMinor, qty: most } : null;
}

export function buildFuelBunkeringAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): FuelBunkeringPlan {
  // A frame with no ship has no limits at all, and there is nothing to fill (53a B-276).
  const hold = trade?.stowage;
  if (trade && !trade.hullId && hold?.propellantMaxKg === 0 && hold.provisionsMaxCrewDays === 0) {
    return {
      fuelCurrentT: 0,
      fuelMaxT: 0,
      fuelMissingT: 0,
      storesCurrentDays: 0,
      storesMaxDays: 0,
      storesMissingDays: 0,
      localFuelMarkupPct: 0,
      fuelFillSavingsMinor: 0,
      verdict: "no_ship",
      verdictLabel: "No Ship Here",
      advisoryNote: "No ship of yours is here, so there is no tank to fill.",
      buyFuelCommand: null,
      buyStoresCommand: null,
      planCheapestFuelPortCommand: null,
    };
  }
  const fuelMaxT = Math.max(
    1,
    Math.floor((trade?.stowage?.propellantMaxKg ?? UNITS.dray.propellant_kg) / 1_000),
  );
  const fuelCurrentT = Math.max(
    0,
    Math.min(fuelMaxT, Math.floor((trade?.stowage?.propellantKg ?? 0) / 1_000)),
  );
  const fuelMissingT = Math.max(0, fuelMaxT - fuelCurrentT);

  const storesMaxDays = Math.max(1, Math.trunc(trade?.stowage?.provisionsMaxCrewDays ?? lockerCrewDays("dray")));
  const storesCurrentDays = Math.max(
    0,
    Math.min(storesMaxDays, Math.trunc(trade?.stowage?.provisionsCrewDays ?? 0)),
  );
  const storesMissingDays = Math.max(0, storesMaxDays - storesCurrentDays);

  // Null means that there is no price to weigh and nothing to order (53a B-075). At an exchange nobody sells it; aboard,
  // the exchange is not read.
  const fuelAsks = asksHere(trade, "propellant");
  const storesAsks = asksHere(trade, "provisions");
  const fuelBuy = oneSellerBuy(fuelAsks, fuelMissingT);
  const storesBuy = oneSellerBuy(storesAsks, storesMissingDays);
  const fuelHere = fuelBuy?.unitMinor ?? null;
  const fuelOnSaleT = priceFromBook(fuelAsks, fuelMissingT).filledQty;
  const atExchange = Boolean(trade?.venueId);
  const notRead = "The prices here are not read: only a port's exchange shows them.";
  const fuelElsewhere = otherPortsSelling(trade, "propellant");
  const cheaper = fuelElsewhere.find((q) => q.qty >= fuelMissingT && fuelHere !== null && q.unitMinor < fuelHere) ?? null;
  const localFuelMarkupPct = cheaper ? Math.round(((fuelHere! - cheaper.unitMinor) * 100) / cheaper.unitMinor) : 0;
  const fuelFillSavingsMinor = cheaper ? fuelMissingT * (fuelHere! - cheaper.unitMinor) : 0;

  const notHere = (words: string, port: PortAsk | null, unit: string): string =>
    `${words} ` +
    (port ? `${port.portName} asks ${formatMinorCreditsCompact(port.unitMinor)}/${unit}.` : "No bulletin names a port that sells it.");
  const storesNote =
    storesMissingDays === 0
      ? ""
      : storesBuy
        ? `Stores need ${storesMissingDays} crew-days (${formatMinorCreditsCompact(storesBuy.qty * storesBuy.unitMinor)}${storesBuy.qty < storesMissingDays ? ` for ${storesBuy.qty}, ${atExchange ? "the most that one seller here has" : "all that the bulletin prices here"}` : ""}).`
        : atExchange
          ? notHere("No stores are sold here.", whereSold(trade, otherPortsSelling(trade, "provisions")), "day")
          : notRead;

  let verdict: FuelBunkeringVerdict;
  let verdictLabel: string;
  let fuelNote: string;
  let buyFuelQty = fuelBuy?.qty ?? 0;
  const orderT = `${buyFuelQty}t (${formatMinorCreditsCompact(buyFuelQty * (fuelHere ?? 0))}${buyFuelQty < fuelOnSaleT ? ", the most that one seller here has" : ""})`;
  let fuelPort: PortAsk | null = cheaper;
  const transitMinT = Math.min(fuelMissingT, 20, Math.ceil(fuelMaxT * 0.25));
  if (fuelMissingT === 0) {
    fuelPort = null;
    verdict = storesMissingDays === 0 ? "tanks_full" : "stores_short";
    verdictLabel = storesMissingDays === 0 ? "Tanks Full (100%)" : "Tank Full, Stores Short";
    fuelNote = `The tank is full (${fuelCurrentT}/${fuelMaxT}t)${storesMissingDays === 0 ? `, and so are the stores (${storesCurrentDays}/${storesMaxDays}d)` : ""}.`;
  } else if (fuelHere === null && !atExchange) {
    verdict = "not_read";
    verdictLabel = "Prices Not Read";
    fuelNote = notRead;
  } else if (fuelHere === null) {
    fuelPort = whereSold(trade, fuelElsewhere);
    verdict = "not_sold_here";
    verdictLabel = "No Fuel Here";
    fuelNote = notHere("No fuel is sold here.", fuelPort, "t");
  } else if (localFuelMarkupPct > 25 && fuelOnSaleT >= transitMinT && cheaper && CORRIDOR_VENUE_WORD_SET.has(cheaper.portId)) {
    verdict = "buy_minimum_only";
    verdictLabel = `Markup +${localFuelMarkupPct}% — Buy Min`;
    buyFuelQty = Math.min(buyFuelQty, transitMinT);
    fuelNote = `Local fuel (${formatMinorCreditsCompact(fuelHere)}/t) is +${localFuelMarkupPct}% above ${cheaper.portName} (${formatMinorCreditsCompact(cheaper.unitMinor)}/t) — buy ${buyFuelQty}t transit minimum here and save ${formatMinorCreditsCompact(fuelFillSavingsMinor)} bunkering at ${cheaper.portName}.`;
  } else if (fuelOnSaleT < fuelMissingT && !atExchange) {
    // The bulletin counts only the units at its best price, so what else is on sale here is not known (53a B-041).
    verdict = "not_read";
    verdictLabel = `Bulletin: ${fuelOnSaleT}t at ${formatMinorCreditsCompact(fuelHere)}/t`;
    fuelNote = `The bulletin has ${fuelOnSaleT}t here at ${formatMinorCreditsCompact(fuelHere)}/t, its best price. What dearer sellers have is not read.`;
  } else if (fuelOnSaleT < fuelMissingT) {
    fuelPort = cheaper ?? whereSold(trade, fuelElsewhere);
    verdict = "part_here";
    verdictLabel = `Only ${fuelOnSaleT}t Here`;
    fuelNote = notHere(`Of the ${fuelMissingT}t missing, only ${fuelOnSaleT}t is sold here. One order takes ${orderT}.`, fuelPort, "t");
  } else if (localFuelMarkupPct <= 10) {
    verdict = "bunker_now";
    verdictLabel = "Bunker Full Here";
    fuelNote = `Cheap local propellant (${formatMinorCreditsCompact(fuelHere)}/t) — top up ${buyFuelQty < fuelMissingT ? "" : "all "}${orderT} before sailing.`;
  } else {
    verdict = "fair_local";
    verdictLabel = "Fair Fuel Price";
    fuelNote = `Local propellant ${formatMinorCreditsCompact(fuelHere)}/t (+${localFuelMarkupPct}% vs ${cheaper?.portName ?? "best"}) — fill ${orderT}.`;
  }

  const buyFuelCommand = buyFuelQty > 0 ? `+market/buy propellant ${buyFuelQty}` : null;
  const buyStoresCommand = storesBuy && storesBuy.qty > 0 ? `+market/buy provisions ${storesBuy.qty}` : null;
  const ashore = !atExchange && (buyFuelCommand || buyStoresCommand) ? "The exchange that sells it is ashore." : "";
  return {
    fuelCurrentT,
    fuelMaxT,
    fuelMissingT,
    storesCurrentDays,
    storesMaxDays,
    storesMissingDays,
    localFuelMarkupPct,
    fuelFillSavingsMinor,
    verdict,
    verdictLabel,
    advisoryNote: [...new Set([fuelNote, storesNote, ashore])].filter(Boolean).join(" "),
    buyFuelCommand: atExchange ? buyFuelCommand : null,
    buyStoresCommand: atExchange ? buyStoresCommand : null,
    planCheapestFuelPortCommand: planTo(trade, fuelPort?.portId) || null,
  };
}

// ── Wave PN: Prospector Battery Endurance & Pocket Richness ROI Planner + Relay Entanglement Manufacturing Advisor ──

/** The Prospector's battery, drill and mast. A reserve of the charge is for the way home and is never spent. */
export const RIG_BATTERY_CAPACITY_CU = TOOLS.battery.capacity_cu;
export const RIG_BATTERY_RESERVE_CU = (RIG_BATTERY_CAPACITY_CU * TOOLS.battery.reserve_permille) / 1000;
export const RIG_BATTERY_USABLE_CU = RIG_BATTERY_CAPACITY_CU - RIG_BATTERY_RESERVE_CU;
export const RIG_BAY_RECHARGE_CU_PER_IC_HR = TOOLS.battery.bay_recharge_cu_per_ic_hour;
/** A kilometer is 100 cells, and regolith costs half as much again as the nominal cell. */
export const RIG_DRIVE_REGOLITH_CU_PER_KM = TOOLS.battery.drive_cu_per_nominal_cell * 1.5 * 100;
export const RIG_DRILL_CYCLE_CU = TOOLS.drill.energy_cu;
export const RIG_DRILL_CYCLE_IC_MINS = TOOLS.drill.cycle_s / 60;
export const RIG_SOUND_CU = TOOLS.mast.sound_cu;

export type PocketRichnessGrade = "rich" | "fair" | "lean";

export interface RigBatteryEnduranceRow {
  oreSlug: string;
  oreFamily: string;
  richness: PocketRichnessGrade;
  yieldPerCycleT: number;
  hopperCapT: number;
  cyclesToFill: number;
  drillEnergyCu: number;
  drillIcMinutes: number;
  bayRechargeIcMinutes: number;
  maxSafeOneWayKm: number;
  bestOreBidMinor: number;
  hopperRevenueMinor: number;
  creditsPerIcHourMinor: number;
  minePreviewCommand: string;
}

export interface RigBatteryEndurancePlan {
  rows: RigBatteryEnduranceRow[];
  bestRichProfile: RigBatteryEnduranceRow | null;
  bestFairProfile: RigBatteryEnduranceRow | null;
  bestLeanProfile: RigBatteryEnduranceRow | null;
  richVsLeanSpeedupPct: number;
  status: "ready";
  statusLabel: string;
  advisoryNote: string;
  quietSoundPreviewCommand: string;
  bestMinePreviewCommand: string;
}

const RIG_ENDURANCE_ORES: ReadonlyArray<{ slug: GoodId; family: string; hopperCapT: number }> = (
  [
    ["strategic_ore", "strategic"],
    ["metal_ore", "metal"],
    ["carbon_ore", "carbon"],
    ["ice_ore", "ice"],
  ] as const
).map(([slug, family]) => ({ slug, family, hopperCapT: rigHopperTonnes(slug) }));

const RIG_RICHNESS_YIELDS: ReadonlyArray<{ grade: PocketRichnessGrade; yieldT: number }> = (
  ["rich", "fair", "lean"] as const
).map((grade) => ({ grade, yieldT: TOOLS.drill.yield_t[grade] }));

export function buildRigBatteryEndurancePlanner(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  rigSlot = 1,
): RigBatteryEndurancePlan {
  const safeSlot = Math.max(1, Math.min(MAX_BAY_RIG_SLOTS, Math.trunc(rigSlot || 1)));
  const rows: RigBatteryEnduranceRow[] = [];

  for (const ore of RIG_ENDURANCE_ORES) {
    const bidInfo = resolveGoodBestBidMinorWithRef(trade, ore.slug, ore.hopperCapT);
    for (const r of RIG_RICHNESS_YIELDS) {
      const cyclesToFill = Math.ceil(ore.hopperCapT / r.yieldT);
      const drillEnergyCu = cyclesToFill * RIG_DRILL_CYCLE_CU;
      const drillIcMinutes = cyclesToFill * RIG_DRILL_CYCLE_IC_MINS;
      const bayRechargeIcMinutes = Math.round(
        (drillEnergyCu * 60) / RIG_BAY_RECHARGE_CU_PER_IC_HR,
      );
      const driveBudgetCu = Math.max(0, RIG_BATTERY_USABLE_CU - drillEnergyCu - RIG_SOUND_CU);
      const maxSafeOneWayKm = Math.floor(driveBudgetCu / (2 * RIG_DRIVE_REGOLITH_CU_PER_KM));
      const hopperRevenueMinor = Math.min(ore.hopperCapT, bidInfo.bidQty) * bidInfo.bidMinor;
      const totalCycleMins = Math.max(1, drillIcMinutes + bayRechargeIcMinutes);
      const creditsPerIcHourMinor = Math.round((hopperRevenueMinor * 60) / totalCycleMins);
      const previewCycles = Math.max(1, Math.min(8, cyclesToFill));

      rows.push({
        oreSlug: ore.slug,
        oreFamily: ore.family,
        richness: r.grade,
        yieldPerCycleT: r.yieldT,
        hopperCapT: ore.hopperCapT,
        cyclesToFill,
        drillEnergyCu,
        drillIcMinutes,
        bayRechargeIcMinutes,
        maxSafeOneWayKm,
        bestOreBidMinor: bidInfo.bidMinor,
        hopperRevenueMinor,
        creditsPerIcHourMinor,
        minePreviewCommand: `+tv/${safeSlot} mine ${ore.family} ${previewCycles}`,
      });
    }
  }

  rows.sort((a, b) => {
    if (b.creditsPerIcHourMinor !== a.creditsPerIcHourMinor) {
      return b.creditsPerIcHourMinor - a.creditsPerIcHourMinor;
    }
    return b.hopperRevenueMinor - a.hopperRevenueMinor;
  });

  const bestRichProfile = rows.find((r) => r.richness === "rich") ?? null;
  const bestFairProfile = rows.find((r) => r.richness === "fair") ?? null;
  const bestLeanProfile = rows.find((r) => r.richness === "lean") ?? null;

  const richVsLeanSpeedupPct =
    bestRichProfile && bestLeanProfile && bestLeanProfile.creditsPerIcHourMinor > 0
      ? Math.round((bestRichProfile.creditsPerIcHourMinor * 100) / bestLeanProfile.creditsPerIcHourMinor)
      : 300;

  const top = bestRichProfile ?? rows[0]!;
  return {
    rows,
    bestRichProfile,
    bestFairProfile,
    bestLeanProfile,
    richVsLeanSpeedupPct,
    status: "ready",
    statusLabel: `${top.oreSlug} Rich (${formatMinorCreditsCompact(top.creditsPerIcHourMinor)}/h)`,
    advisoryNote: `Rich ${top.oreSlug} fills ${top.hopperCapT}t in ${top.cyclesToFill} cycles (${top.drillEnergyCu / 1000}k cu, max ${top.maxSafeOneWayKm} km safe radius) earning ${formatMinorCreditsCompact(top.creditsPerIcHourMinor)}/IC hr (${(richVsLeanSpeedupPct / 100).toFixed(1)}x Lean rate).`,
    quietSoundPreviewCommand: `+tv/${safeSlot} sound quiet`,
    bestMinePreviewCommand: top.minePreviewCommand,
  };
}

export interface RelayManufacturingPlan {
  alloysAskMinor: number;
  boardsAskMinor: number;
  relayBlankMarketMinor: number;
  blankCraftInputMinor: number;
  blankCraftMarginMinor: number;
  blankMarginPerWuMinor: number;
  pairTotalChainInputMinor: number;
  stowedAlloysQty: number;
  stowedBoardsQty: number;
  stowedBlanksQty: number;
  craftableBlanksNow: number;
  craftablePairsNow: number;
  status: "ready_to_craft" | "buy_inputs" | "negative_spread";
  statusLabel: string;
  advisoryNote: string;
  relayBlankDepthCommand: string;
}

const BLANK_ALLOYS = inputQty("relay_blank", "structural_alloys");
const BLANK_BOARDS = inputQty("relay_blank", "instrument_boards");
const PAIR_BOARDS = inputQty("private_pair", "instrument_boards");
const RELAY_CHAIN_WORK_UNITS = RECIPES.relay_blank.work_units + RECIPES.private_pair.work_units;

/** What the goods of one relay blank and of one entangled pair cost. A pair takes a blank and more boards. */
function relayInputCosts(trade: TradeAnalyzerSnapshotLike | null | undefined) {
  const boards = (qty: number): number => costOfNeed(trade, "instrument_boards", qty);
  const alloysMinor = costOfNeed(trade, "structural_alloys", BLANK_ALLOYS);
  return {
    alloysAskMinor: costOfNeed(trade, "structural_alloys", 1),
    boardsAskMinor: boards(1),
    blankInputMinor: alloysMinor + boards(BLANK_BOARDS),
    pairInputMinor: alloysMinor + boards(BLANK_BOARDS + PAIR_BOARDS),
  };
}

export function buildRelayManufacturingAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): RelayManufacturingPlan {
  const { alloysAskMinor, boardsAskMinor, blankInputMinor: blankCraftInputMinor, pairInputMinor: pairTotalChainInputMinor } =
    relayInputCosts(trade);
  const blankBid = resolveGoodBestBidMinorWithRef(trade, "relay_blank", 1);
  const relayBlankMarketMinor = blankBid.bidMinor;

  const blankCraftMarginMinor = relayBlankMarketMinor - blankCraftInputMinor;
  const blankMarginPerWuMinor = Math.round(blankCraftMarginMinor / RECIPES.relay_blank.work_units);

  const onHand = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (s && c.qty > 0) onHand.set(s, (onHand.get(s) ?? 0) + Math.trunc(c.qty));
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (s && c.qty > 0) onHand.set(s, (onHand.get(s) ?? 0) + Math.trunc(c.qty));
  }

  const stowedAlloysQty = onHand.get("structural_alloys") ?? 0;
  const stowedBoardsQty = onHand.get("instrument_boards") ?? 0;
  const stowedBlanksQty = onHand.get("relay_blank") ?? 0;

  const craftableBlanksNow = Math.min(Math.floor(stowedAlloysQty / BLANK_ALLOYS), Math.floor(stowedBoardsQty / BLANK_BOARDS));
  const craftablePairsNow = Math.min(stowedBlanksQty, Math.floor(stowedBoardsQty / PAIR_BOARDS));

  let status: RelayManufacturingPlan["status"] = "buy_inputs";
  let statusLabel = `Blank ${formatMinorCreditsCompact(blankCraftMarginMinor)} ${BEFORE_WORKS_FEE}`;
  let advisoryNote = `Relay blank BOM: ${BLANK_ALLOYS} alloys + ${BLANK_BOARDS} board = ${formatMinorCreditsCompact(blankCraftInputMinor)} vs ${formatMinorCreditsCompact(relayBlankMarketMinor)} market (${formatMinorCreditsCompact(blankMarginPerWuMinor)}/WU ${BEFORE_WORKS_FEE}); the inputs of a full entangled pair chain cost ${formatMinorCreditsCompact(pairTotalChainInputMinor)} (${RELAY_CHAIN_WORK_UNITS} WU).`;

  if (blankCraftMarginMinor <= 0) {
    status = "negative_spread";
    statusLabel = "Negative Blank Spread";
    advisoryNote = `Relay blank inputs (${formatMinorCreditsCompact(blankCraftInputMinor)}) exceed blank price (${formatMinorCreditsCompact(relayBlankMarketMinor)}) — source cheaper boards/alloys before submitting @wo/draft.`;
  } else if (craftableBlanksNow > 0 || craftablePairsNow > 0) {
    status = "ready_to_craft";
    statusLabel = craftablePairsNow > 0
      ? `${craftablePairsNow} Pair(s) Ready`
      : `${craftableBlanksNow} Blank(s) Ready`;
    advisoryNote = `Stowed stock covers ${craftableBlanksNow} relay blank(s) and ${craftablePairsNow} entangled pair(s) (${formatMinorCreditsCompact(blankCraftMarginMinor)}/blank ${BEFORE_WORKS_FEE}) — check entanglement facilities via @facility/list.`;
  }

  return {
    alloysAskMinor,
    boardsAskMinor,
    relayBlankMarketMinor,
    blankCraftInputMinor,
    blankCraftMarginMinor,
    blankMarginPerWuMinor,
    pairTotalChainInputMinor,
    stowedAlloysQty,
    stowedBoardsQty,
    stowedBlanksQty,
    craftableBlanksNow,
    craftablePairsNow,
    status,
    statusLabel,
    advisoryNote,
    relayBlankDepthCommand: "+market/depth tacsim:relay_blank",
  };
}

// ── Wave PO: Rig Lease vs Shipyard Build Break-Even Advisor & Instant Bid vs Personal Ask Net Proceeds Calculator ──

/** Occator's terms for one of its vehicles. */
const leaseOf = (word: string): (typeof LEASES)[number] => LEASES.find((lease) => lease.word === word)!;

interface LeasableRigSpec {
  hullId: string;
  label: string;
  leaseWord: string; // "" for prospector (`+tv/lease`), else `<word>`
  leaseFeeMinor: number; // for a term
  depositMinor: number;
  alloysQty: number;
  partsQty: number;
}

const LEASABLE_RIG_SPECS: readonly LeasableRigSpec[] = (
  [
    ["prospector", "Prospector rig"],
    ["tender", "Tender rig"],
    ["wrecker", "Wrecker rig"],
    ["escort", "Escort rig"],
  ] as const
).map(([word, label]) => {
  const { unit, fee_minor, deposit_minor } = leaseOf(word);
  const { alloysQty, partsQty } = yardBill(unit as RecipeId);
  return {
    hullId: unit,
    label,
    leaseWord: word === "prospector" ? "" : word,
    leaseFeeMinor: fee_minor,
    depositMinor: deposit_minor,
    alloysQty,
    partsQty,
  };
});

export interface RigLeaseVsBuildRow {
  hullId: string;
  label: string;
  leaseFeeMinor: number;
  depositMinor: number;
  leaseUpfrontCashMinor: number;
  /** The bulk materials of a new rig, without its parts and the yard fee. */
  buildFinishedBomMinor: number;
  leasePreviewCommand: string;
  yardQuoteCommand: string;
}

export interface RigLeaseVsBuildPlan {
  rows: RigLeaseVsBuildRow[];
  prospectorRow: RigLeaseVsBuildRow | null;
  statusLabel: string;
  advisoryNote: string;
}

export function buildRigLeaseVsBuildAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): RigLeaseVsBuildPlan {
  const rows: RigLeaseVsBuildRow[] = [];
  for (const sp of LEASABLE_RIG_SPECS) {
    const leaseUpfrontCashMinor = sp.leaseFeeMinor + sp.depositMinor;
    const buildFinishedBomMinor =
      costOfNeed(trade, "structural_alloys", sp.alloysQty) + costOfNeed(trade, "industrial_parts", sp.partsQty);

    rows.push({
      hullId: sp.hullId,
      label: sp.label,
      leaseFeeMinor: sp.leaseFeeMinor,
      depositMinor: sp.depositMinor,
      leaseUpfrontCashMinor,
      buildFinishedBomMinor,
      leasePreviewCommand: sp.leaseWord ? `+tv/lease ${sp.leaseWord}` : "+tv/lease",
      yardQuoteCommand: `+yard/quote ${sp.hullId}`,
    });
  }

  const prospectorRow = rows.find((r) => r.hullId === "tv_prospector") ?? null;

  return {
    rows,
    prospectorRow,
    statusLabel: "Compare Both Quotes",
    advisoryNote: prospectorRow
      ? `Leasing a ${prospectorRow.label} takes ${formatMinorCreditsCompact(prospectorRow.leaseUpfrontCashMinor)}, of which ${formatMinorCreditsCompact(prospectorRow.depositMinor)} is a deposit. Building one takes ${formatMinorCreditsCompact(prospectorRow.buildFinishedBomMinor)} of ${BULK_MATERIALS_ONLY}. Quote Build has the whole bill.`
      : "Preview the lease and quote the build to compare them.",
  };
}

export type BidVsAskDecision = "post_ask_wins" | "hit_bid_now" | "no_bid_post_ask";

export interface BidVsAskNetProceedsRow {
  goodSlug: string;
  quantity: number;
  /** How many of them the bids here take. The bid and the ask are compared for these alone. */
  bidTakesQty: number;
  localBidUnitMinor: number | null;
  localAskUnitMinor: number | null;
  suggestedAskUnitMinor: number | null;
  netBidTotalMinor: number;
  breakEvenAskUnitMinor: number;
  netSuggestedAskTotalMinor: number;
  extraNetFromAskMinor: number;
  decision: BidVsAskDecision;
  decisionLabel: string;
  depthCommand: string;
}

export interface BidVsAskNetProceedsPlan {
  rows: BidVsAskNetProceedsRow[];
  coopSharePermille: number;
  postAskWinsCount: number;
  hitBidNowCount: number;
  totalExtraGainFromPostingMinor: number;
  topPostAskRow: BidVsAskNetProceedsRow | null;
  status: "post_ask_edge" | "hit_bids" | "no_inventory";
  statusLabel: string;
  advisoryNote: string;
  checkMineCommand: string;
}

/** The Co-op's part of a sale at `unitMinor`. It takes a share of the `sharedQty` that lies in its own ship's hold (53a B-235). */
function coopShareMinor(unitMinor: number, sharedQty: number, refMinor: number, coopSharePermille: number): number {
  return Math.floor((Math.max(0, unitMinor - refMinor) * sharedQty * coopSharePermille) / 1000);
}

/** What the bids here pay for as many of `qty` units as they take. The `sharedQty` in the Co-op's hold sells first. */
function netBidProceeds(
  levels: readonly PricedUnits[],
  qty: number,
  sharedQty: number,
  refMinor: number,
  coopSharePermille: number,
): { takesQty: number; netMinor: number } {
  let takesQty = 0;
  let netMinor = 0;
  for (const level of levels) {
    const take = Math.min(qty - takesQty, level.qty);
    const shared = Math.min(take, Math.max(0, sharedQty - takesQty));
    netMinor += take * level.unitMinor - coopShareMinor(level.unitMinor, shared, refMinor, coopSharePermille);
    takesQty += take;
  }
  return { takesQty, netMinor };
}

function calcNetPersonalAskProceedsMinor(
  unitAskMinor: number,
  qty: number,
  sharedQty: number,
  refMinor: number,
  coopSharePermille: number,
): number {
  const gross = unitAskMinor * qty;
  const listingFee = personalListingFeeMinor(gross);
  const saleCut = Math.floor((gross * PERSONAL_SALE_CUT_PERMILLE) / 1000);
  const levy = Math.floor((gross * PERSONAL_SALE_LEVY_PERMILLE) / 1000);
  const coopShare = coopShareMinor(unitAskMinor, sharedQty, refMinor, coopSharePermille);
  return Math.max(0, gross - listingFee - saleCut - levy - coopShare);
}

function solveBreakEvenAskUnitMinor(
  targetNetTotalMinor: number,
  qty: number,
  sharedQty: number,
  refMinor: number,
  coopSharePermille: number,
): number {
  if (targetNetTotalMinor <= 0 || qty <= 0) return 100;
  let lo = Math.max(1, Math.floor(targetNetTotalMinor / qty));
  let hi = Math.max(lo + 100, Math.ceil((targetNetTotalMinor * 2) / qty) + 1000);
  while (calcNetPersonalAskProceedsMinor(hi, qty, sharedQty, refMinor, coopSharePermille) < targetNetTotalMinor) {
    hi *= 2;
    if (hi > 1_000_000_000) break;
  }
  while (lo < hi) {
    const mid = Math.floor((lo + hi) / 2);
    if (calcNetPersonalAskProceedsMinor(mid, qty, sharedQty, refMinor, coopSharePermille) >= targetNetTotalMinor) {
      hi = mid;
    } else {
      lo = mid + 1;
    }
  }
  return lo;
}

export function buildBidVsAskNetProceedsAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  coopStatement?: ParsedCoopStatement | null,
): BidVsAskNetProceedsPlan {
  // The server's flag means that each sale from this hold pays the share, also while a buyout waits (`is_chartered_hold`).
  const sharePermille = !trade?.stowage?.charterLocked
    ? 0
    : coopStatement?.hasStatement && coopStatement.sharePermille > 0
      ? coopStatement.sharePermille
      : COOP_DEFAULT_SHARE_PERMILLE;

  const held = new Map<string, number>();
  const inCoopHold = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (s && s !== "propellant" && s !== "provisions" && c.qty > 0) {
      held.set(s, (held.get(s) ?? 0) + Math.trunc(c.qty));
      if (sharePermille > 0) inCoopHold.set(s, held.get(s)!);
    }
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (s && s !== "propellant" && s !== "provisions" && c.qty > 0) {
      held.set(s, (held.get(s) ?? 0) + Math.trunc(c.qty));
    }
  }

  const localAskMap = new Map<string, number>();
  for (const a of trade?.asks ?? []) {
    if (a.unitPriceMinor <= 0 || a.quantity <= 0) continue;
    const s = (a.goodId || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (!s) continue;
    if (!localAskMap.has(s) || a.unitPriceMinor < localAskMap.get(s)!) {
      localAskMap.set(s, a.unitPriceMinor);
    }
  }

  const rows: BidVsAskNetProceedsRow[] = [];
  let postAskWinsCount = 0;
  let hitBidNowCount = 0;
  let totalExtraGainFromPostingMinor = 0;

  for (const [slug, qty] of held.entries()) {
    const bidLevels = localBidLevels(trade, slug);
    const localAsk = localAskMap.get(slug) ?? null;
    // Only the Co-op's share is reckoned from the reference price.
    const sharedQty = inCoopHold.get(slug) ?? 0;
    const refMinor = resolveGoodReferencePriceMinor(slug, trade?.stowage);
    if (refMinor <= 0 && sharedQty > 0) continue;
    const suggestedAsk = localAsk !== null ? Math.max(100, localAsk - 100) : null;
    const { takesQty, netMinor: netBidTotal } = netBidProceeds(bidLevels, qty, sharedQty, refMinor, sharePermille);

    if (takesQty === 0) {
      const netAsk = suggestedAsk !== null
        ? calcNetPersonalAskProceedsMinor(suggestedAsk, qty, sharedQty, refMinor, sharePermille)
        : 0;
      rows.push({
        goodSlug: slug,
        quantity: qty,
        bidTakesQty: 0,
        localBidUnitMinor: null,
        localAskUnitMinor: localAsk,
        suggestedAskUnitMinor: suggestedAsk,
        netBidTotalMinor: 0,
        breakEvenAskUnitMinor: 0,
        netSuggestedAskTotalMinor: netAsk,
        extraNetFromAskMinor: netAsk,
        decision: "no_bid_post_ask",
        decisionLabel: "Post Ask (No Bid)",
        depthCommand: `+market/depth tacsim:${slug}`,
      });
      continue;
    }

    const sharedTaken = Math.min(sharedQty, takesQty);
    const breakEvenAsk = solveBreakEvenAskUnitMinor(netBidTotal, takesQty, sharedTaken, refMinor, sharePermille);
    const netSuggestedAsk =
      suggestedAsk !== null
        ? calcNetPersonalAskProceedsMinor(suggestedAsk, takesQty, sharedTaken, refMinor, sharePermille)
        : 0;
    const extraNet = suggestedAsk !== null ? netSuggestedAsk - netBidTotal : 0;

    let decision: BidVsAskDecision = "hit_bid_now";
    let decisionLabel = "Hit Bid Now";
    if (suggestedAsk !== null && extraNet > 0) {
      decision = "post_ask_wins";
      decisionLabel = `Post Ask (+${formatMinorCreditsCompact(extraNet)})`;
      postAskWinsCount += 1;
      totalExtraGainFromPostingMinor += extraNet;
    } else {
      hitBidNowCount += 1;
    }

    rows.push({
      goodSlug: slug,
      quantity: qty,
      bidTakesQty: takesQty,
      localBidUnitMinor: bidLevels[0]!.unitMinor,
      localAskUnitMinor: localAsk,
      suggestedAskUnitMinor: suggestedAsk,
      netBidTotalMinor: netBidTotal,
      breakEvenAskUnitMinor: breakEvenAsk,
      netSuggestedAskTotalMinor: netSuggestedAsk,
      extraNetFromAskMinor: extraNet,
      decision,
      decisionLabel,
      depthCommand: `+market/depth tacsim:${slug}`,
    });
  }

  rows.sort((a, b) => {
    if (b.extraNetFromAskMinor !== a.extraNetFromAskMinor) {
      return b.extraNetFromAskMinor - a.extraNetFromAskMinor;
    }
    return a.goodSlug.localeCompare(b.goodSlug);
  });

  const topPostAskRow = rows.find((r) => r.decision === "post_ask_wins") ?? null;
  let status: BidVsAskNetProceedsPlan["status"] = "no_inventory";
  let statusLabel = "No Trade Cargo";
  let advisoryNote = "Load hold or locker cargo to compare instant Bid proceeds vs 5%-fee Personal Ask break-even pricing.";

  if (rows.length > 0) {
    const part = rows.filter((r) => r.bidTakesQty > 0 && r.bidTakesQty < r.quantity).map((r) => `${r.bidTakesQty} of ${r.quantity} ${r.goodSlug}`);
    const partNote = part.length > 0 ? ` The bids here take only ${part.join(", ")}, and the figures are for those.` : "";
    if (topPostAskRow) {
      status = "post_ask_edge";
      statusLabel = `Post Ask (+${formatMinorCreditsCompact(totalExtraGainFromPostingMinor)})`;
      advisoryNote = `${postAskWinsCount} lot(s) beat instant bids after 5% exchange fees${sharePermille > 0 ? ` + ${sharePermille / 10}% Co-op share` : ""}: undercut ${topPostAskRow.goodSlug} @ ${formatMinorCreditsCompact(topPostAskRow.suggestedAskUnitMinor!)} (BE ${formatMinorCreditsCompact(topPostAskRow.breakEvenAskUnitMinor)}).${partNote}`;
    } else {
      status = "hit_bids";
      statusLabel = `Hit Bid (${hitBidNowCount} lot(s))`;
      advisoryNote = `Local spreads are too tight to recover the 5% personal listing/cut/levy fee — sell into standing Bids immediately.${partNote}`;
    }
  }

  return {
    rows,
    coopSharePermille: sharePermille,
    postAskWinsCount,
    hitBidNowCount,
    totalExtraGainFromPostingMinor,
    topPostAskRow,
    status,
    statusLabel,
    advisoryNote,
    checkMineCommand: "+market/mine",
  };
}

// ── Wave PP: Polity Customs & Duty Exposure Auditor + Emergency Stockout & Orbital Reach Premium Scanner ──

/** What the Republic takes at the Kirkwood Approach, while it holds the place. */
const KIRKWOOD_TRANSIT_DUTY_PERMILLE = TRANSIT_DUTY.transit_duty_permille;
const KIRKWOOD_TRANSIT_FLOOR_MINOR = TRANSIT_DUTY.transit_floor_major * 100;
const KIRKWOOD_REPUBLIC_COOP_SHARE_PERMILLE = TRANSIT_DUTY.coop_share_permille;

/** And at the Isidis Concession, of what is sold there. */
const ISIDIS_IMPORT_DUTY_PERMILLE = IMPORT_DUTY.import_duty_permille;
const ISIDIS_IMPORT_DUTIABLE_GOODS: ReadonlySet<string> = new Set(IMPORT_DUTY.import_goods);

/** How a bid rises with the reach of the port, and what a port takes at once when it runs short. All the ports have the same terms. */
const REACH_PREMIUM_K_PERMILLE = PORTS.ceres.premium!.k_permille;
const REACH_PREMIUM_CAP_PERMILLE = PORTS.ceres.premium!.cap_permille;
const EMERGENCY_REACH_RATIO_PERMILLE = PORTS.ceres.emergency!.ratio_permille;
const EMERGENCY_BID_INTAKE_UNITS = PORTS.ceres.emergency!.intake;

/** The catalog price of a good at the top of the premium. */
const capPriceCr = (good: GoodId): number =>
  (GOODS[good].reference_minor * (1000 + REACH_PREMIUM_CAP_PERMILLE)) / 100_000;

export interface CustomsDutyLotRow {
  goodSlug: string;
  holdQty: number;
  lockerQty: number;
  totalQty: number;
  catalogRefUnitMinor: number;
  holdCatalogValueMinor: number;
  isShipStoreConsumable: boolean;
  isIsidisBeltExport: boolean;
  isidisImportDutyMinor: number;
  isCeresRestricted: boolean;
}

export type RestrictedComplianceStatus = "clear" | "verify_papers" | "blocked";
export type PolityCustomsStatus = "clear" | "duty_exposure" | "restricted_risk";

export interface PolityCustomsDutyPlan {
  rows: CustomsDutyLotRow[];
  holdDutiableUnits: number;
  holdDutiableCatalogMinor: number;
  kirkwoodTransitDutyMinor: number;
  kirkwoodRepublicCoopSharePermille: number;
  isidisDutiableUnits: number;
  isidisImportDutyMinor: number;
  strategicOreQty: number;
  licenseValid: boolean | null;
  licenseLabel: string;
  activeClaimsCount: number;
  restrictedStatus: RestrictedComplianceStatus;
  restrictedLabel: string;
  status: PolityCustomsStatus;
  statusLabel: string;
  advisoryNote: string;
  checkTerritoryCommand: string;
  checkLawCommand: string;
  checkLicenseCommand: string;
  checkClaimsCommand: string;
}

function parseWavePpLicenseState(raw: string | null | undefined): { valid: boolean | null; label: string } {
  const s = (raw ?? "").trim().toLowerCase();
  if (!s) return { valid: null, label: "Unverified" };
  // `+license` of the works ends with the word: "Extraction license in <instrument>: Active."
  if (/(?:^|: )active\.?$/.test(s) || s.includes("in force")) return { valid: true, label: "Active" };
  if (s === "grace" || s.includes("grace")) return { valid: true, label: "In Grace" };
  if (s === "suspended" || s.includes("suspend")) return { valid: false, label: "Suspended" };
  if (s === "lapsed" || s.includes("lapsed") || s.includes("expired")) return { valid: false, label: "Lapsed" };
  if (s === "none" || s.includes("no prospecting license") || s.includes("unlicensed") || s.includes("no license")) {
    return { valid: false, label: "None" };
  }
  return { valid: null, label: "Unverified" };
}

export function buildPolityCustomsDutyAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  licenseState?: string | null,
  claims?: ParsedClaimsPortfolio | readonly ParsedMiningClaim[] | null,
): PolityCustomsDutyPlan {
  // Only what the player could sell: the ship's own tank and stores are not cargo (53a B-279).
  const holdMap = new Map<string, number>();
  const lockerMap = new Map<string, number>();

  for (const c of trade?.stowage?.cargoLines ?? []) {
    const slug = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const qty = Math.max(0, Math.trunc(c.qty || 0));
    if (slug && qty > 0) holdMap.set(slug, (holdMap.get(slug) ?? 0) + qty);
  }
  for (const c of trade?.locker?.items ?? []) {
    const slug = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const qty = Math.max(0, Math.trunc(c.qty || 0));
    if (slug && qty > 0) lockerMap.set(slug, (lockerMap.get(slug) ?? 0) + qty);
  }

  const allSlugs = new Set<string>([...holdMap.keys(), ...lockerMap.keys()]);
  const unpricedGoods: string[] = [];
  const rows: CustomsDutyLotRow[] = [];
  let holdDutiableUnits = 0;
  let holdDutiableCatalogMinor = 0;
  let isidisDutiableUnits = 0;
  let isidisImportDutyMinor = 0;
  let strategicOreQty = 0;

  for (const slug of allSlugs) {
    const holdQty = holdMap.get(slug) ?? 0;
    const lockerQty = lockerMap.get(slug) ?? 0;
    const totalQty = holdQty + lockerQty;
    if (totalQty <= 0) continue;

    const refUnitMinor = refPriceMinor(slug);
    if (refUnitMinor === null) {
      unpricedGoods.push(slug);
      continue;
    }
    const isConsumable = slug === "propellant" || slug === "provisions";
    const holdCatalogValueMinor = isConsumable ? 0 : holdQty * refUnitMinor;
    if (!isConsumable && holdQty > 0) {
      holdDutiableUnits += holdQty;
      holdDutiableCatalogMinor += holdCatalogValueMinor;
    }

    const isIsidisExport = ISIDIS_IMPORT_DUTIABLE_GOODS.has(slug);
    const importDuty = isIsidisExport
      ? Math.floor((refUnitMinor * totalQty * ISIDIS_IMPORT_DUTY_PERMILLE) / 1000)
      : 0;
    if (isIsidisExport) {
      isidisDutiableUnits += totalQty;
      isidisImportDutyMinor += importDuty;
    }

    const isRestricted = slug === "strategic_ore";
    if (isRestricted) strategicOreQty += totalQty;

    rows.push({
      goodSlug: slug,
      holdQty,
      lockerQty,
      totalQty,
      catalogRefUnitMinor: refUnitMinor,
      holdCatalogValueMinor,
      isShipStoreConsumable: isConsumable,
      isIsidisBeltExport: isIsidisExport,
      isidisImportDutyMinor: importDuty,
      isCeresRestricted: isRestricted,
    });
  }

  rows.sort((a, b) => {
    if (a.isCeresRestricted !== b.isCeresRestricted) return a.isCeresRestricted ? -1 : 1;
    if (b.isidisImportDutyMinor !== a.isidisImportDutyMinor) return b.isidisImportDutyMinor - a.isidisImportDutyMinor;
    if (b.holdCatalogValueMinor !== a.holdCatalogValueMinor) return b.holdCatalogValueMinor - a.holdCatalogValueMinor;
    return a.goodSlug.localeCompare(b.goodSlug);
  });

  // Verbatim from crates/tacsim/src/space/duty.rs::duty_on_value: max(50.00cr floor, floor(value * 20 / 1000)) when laden
  const kirkwoodTransitDutyMinor =
    holdDutiableUnits > 0
      ? Math.max(
          KIRKWOOD_TRANSIT_FLOOR_MINOR,
          Math.floor((holdDutiableCatalogMinor * KIRKWOOD_TRANSIT_DUTY_PERMILLE) / 1000),
        )
      : 0;

  const lic = parseWavePpLicenseState(licenseState);
  const activeClaimsCount = Array.isArray(claims)
    ? claims.length
    : claims && "claims" in claims
      ? claims.claims.length
      : 0;

  let restrictedStatus: RestrictedComplianceStatus = "clear";
  let restrictedLabel = "No Restricted Cargo";
  if (strategicOreQty > 0) {
    if (lic.valid === false) {
      restrictedStatus = "blocked";
      restrictedLabel = `Blocked (${lic.label} License)`;
    } else {
      // The claim list does not say that a claim is on a strategic rock of an orbital cluster (53a B-241).
      restrictedStatus = "verify_papers";
      restrictedLabel =
        lic.valid === null ? "Verify License + Claim" : activeClaimsCount > 0 ? "Claim Not Checked" : "Need Strategic Claim";
    }
  }

  let status: PolityCustomsStatus = "clear";
  let statusLabel = "Duty Clear";
  let advisoryNote =
    `No dutiable cargo loaded. Kirkwood transit duty (${KIRKWOOD_TRANSIT_DUTY_PERMILLE / 10}%, ${KIRKWOOD_TRANSIT_FLOOR_MINOR / 100}cr floor under Republic hold) and Isidis ${ISIDIS_IMPORT_DUTY_PERMILLE / 10}% Belt import duty are currently 0.00cr.`;

  if (restrictedStatus !== "clear") {
    status = "restricted_risk";
    statusLabel = restrictedLabel;
    advisoryNote = `${strategicOreQty}t strategic_ore on board/locker requires Freeport prospecting license + live strategic-rock claim for public Ceres trade (private sales emit 24h reportable +law receipts). Only under Republic hold: Kirkwood transit duty ${formatMinorCreditsCompact(kirkwoodTransitDutyMinor)}, Isidis import duty ${formatMinorCreditsCompact(isidisImportDutyMinor)}.`;
  } else if (kirkwoodTransitDutyMinor > 0 || isidisImportDutyMinor > 0) {
    status = "duty_exposure";
    statusLabel = `If the Republic Holds: Kirkwood ${formatMinorCreditsCompact(kirkwoodTransitDutyMinor)} · Isidis ${formatMinorCreditsCompact(isidisImportDutyMinor)}`;
    advisoryNote = `Only under Republic hold (+territory): Kirkwood picket levies ${formatMinorCreditsCompact(kirkwoodTransitDutyMinor)} (${KIRKWOOD_TRANSIT_DUTY_PERMILLE / 10}% of ${formatMinorCreditsCompact(holdDutiableCatalogMinor)} non-store cargo, ${KIRKWOOD_TRANSIT_FLOOR_MINOR / 100}cr floor; new Co-op charters ${KIRKWOOD_REPUBLIC_COOP_SHARE_PERMILLE / 10}%), and Isidis levies ${formatMinorCreditsCompact(isidisImportDutyMinor)} (${ISIDIS_IMPORT_DUTY_PERMILLE / 10}% on ${isidisDutiableUnits}u Belt exports at sale; waived under Freeport hold).`;
  }
  if (unpricedGoods.length > 0) {
    if (status === "clear") {
      status = "duty_exposure";
      statusLabel = "Duty Not Known Here";
      advisoryNote = "";
    }
    advisoryNote = `${advisoryNote} Not counted, since they have no catalog price here: ${unpricedGoods.join(", ")}.`.trim();
  }

  return {
    rows,
    holdDutiableUnits,
    holdDutiableCatalogMinor,
    kirkwoodTransitDutyMinor,
    kirkwoodRepublicCoopSharePermille: KIRKWOOD_REPUBLIC_COOP_SHARE_PERMILLE,
    isidisDutiableUnits,
    isidisImportDutyMinor,
    strategicOreQty,
    licenseValid: lic.valid,
    licenseLabel: lic.label,
    activeClaimsCount,
    restrictedStatus,
    restrictedLabel,
    status,
    statusLabel,
    advisoryNote,
    checkTerritoryCommand: "+territory",
    checkLawCommand: "+law",
    checkLicenseCommand: "+license",
    checkClaimsCommand: "+claim",
  };
}

export type EmergencyPremiumTier = "emergency_cap" | "elevated_premium";

export interface EmergencyReachPremiumRow {
  portId: string;
  portName: string;
  goodSlug: string;
  catalogRefUnitMinor: number;
  bidUnitMinor: number;
  bidQty: number;
  premiumPermille: number;
  impliedReachRatioPermille: number;
  isEmergencyLifeSupport: boolean;
  tier: EmergencyPremiumTier;
  tierLabel: string;
  bestSourcePortId: string | null;
  bestSourcePortName: string | null;
  sourceAskUnitMinor: number | null;
  unitSpreadMinor: number;
  actionableQty: number;
  estimatedProfitMinor: number;
  planRouteCommand: string;
}

export interface EmergencyReachPremiumPlan {
  rows: EmergencyReachPremiumRow[];
  emergencyCount: number;
  elevatedCount: number;
  topOpportunity: EmergencyReachPremiumRow | null;
  status: "emergency_spike" | "elevated_reach" | "calm_sky";
  statusLabel: string;
  advisoryNote: string;
  checkChartCommand: string;
  refreshBulletinCommand: string;
}

function isEmergencyGoodAtPort(portId: string, goodSlug: string): boolean {
  if (goodSlug === "provisions") return true;
  if (portId === "titan") return false;
  return goodSlug === "volatiles" || goodSlug === "propellant";
}

export function buildEmergencyReachPremiumAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): EmergencyReachPremiumPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const localPortName = trade?.portName?.trim() || trade?.venueId?.trim() || localPortId || "Local";

  // Collect best live asks per good across all ports + local market
  const asksByGood = new Map<string, { portId: string; portName: string; askMinor: number; askQty: number }[]>();
  const addAsk = (goodSlug: string, portId: string, portName: string, askMinor: number, askQty: number) => {
    if (!goodSlug || askMinor <= 0) return;
    let list = asksByGood.get(goodSlug);
    if (!list) {
      list = [];
      asksByGood.set(goodSlug, list);
    }
    list.push({ portId, portName, askMinor, askQty: Math.max(0, Math.trunc(askQty)) });
  };

  // Collect best live bids per (portId, goodSlug)
  const bidsMap = new Map<string, { portId: string; portName: string; goodSlug: string; bidMinor: number; bidQty: number }>();
  const addBid = (goodSlug: string, portId: string, portName: string, bidMinor: number, bidQty: number) => {
    if (!goodSlug || !portId || bidMinor <= 0) return;
    const key = `${portId}::${goodSlug}`;
    const existing = bidsMap.get(key);
    if (!existing || bidMinor > existing.bidMinor) {
      bidsMap.set(key, { portId, portName, goodSlug, bidMinor, bidQty: Math.max(0, Math.trunc(bidQty)) });
    }
  };

  for (const a of trade?.asks ?? []) {
    if (a.unitPriceMinor <= 0 || a.quantity <= 0) continue;
    const slug = (a.goodId || "").trim().toLowerCase().replace(/^tacsim:/, "");
    addAsk(slug, localPortId || "local", localPortName, a.unitPriceMinor, a.quantity);
  }
  for (const b of trade?.bids ?? []) {
    if (b.funded === false || b.unitPriceMinor <= 0) continue;
    const slug = (b.goodId || "").trim().toLowerCase().replace(/^tacsim:/, "");
    addBid(slug, localPortId || "local", localPortName, b.unitPriceMinor, b.quantity);
  }

  const byGood = trade?.marketBulletins?.byGood;
  if (byGood) {
    for (const [rawGood, quotes] of Object.entries(byGood)) {
      const slug = rawGood.trim().toLowerCase().replace(/^tacsim:/, "");
      if (!slug || !quotes) continue;
      for (const q of quotes) {
        const pid = normalizeSpreadPortKey(q.portId || q.venue, q.portName);
        const pname = (q.portName || q.portId || q.venue || pid).trim();
        if (q.bestAskMinor && q.bestAskMinor > 0) {
          addAsk(slug, pid, pname, q.bestAskMinor, q.askQty);
        }
        if (q.bestBidMinor && q.bestBidMinor > 0) {
          addBid(slug, pid, pname, q.bestBidMinor, q.bidQty);
        }
      }
    }
  }

  const rows: EmergencyReachPremiumRow[] = [];
  let emergencyCount = 0;
  let elevatedCount = 0;

  for (const bid of bidsMap.values()) {
    const refMinor = refPriceMinor(bid.goodSlug);
    if (!refMinor || refMinor <= 0 || bid.bidMinor <= refMinor) continue;
    const premiumPermille = Math.floor(((bid.bidMinor - refMinor) * 1000) / refMinor);
    if (premiumPermille < 100) continue; // Only surface >= +10% reach/scarcity premiums

    const isEmergency = isEmergencyGoodAtPort(bid.portId, bid.goodSlug);
    const isCap = (isEmergency && premiumPermille >= 450) || premiumPermille >= REACH_PREMIUM_CAP_PERMILLE;
    const tier: EmergencyPremiumTier = isCap ? "emergency_cap" : "elevated_premium";
    if (tier === "emergency_cap") emergencyCount += 1;
    else elevatedCount += 1;

    // Invert premium‰ = min(500, 300 * (now/median - 1)) -> implied reach ratio in permille
    const impliedReachRatioPermille =
      isEmergency && isCap
        ? Math.max(EMERGENCY_REACH_RATIO_PERMILLE, 1000 + Math.ceil((Math.min(premiumPermille, REACH_PREMIUM_CAP_PERMILLE) * 1000) / REACH_PREMIUM_K_PERMILLE))
        : 1000 + Math.ceil((Math.min(premiumPermille, REACH_PREMIUM_CAP_PERMILLE) * 1000) / REACH_PREMIUM_K_PERMILLE);

    // Find cheapest supplier ask at another port (prefer non-same port)
    const candidateAsks = asksByGood.get(bid.goodSlug) ?? [];
    let bestSrc: { portId: string; portName: string; askMinor: number; askQty: number } | null = null;
    for (const c of candidateAsks) {
      if (c.portId === bid.portId) continue;
      if (!bestSrc || c.askMinor < bestSrc.askMinor) bestSrc = c;
    }

    const unitSpreadMinor = bestSrc ? bid.bidMinor - bestSrc.askMinor : bid.bidMinor - refMinor;
    const askCap = bestSrc ? bestSrc.askQty : EMERGENCY_BID_INTAKE_UNITS;
    const actionableQty = Math.min(bid.bidQty, askCap, EMERGENCY_BID_INTAKE_UNITS);
    const estimatedProfitMinor = unitSpreadMinor > 0 ? unitSpreadMinor * actionableQty : 0;

    const planRouteCommand = planTo(trade, bid.portId);

    const pctLabel = `+${Math.round(premiumPermille / 10)}%`;
    const tierLabel = tier === "emergency_cap" ? `Emergency Cap (${pctLabel})` : `Reach Premium (${pctLabel})`;

    rows.push({
      portId: bid.portId,
      portName: bid.portName,
      goodSlug: bid.goodSlug,
      catalogRefUnitMinor: refMinor,
      bidUnitMinor: bid.bidMinor,
      bidQty: bid.bidQty,
      premiumPermille,
      impliedReachRatioPermille,
      isEmergencyLifeSupport: isEmergency,
      tier,
      tierLabel,
      bestSourcePortId: bestSrc ? bestSrc.portId : null,
      bestSourcePortName: bestSrc ? bestSrc.portName : null,
      sourceAskUnitMinor: bestSrc ? bestSrc.askMinor : null,
      unitSpreadMinor,
      actionableQty,
      estimatedProfitMinor,
      planRouteCommand,
    });
  }

  rows.sort((a, b) => {
    if (a.tier !== b.tier) return a.tier === "emergency_cap" ? -1 : 1;
    if (b.premiumPermille !== a.premiumPermille) return b.premiumPermille - a.premiumPermille;
    if (b.estimatedProfitMinor !== a.estimatedProfitMinor) return b.estimatedProfitMinor - a.estimatedProfitMinor;
    const pCmp = a.portId.localeCompare(b.portId);
    if (pCmp !== 0) return pCmp;
    return a.goodSlug.localeCompare(b.goodSlug);
  });

  const top = rows[0] ?? null;
  let status: EmergencyReachPremiumPlan["status"] = "calm_sky";
  let statusLabel = "Calm Sky (No Spikes)";
  let advisoryNote =
    `No ports currently pay >= +10% orbital reach premiums. At >= ${EMERGENCY_REACH_RATIO_PERMILLE / 1000}x median transit, emergency ${EMERGENCY_BID_INTAKE_UNITS}u bids activate at +${REACH_PREMIUM_CAP_PERMILLE / 10}% cap (Provisions ${capPriceCr("provisions")}cr, Propellant ${capPriceCr("propellant")}cr, Volatiles ${capPriceCr("volatiles")}cr).`;

  if (top) {
    const srcText = top.bestSourcePortName ? ` from ${top.bestSourcePortName}` : "";
    if (emergencyCount > 0) {
      status = "emergency_spike";
      statusLabel = `${emergencyCount} Emergency Spike(s)`;
      advisoryNote = `${top.portName} paying ${formatMinorCreditsCompact(top.bidUnitMinor)} for ${top.goodSlug} (${top.tierLabel}, ~${(top.impliedReachRatioPermille / 1000).toFixed(1)}x reach) — haul ${top.actionableQty}u${srcText} for ~${formatMinorCreditsCompact(top.estimatedProfitMinor)}.`;
    } else {
      status = "elevated_reach";
      statusLabel = `${elevatedCount} Elevated Premium(s)`;
      advisoryNote = `${top.portName} bidding ${formatMinorCreditsCompact(top.bidUnitMinor)} for ${top.goodSlug} (${top.tierLabel}) — ${top.actionableQty}u${srcText} nets ~${formatMinorCreditsCompact(top.estimatedProfitMinor)}.`;
    }
  }

  return {
    rows,
    emergencyCount,
    elevatedCount,
    topOpportunity: top,
    status,
    statusLabel,
    advisoryNote,
    checkChartCommand: "+chart",
    refreshBulletinCommand: "+market",
  };
}

// ── Wave PQ: Vendor Mill Ore Intake Saturation Tracker + Space Hull Ordnance & Defensive Screen Readiness Planner ──

interface VendorOreIntakeSpec {
  oreSlug: GoodId;
  label: string;
  vendorName: string;
  capTonnes: number;
  refreshPerIcDay: number;
  baseBidMinor: number;
  millIntoGood: string;
  millBatchTonnes: number;
  millMaxPerIcDay: number;
  worksRecipeId: string;
  worksOutputGood: GoodId | "";
  worksOrePerBatch: number;
  worksOutPerBatch: number;
  worksWu: number;
}

/** The ore that the houses of Ceres buy, how fast their intake comes back, and what they mill it into. */
const WAVE_PQ_VENDOR_ORE_SPECS: readonly VendorOreIntakeSpec[] = SHIPPED_MINING_ORES.map((ore) => {
  const oreSlug = ore.oreGood as GoodId;
  const bid = postedBid("ceres", oreSlug)!;
  const mill = PORTS.ceres.mills.find((row) => row.takes === oreSlug);
  return {
    oreSlug,
    label: ore.label,
    vendorName: bid.org === "occator" ? "Occator" : bid.buyer,
    capTonnes: bid.cap,
    refreshPerIcDay: bid.per_ic_day,
    baseBidMinor: bid.price_minor,
    millIntoGood: mill?.makes ?? "",
    millBatchTonnes: mill?.batch_t ?? 0,
    millMaxPerIcDay: mill?.per_ic_day ?? 0,
    worksRecipeId: ore.refineRecipeId ?? "",
    worksOutputGood: (ore.refineOutGood as GoodId | null) ?? "",
    worksOrePerBatch: ore.refineInQty,
    worksOutPerBatch: ore.refineOutQty,
    worksWu: ore.refineRecipeId ? RECIPES[ore.refineRecipeId as RecipeId].work_units : 0,
  };
});

export type OreIntakeRowVerdict =
  | "overflow_blocked"
  | "intake_saturated"
  | "refine_beats_bid"
  | "intake_open"
  | "sold_elsewhere";

export interface VendorOreIntakeRow {
  oreSlug: string;
  label: string;
  vendorName: string;
  capTonnes: number;
  refreshPerIcDay: number;
  hasLiveBid: boolean;
  liveBidQty: number;
  liveBidUnitMinor: number;
  intakeRemainingPct: number;
  daysToRefillFull: number;
  playerHeldQty: number;
  dumpableNowQty: number;
  overflowQty: number;
  daysWaitForOverflow: number;
  millIntoGood: string;
  worksRecipeId: string;
  worksRefinedValuePerOreMinor: number;
  refinePremiumPerOreMinor: number;
  verdict: OreIntakeRowVerdict;
  verdictLabel: string;
  depthCommand: string;
  worksQuoteCommand: string;
}

export interface VendorOreIntakeSaturationPlan {
  rows: VendorOreIntakeRow[];
  overflowCount: number;
  saturatedCount: number;
  totalPlayerOreTonnes: number;
  totalOverflowTonnes: number;
  topAttentionRow: VendorOreIntakeRow | null;
  status: "overflow_blocked" | "intake_tight" | "intake_open" | "sold_elsewhere";
  statusLabel: string;
  advisoryNote: string;
  checkVendorsCommand: string;
}

/** An ore's row where the Ceres board is not read: the best bid that is known, and where it is. */
function oreSoldElsewhere(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  spec: VendorOreIntakeSpec,
  held: number,
): VendorOreIntakeRow {
  const bid = resolveGoodBestBidMinorWithRef(trade, spec.oreSlug, Math.max(1, held));
  return {
    oreSlug: spec.oreSlug,
    label: spec.label,
    vendorName: bid.isLive ? bid.portName : "",
    capTonnes: 0,
    refreshPerIcDay: 0,
    hasLiveBid: bid.isLive,
    liveBidQty: bid.isLive ? bid.bidQty : 0,
    liveBidUnitMinor: bid.isLive ? bid.bidMinor : 0,
    intakeRemainingPct: 0,
    daysToRefillFull: 0,
    playerHeldQty: held,
    dumpableNowQty: 0,
    overflowQty: 0,
    daysWaitForOverflow: 0,
    millIntoGood: spec.millIntoGood,
    worksRecipeId: spec.worksRecipeId,
    worksRefinedValuePerOreMinor: 0,
    refinePremiumPerOreMinor: 0,
    verdict: "sold_elsewhere",
    verdictLabel: bid.isLive
      ? `${bid.portName} pays ${formatMinorCreditsCompact(bid.bidMinor)}/t for ${bid.bidQty}t`
      : "no bid is known",
    depthCommand: formatMarketDepthCommand(spec.oreSlug, venueNamed(bid.portName)?.id),
    worksQuoteCommand: spec.worksRecipeId ? `+works/quote ${spec.worksRecipeId}` : "",
  };
}

export function buildVendorOreIntakeSaturationAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): VendorOreIntakeSaturationPlan {
  const heldOre = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) heldOre.set(s, (heldOre.get(s) ?? 0) + q);
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) heldOre.set(s, (heldOre.get(s) ?? 0) + q);
  }

  const liveBidQtyMap = new Map<string, number>();
  const liveBidPriceMap = new Map<string, number>();
  for (const b of trade?.bids ?? []) {
    if (b.funded === false || b.unitPriceMinor <= 0 || b.quantity <= 0) continue;
    const s = (b.goodId || "").trim().toLowerCase().replace(/^tacsim:/, "");
    if (!s) continue;
    liveBidQtyMap.set(s, (liveBidQtyMap.get(s) ?? 0) + Math.trunc(b.quantity));
    if (!liveBidPriceMap.has(s) || b.unitPriceMinor > liveBidPriceMap.get(s)!) {
      liveBidPriceMap.set(s, b.unitPriceMinor);
    }
  }

  // The specs are the Ceres buyers. A missing bid is a full intake of theirs only where their board is read: at that
  // exchange, and not at another port nor in a ship docked at Ceres (53a B-068).
  const atCeres = resolveCanonicalVenuePortId(trade?.venueId) === "ceres";
  const rows: VendorOreIntakeRow[] = [];
  let overflowCount = 0;
  let saturatedCount = 0;
  let totalPlayerOreTonnes = 0;
  let totalOverflowTonnes = 0;

  for (const spec of WAVE_PQ_VENDOR_ORE_SPECS) {
    const liveQty = liveBidQtyMap.get(spec.oreSlug) ?? 0;
    const hasLiveBid = liveQty > 0;
    const liveUnit = liveBidPriceMap.get(spec.oreSlug) ?? spec.baseBidMinor;
    const held = heldOre.get(spec.oreSlug) ?? 0;
    totalPlayerOreTonnes += held;
    if (!atCeres) {
      rows.push(oreSoldElsewhere(trade, spec, held));
      continue;
    }

    const remainingPct = hasLiveBid ? Math.min(100, Math.round((liveQty * 100) / spec.capTonnes)) : 0;
    const daysToRefillFull =
      liveQty < spec.capTonnes ? Math.ceil((spec.capTonnes - liveQty) / spec.refreshPerIcDay) : 0;
    const dumpableNowQty = hasLiveBid ? Math.min(held, liveQty) : 0;
    const overflowQty = hasLiveBid ? Math.max(0, held - liveQty) : held;
    const daysWaitForOverflow = overflowQty > 0 ? Math.ceil(overflowQty / spec.refreshPerIcDay) : 0;
    totalOverflowTonnes += overflowQty;

    let worksRefinedPerOre = 0;
    let refinePremPerOre = 0;
    if (spec.worksOutputGood && spec.worksOrePerBatch > 0) {
      const outBid = resolveGoodBestBidMinorWithRef(trade, spec.worksOutputGood, spec.worksOutPerBatch);
      worksRefinedPerOre = Math.floor(
        (outBid.bidMinor * Math.min(spec.worksOutPerBatch, outBid.bidQty)) / spec.worksOrePerBatch,
      );
      refinePremPerOre = worksRefinedPerOre - liveUnit;
    }

    let verdict: OreIntakeRowVerdict = "intake_open";
    let verdictLabel = `Open (${liveQty}/${spec.capTonnes}t)`;
    if (held > 0 && overflowQty > 0) {
      verdict = "overflow_blocked";
      verdictLabel = `Overflow +${overflowQty}t (${daysWaitForOverflow}d wait)`;
      overflowCount += 1;
    } else if (!hasLiveBid || remainingPct < 25) {
      verdict = "intake_saturated";
      verdictLabel = hasLiveBid ? `Tight (${liveQty}/${spec.capTonnes}t)` : `Saturated (0/${spec.capTonnes}t)`;
      saturatedCount += 1;
    } else if (spec.worksRecipeId && refinePremPerOre > 0) {
      verdict = "refine_beats_bid";
      verdictLabel = `Works ${formatMinorCreditsCompact(refinePremPerOre)}/t ${BEFORE_WORKS_FEE}`;
    }

    rows.push({
      oreSlug: spec.oreSlug,
      label: spec.label,
      vendorName: spec.vendorName,
      capTonnes: spec.capTonnes,
      refreshPerIcDay: spec.refreshPerIcDay,
      hasLiveBid,
      liveBidQty: liveQty,
      liveBidUnitMinor: liveUnit,
      intakeRemainingPct: remainingPct,
      daysToRefillFull,
      playerHeldQty: held,
      dumpableNowQty,
      overflowQty,
      daysWaitForOverflow,
      millIntoGood: spec.millIntoGood,
      worksRecipeId: spec.worksRecipeId,
      worksRefinedValuePerOreMinor: worksRefinedPerOre,
      refinePremiumPerOreMinor: refinePremPerOre,
      verdict,
      verdictLabel,
      depthCommand: `+market/depth tacsim:${spec.oreSlug}`,
      worksQuoteCommand: spec.worksRecipeId ? `+works/quote ${spec.worksRecipeId}` : "",
    });
  }

  if (!atCeres) {
    const top = [...rows].sort((a, b) => b.playerHeldQty * b.liveBidUnitMinor - a.playerHeldQty * a.liveBidUnitMinor)[0]!;
    return {
      rows,
      overflowCount,
      saturatedCount,
      totalPlayerOreTonnes,
      totalOverflowTonnes,
      topAttentionRow: top,
      status: "sold_elsewhere",
      statusLabel: totalPlayerOreTonnes > 0 ? `${totalPlayerOreTonnes}t Ore Aboard` : "Best Known Ore Bids",
      advisoryNote: rows
        .filter((r) => totalPlayerOreTonnes === 0 || r.playerHeldQty > 0)
        .map((r) => `${r.playerHeldQty > 0 ? `${r.playerHeldQty}t ` : ""}${r.label}: ${r.verdictLabel}.`)
        .join(" "),
      checkVendorsCommand: "+market/vendors",
    };
  }

  const priorityRank = (v: OreIntakeRowVerdict): number =>
    v === "overflow_blocked" ? 0 : v === "intake_saturated" ? 1 : v === "refine_beats_bid" ? 2 : 3;

  const sortedByAttention = [...rows].sort((a, b) => {
    const pDiff = priorityRank(a.verdict) - priorityRank(b.verdict);
    if (pDiff !== 0) return pDiff;
    if (b.overflowQty !== a.overflowQty) return b.overflowQty - a.overflowQty;
    if (b.refinePremiumPerOreMinor !== a.refinePremiumPerOreMinor) {
      return b.refinePremiumPerOreMinor - a.refinePremiumPerOreMinor;
    }
    return a.oreSlug.localeCompare(b.oreSlug);
  });

  const topAttention = sortedByAttention[0] ?? null;
  let status: VendorOreIntakeSaturationPlan["status"] = "intake_open";
  let statusLabel = "Intake Open";
  let advisoryNote =
    `Ceres Exchange & Occator ore bid quotas are open (${WAVE_PQ_VENDOR_ORE_SPECS.map((spec) => `${spec.label.toLowerCase()} ${spec.refreshPerIcDay}t/d cap ${spec.capTonnes}t`).join(", ")}).`;

  if (overflowCount > 0 && topAttention) {
    status = "overflow_blocked";
    statusLabel = `Overflow ${totalOverflowTonnes}t (${overflowCount} ore)`;
    const refineHint = topAttention.worksRecipeId
      ? ` — refine excess via ${topAttention.worksQuoteCommand} instead of waiting ${topAttention.daysWaitForOverflow} IC day(s).`
      : ` — wait ${topAttention.daysWaitForOverflow} IC day(s) for +${topAttention.refreshPerIcDay}t/d refresh or post a personal ask.`;
    advisoryNote = `Holding ${topAttention.playerHeldQty}t ${topAttention.oreSlug} vs ${topAttention.liveBidQty}/${topAttention.capTonnes}t live bid intake (+${topAttention.overflowQty}t excess)${refineHint}`;
  } else if (saturatedCount > 0 && topAttention) {
    status = "intake_tight";
    statusLabel = `${saturatedCount} Ore Quota Tight`;
    const refineHint = topAttention.worksRecipeId
      ? ` or self-refine (${topAttention.worksQuoteCommand})`
      : "";
    advisoryNote = `${topAttention.label} bid intake is down to ${topAttention.liveBidQty}/${topAttention.capTonnes}t (${topAttention.intakeRemainingPct}%, +${topAttention.refreshPerIcDay}t/IC day) — check depth${refineHint}.`;
  } else if (topAttention && topAttention.verdict === "refine_beats_bid") {
    statusLabel = `Works ${formatMinorCreditsCompact(topAttention.refinePremiumPerOreMinor)}/t ${BEFORE_WORKS_FEE}`;
    advisoryNote = `All ore bids are open, and Works refining ${topAttention.oreSlug} -> ${topAttention.worksRecipeId} yields ${formatMinorCreditsCompact(topAttention.refinePremiumPerOreMinor)}/t over raw Exchange bids ${BEFORE_WORKS_FEE}.`;
  }

  return {
    rows,
    overflowCount,
    saturatedCount,
    totalPlayerOreTonnes,
    totalOverflowTonnes,
    topAttentionRow: topAttention,
    status,
    statusLabel,
    advisoryNote,
    checkVendorsCommand: "+market/vendors",
  };
}

/** The boxes that fill a fit's rotary magazines. */
const pdBoxes = (fitId: keyof typeof SPACE_FITS): number =>
  Math.ceil(SPACE_FITS[fitId].pd_rounds / GOODS.pd_box.rounds_per_unit!);

interface SpaceFitOrdnanceSpec {
  fitId: string;
  label: string;
  rotaryCount: number;
  pdcRoundsCap: number;
  fullPdBoxes: number;
  fullSpinalRounds: number;
  fullTorpedoes: number;
  decoysCap: number;
  laserCount: number;
  defaultDefenseLasers: number;
  screenStopsLoneSalvoDefault: boolean;
}

/** The fits a captain may fly or meet. Whether a screen stops a lone salvo is what the simulator's runs of it showed. */
const WAVE_PQ_SPACE_FIT_SPECS: Readonly<Record<string, SpaceFitOrdnanceSpec>> = Object.fromEntries(
  (
    [
      ["dray", "Dray Bulk Hauler", false],
      ["dray_p", "Dray-P Prospector", false],
      ["corvette", "Republic Customs Corvette", true],
      ["raider_heavy", "Belt Raider", true],
      ["halcyon", "Halcyon Cruiser", true],
    ] as const
  ).map(([fitId, label, screenStopsLoneSalvoDefault]) => {
    const fit = SPACE_FITS[fitId];
    return [
      fitId,
      {
        fitId,
        label,
        rotaryCount: fit.pd_mounts,
        pdcRoundsCap: fit.pd_rounds,
        fullPdBoxes: pdBoxes(fitId),
        fullSpinalRounds: fit.spinal_rounds,
        fullTorpedoes: fit.torpedoes,
        decoysCap: fit.decoys,
        laserCount: fit.lasers,
        defaultDefenseLasers: fit.defending_lasers,
        screenStopsLoneSalvoDefault,
      },
    ];
  }),
);

type SpaceOrdnanceGood = "pd_box" | "spinal_round" | "torpedo";

const ordnanceBatch = (id: SpaceOrdnanceGood, label: string) => ({
  batchUnits: RECIPES[id].output_qty,
  wu: RECIPES[id].work_units,
  label,
});
const SPACE_ORDNANCE_BATCHES: Readonly<Record<SpaceOrdnanceGood, { batchUnits: number; wu: number; label: string }>> = {
  pd_box: ordnanceBatch("pd_box", `PD Rotary Boxes (${GOODS.pd_box.rounds_per_unit} rds)`),
  spinal_round: ordnanceBatch("spinal_round", "Spinal Gun Rounds"),
  torpedo: ordnanceBatch("torpedo", "Strike Torpedoes"),
};

export interface SpaceOrdnanceLineRow {
  goodSlug: string;
  label: string;
  fullLoadUnits: number;
  stowedUnits: number;
  missingUnits: number;
  missingBuyCostMinor: number;
  worksBatchUnits: number;
  worksBatchWu: number;
  worksBatchInputMinor: number;
  buyPreviewCommand: string;
  worksQuoteCommand: string;
}

export interface SpaceOrdnanceReadinessPlan {
  fitId: string;
  fitLabel: string;
  rotaryCount: number;
  pdcRoundsCap: number;
  decoysCap: number;
  screenStopsLoneSalvoDefault: boolean;
  screenAdvisory: string;
  lines: SpaceOrdnanceLineRow[];
  fullReloadBuyCostMinor: number;
  missingReloadBuyCostMinor: number;
  reloadCoveragePct: number;
  status: "reload_ready" | "restock_needed" | "hauler_screen_warn";
  statusLabel: string;
  advisoryNote: string;
  inspectBayCommand: string;
  topBuyPreviewCommand: string;
  topCraftQuoteCommand: string;
}

export function buildSpaceOrdnanceReadinessAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SpaceOrdnanceReadinessPlan {
  const fit = WAVE_PQ_SPACE_FIT_SPECS[shipUnitKey(trade)] ?? WAVE_PQ_SPACE_FIT_SPECS.dray!;

  const stowed = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }

  // The three recipes take the same goods.
  const sharedBatchInputMinor = batchInputCost(trade, "pd_box");

  const reqEntries: { slug: SpaceOrdnanceGood; fullUnits: number }[] = [
    { slug: "pd_box", fullUnits: fit.fullPdBoxes },
    { slug: "spinal_round", fullUnits: fit.fullSpinalRounds },
    { slug: "torpedo", fullUnits: fit.fullTorpedoes },
  ];

  const lines: SpaceOrdnanceLineRow[] = [];
  let fullReloadBuyCostMinor = 0;
  let missingReloadBuyCostMinor = 0;
  let totalReqUnits = 0;
  let totalCoveredUnits = 0;

  for (const req of reqEntries) {
    if (req.fullUnits <= 0) continue;
    const meta = SPACE_ORDNANCE_BATCHES[req.slug];
    const have = stowed.get(req.slug) ?? 0;
    const missing = Math.max(0, req.fullUnits - have);
    const fullCost = costOfNeed(trade, req.slug, req.fullUnits);
    const missCost = costOfNeed(trade, req.slug, missing);

    fullReloadBuyCostMinor += fullCost;
    missingReloadBuyCostMinor += missCost;
    totalReqUnits += req.fullUnits;
    totalCoveredUnits += Math.min(have, req.fullUnits);

    lines.push({
      goodSlug: req.slug,
      label: meta.label,
      fullLoadUnits: req.fullUnits,
      stowedUnits: have,
      missingUnits: missing,
      missingBuyCostMinor: missCost,
      worksBatchUnits: meta.batchUnits,
      worksBatchWu: meta.wu,
      worksBatchInputMinor: sharedBatchInputMinor,
      buyPreviewCommand: missing > 0 ? `+market/buy ${req.slug} ${missing}` : "",
      worksQuoteCommand: `+works/quote ${req.slug}`,
    });
  }

  const reloadCoveragePct = totalReqUnits > 0 ? Math.round((totalCoveredUnits * 100) / totalReqUnits) : 100;
  const topMissing = [...lines].sort((a, b) => b.missingBuyCostMinor - a.missingBuyCostMinor).find((l) => l.missingUnits > 0) ?? null;
  const topCraftLine = topMissing ?? lines[0] ?? null;

  const screenAdvisory = fit.screenStopsLoneSalvoDefault
    ? fit.fitId === "halcyon"
      ? `${fit.rotaryCount}x rotary PDCs (${fit.pdcRoundsCap.toLocaleString("en-US")} rds) stop a lone 2-torpedo salvo with both lasers in offense.`
      : `Warship screen (${fit.defaultDefenseLasers} defense laser + ${fit.rotaryCount}x ${(fit.pdcRoundsCap / fit.rotaryCount).toLocaleString("en-US")}-rd rotaries) stops a lone 2-torpedo salvo.`
    : `Hauler screen warning: ${fit.rotaryCount}x ${(fit.pdcRoundsCap / fit.rotaryCount).toLocaleString("en-US")}-rd rotaries alone leak 1 of 2 torpedoes in a salvo — switch 1 laser to defense (${SPACE_MOUNTS.laser.defence_range_m / 1000} km) in hostile corridors.`;

  let status: SpaceOrdnanceReadinessPlan["status"] = "reload_ready";
  let statusLabel = "Reload Stowed (100%)";
  let advisoryNote = `${fit.label} full reload (${formatMinorCreditsCompact(fullReloadBuyCostMinor)}) stowed. ${screenAdvisory}`;

  if (missingReloadBuyCostMinor > 0 && topMissing) {
    status = "restock_needed";
    statusLabel = `Restock ${formatMinorCreditsCompact(missingReloadBuyCostMinor)} (${reloadCoveragePct}%)`;
    advisoryNote = `${fit.label} missing ${topMissing.missingUnits} ${topMissing.goodSlug} (${formatMinorCreditsCompact(missingReloadBuyCostMinor)} to buy full reload; Works batch of ${topMissing.worksBatchUnits} inputs ${formatMinorCreditsCompact(topMissing.worksBatchInputMinor)}, ${BEFORE_WORKS_FEE}). ${screenAdvisory}`;
  } else if (!fit.screenStopsLoneSalvoDefault) {
    status = "hauler_screen_warn";
    statusLabel = `Screen Alert (${reloadCoveragePct}% Reload)`;
    advisoryNote = `${fit.label} PD reload stowed (${fit.fullPdBoxes} boxes / ${fit.pdcRoundsCap} rds). ${screenAdvisory}`;
  }

  return {
    fitId: fit.fitId,
    fitLabel: fit.label,
    rotaryCount: fit.rotaryCount,
    pdcRoundsCap: fit.pdcRoundsCap,
    decoysCap: fit.decoysCap,
    screenStopsLoneSalvoDefault: fit.screenStopsLoneSalvoDefault,
    screenAdvisory,
    lines,
    fullReloadBuyCostMinor,
    missingReloadBuyCostMinor,
    reloadCoveragePct,
    status,
    statusLabel,
    advisoryNote,
    inspectBayCommand: "+bay ship",
    topBuyPreviewCommand: topMissing ? topMissing.buyPreviewCommand : "",
    topCraftQuoteCommand: topCraftLine ? topCraftLine.worksQuoteCommand : "+works/quote pd_box",
  };
}

// ── Wave PR: Orbital Asteroid Cluster Mining & Bloom-Heat Yield Planner + Refit Power-Plant & Mind Core Budget Matrix ──

const ORBITAL_DRAY_P_HOLD_TONNES = tonnes(UNITS.dray_p.cargo_kg);
const ORBITAL_LASER_CYCLE_SECS = CONSTANTS.mining_laser_ic_secs;
const ORBITAL_LASER_YIELD_TONNES = CONSTANTS.mining_laser_t;
const ORBITAL_LASER_BASE_HEAT = CONSTANTS.mining_laser_heat;
const ORBITAL_FRONTIER_BLOOM_HEAT = CONSTANTS.mining_laser_frontier_heat;
const ORBITAL_MAX_COLLECTOR_DRONES = CONSTANTS.max_collector_drones;

interface OrbitalClusterSpec {
  id: string;
  label: string;
  zone: "Core" | "Frontier";
  anchorBody: string;
  rockCount: number;
  spectralSummary: string;
  bestOreSlug: GoodId;
  hasMTypeStrategic: boolean;
  hasOpenStrategicRock: boolean;
  syndicateClaimedRocks: number;
}

const WAVE_PR_ORBITAL_CLUSTERS: readonly OrbitalClusterSpec[] = CLUSTERS.map((cluster) => {
  const { rocks } = cluster;
  const isM = (rock: (typeof rocks)[number]): boolean => rock.spectral === "M-TYPE";
  const held = rocks.filter((rock) => rock.tenure === "held");
  const all = rocks.every((rock) => rock.tenure === rocks[0]!.tenure);
  const letters = rocks.map((rock) => {
    const tenure = all ? "" : rock.tenure === "held" ? "(Syn)" : `(${rock.tenure})`;
    return `${rock.letter}:${rock.spectral[0]}${tenure}`;
  });
  const tail = !all ? "" : rocks[0]!.tenure === "commons" ? " (commons)" : " (all open)";
  return {
    id: cluster.id,
    label: cluster.label,
    zone: cluster.zone as "Core" | "Frontier",
    anchorBody: cluster.anchor_body,
    rockCount: rocks.length,
    spectralSummary: letters.join(" ") + tail,
    // Only a rock of type M holds strategic ore, and one of type S metal ore.
    bestOreSlug: rocks.some(isM) ? "strategic_ore" : "metal_ore",
    hasMTypeStrategic: rocks.some(isM),
    hasOpenStrategicRock: rocks.some((rock) => isM(rock) && rock.tenure !== "held"),
    syndicateClaimedRocks: held.length,
  };
});

export interface OrbitalClusterMiningRow {
  clusterId: string;
  label: string;
  zone: "Core" | "Frontier";
  anchorBody: string;
  rockCount: number;
  spectralSummary: string;
  bestOreSlug: string;
  bestOreBidMinor: number;
  hasMTypeStrategic: boolean;
  hasOpenStrategicRock: boolean;
  syndicateClaimedRocks: number;
  heatPerCycleClaimed: number;
  heatPerCycleUnclaimed: number;
  holdCapacityTonnes: number;
  /** How much of a hold the best bid takes, or null when no bid is in view (53a B-238). */
  bidTakesTonnes: number | null;
  laserCyclesToFill: number;
  laserIcMinutesToFill: number;
  /** What the best bid pays for a hold, or 0 when no bid is in view. */
  fullHoldGrossMinor: number;
  creditsPerIcHourMinor: number;
  autopilotCommand: string;
}

export interface OrbitalClusterMiningPlan {
  rows: OrbitalClusterMiningRow[];
  isProspectorHull: boolean;
  maxCollectorDrones: number;
  bestStrategicCluster: OrbitalClusterMiningRow | null;
  safestCoreCluster: OrbitalClusterMiningRow | null;
  status: "prospector_ready" | "need_dray_p_refit";
  statusLabel: string;
  advisoryNote: string;
  mineStatusCommand: string;
  minePingCommand: string;
  topAutopilotCommand: string;
}

export function buildOrbitalClusterMiningPlanner(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): OrbitalClusterMiningPlan {
  const isProspectorHull = shipUnitKey(trade) === "dray_p";

  const laserCyclesToFill = Math.ceil(ORBITAL_DRAY_P_HOLD_TONNES / ORBITAL_LASER_YIELD_TONNES); // 22 cycles
  const laserIcMinutesToFill = Math.ceil((laserCyclesToFill * ORBITAL_LASER_CYCLE_SECS) / 60); // 22 min

  const rows: OrbitalClusterMiningRow[] = WAVE_PR_ORBITAL_CLUSTERS.map((spec) => {
    const { bidMinor, bidQty, isLive } = resolveGoodBestBidMinorWithRef(trade, spec.bestOreSlug, ORBITAL_DRAY_P_HOLD_TONNES);
    const bidTakesTonnes = isLive ? Math.min(ORBITAL_DRAY_P_HOLD_TONNES, bidQty) : null;
    const fullHoldGrossMinor = (bidTakesTonnes ?? 0) * bidMinor;
    const creditsPerIcHourMinor = Math.floor((fullHoldGrossMinor * 60) / Math.max(1, laserIcMinutesToFill));
    const heatClaimed = ORBITAL_LASER_BASE_HEAT;
    const heatUnclaimed =
      spec.zone === "Frontier" ? ORBITAL_LASER_BASE_HEAT + ORBITAL_FRONTIER_BLOOM_HEAT : ORBITAL_LASER_BASE_HEAT;

    return {
      clusterId: spec.id,
      label: spec.label,
      zone: spec.zone,
      anchorBody: spec.anchorBody,
      rockCount: spec.rockCount,
      spectralSummary: spec.spectralSummary,
      bestOreSlug: spec.bestOreSlug,
      bestOreBidMinor: bidMinor,
      hasMTypeStrategic: spec.hasMTypeStrategic,
      hasOpenStrategicRock: spec.hasOpenStrategicRock,
      syndicateClaimedRocks: spec.syndicateClaimedRocks,
      heatPerCycleClaimed: heatClaimed,
      heatPerCycleUnclaimed: heatUnclaimed,
      holdCapacityTonnes: ORBITAL_DRAY_P_HOLD_TONNES,
      bidTakesTonnes,
      laserCyclesToFill,
      laserIcMinutesToFill,
      fullHoldGrossMinor,
      creditsPerIcHourMinor,
      autopilotCommand: `+helm/autopilot ${spec.id}`,
    };
  });

  rows.sort((a, b) => {
    if (a.hasOpenStrategicRock !== b.hasOpenStrategicRock) return a.hasOpenStrategicRock ? -1 : 1;
    if (b.fullHoldGrossMinor !== a.fullHoldGrossMinor) return b.fullHoldGrossMinor - a.fullHoldGrossMinor;
    if (a.syndicateClaimedRocks !== b.syndicateClaimedRocks) return a.syndicateClaimedRocks - b.syndicateClaimedRocks;
    return a.clusterId.localeCompare(b.clusterId);
  });

  const bestStrategicCluster = rows.find((r) => r.hasOpenStrategicRock) ?? rows[0] ?? null;
  const safestCoreCluster = rows.find((r) => r.zone === "Core") ?? null;

  const status: OrbitalClusterMiningPlan["status"] = isProspectorHull ? "prospector_ready" : "need_dray_p_refit";
  const statusLabel = isProspectorHull
    ? `Dray-P Ready (${ORBITAL_DRAY_P_HOLD_TONNES}t · ${ORBITAL_MAX_COLLECTOR_DRONES} Drones)`
    : "Refit to Dray-P for Ore";
  const topTarget = bestStrategicCluster ?? safestCoreCluster;
  const orePrice = `${topTarget?.bidTakesTonnes === null ? "reference price " : ""}${formatMinorCreditsCompact(topTarget?.bestOreBidMinor ?? GOODS.strategic_ore.reference_minor)}/t`;
  const oreSale =
    topTarget && topTarget.bidTakesTonnes !== null
      ? `the best bid takes ${topTarget.bidTakesTonnes} t for ${formatMinorCreditsCompact(topTarget.fullHoldGrossMinor)}`
      : `no bid in view, ${orePrice}`;
  const advisoryNote = isProspectorHull
    ? `Best open M-TYPE target: ${topTarget?.label ?? "Kirkwood 3:1 Gap"} Rock B (${oreSale}; ${laserCyclesToFill} laser cycles fill the ${ORBITAL_DRAY_P_HOLD_TONNES}t hold; stake before mining to avoid +${ORBITAL_FRONTIER_BLOOM_HEAT} frontier bloom heat). Name the ore, as in +mine/laser B strategic: without a name the laser and the drones take metal ore. Safe Core option: Ceres Halo (+${ORBITAL_LASER_BASE_HEAT} heat, commons).`
    : `Standard Dray holds reject raw stow.ore — refit to Dray-P (${ORBITAL_DRAY_P_HOLD_TONNES}t ore hold, ${ORBITAL_MAX_COLLECTOR_DRONES} collector drones) to mine ${topTarget?.label ?? "Kirkwood 3:1 Gap"} M-TYPE strategic ore (${orePrice}) or Ceres Halo commons.`;

  return {
    rows,
    isProspectorHull,
    maxCollectorDrones: ORBITAL_MAX_COLLECTOR_DRONES,
    bestStrategicCluster,
    safestCoreCluster,
    status,
    statusLabel,
    advisoryNote,
    mineStatusCommand: "+mine",
    minePingCommand: "+mine/ping",
    topAutopilotCommand: topTarget ? topTarget.autopilotCommand : "+helm/autopilot ceres_halo",
  };
}

interface RefitPlantSpec {
  recipeId: string;
  partId: string;
  label: string;
  massKg: number;
  retailMinor: number;
  fitsHulls: string;
  alloysQty: number;
  partsQty: number;
  carbonOreQty: number;
  outputUnits: number;
  workUnits: number;
}

const WAVE_PR_PLANT_SPECS: readonly RefitPlantSpec[] = (
  [
    ["plant_light", "Light Plant", "Prospector, Scout, Drone"],
    ["plant_vehicle", "Vehicle Plant", "Line Tank, Escort, Heavy, Carrier"],
    ["plant_walker", "Walker Plant", "Biped Mk1, Biped Mk2"],
    ["plant_hauler", "Hauler Plant", "Dray, Dray-P"],
  ] as const
).map(([recipeId, name, fitsHulls]) => {
  const { partId, massKg, referenceMinor, outputQty, workUnits } = partMade(recipeId);
  return {
    recipeId,
    partId,
    label: `${name} (${massKg < 1000 ? `${massKg} kg` : `${tonnes(massKg)} t`})`,
    massKg,
    retailMinor: referenceMinor,
    fitsHulls,
    alloysQty: inputQty(recipeId, "structural_alloys"),
    partsQty: inputQty(recipeId, "industrial_parts"),
    carbonOreQty: inputQty(recipeId, "carbon_ore"),
    outputUnits: outputQty,
    workUnits,
  };
});

export interface MindCoreTierSpec {
  coreClass: "I" | "II" | "III";
  label: string;
  thinkCadenceMs: number;
  opsPerThink: number;
  contactRows: number;
  oddsRows: number;
  conditionSlots: number;
  memoryKeys: number;
  fitsHulls: string;
}

/** What a mind may do in one think on each class of core. */
export const WAVE_PR_MIND_CORE_TIERS: readonly MindCoreTierSpec[] = (
  [
    ["I", "Doctrine Core", "Scout, Drone"],
    ["II", "Line Core", "Line Tanks, Bipeds"],
    ["III", "Command Core", "Heavy Tank"],
  ] as const
).map(([coreClass, name, fitsHulls]) => {
  const core = CORES[coreClass];
  return {
    coreClass,
    label: `${name} (Class ${coreClass})`,
    thinkCadenceMs: core.think_ms,
    opsPerThink: core.ops_per_think,
    contactRows: core.contact_rows,
    oddsRows: core.odds_rows,
    conditionSlots: core.condition_slots,
    memoryKeys: core.memory_keys,
    fitsHulls,
  };
});

export interface RefitPlantBudgetRow {
  recipeId: string;
  partId: string;
  label: string;
  massKg: number;
  fitsHulls: string;
  outputUnits: number;
  workUnits: number;
  batchInputCostMinor: number;
  unitCraftInputMinor: number;
  unitRetailMinor: number;
  unitCraftSavingsMinor: number;
  batchSavingsMinor: number;
  savingsPerWuMinor: number;
  canCraftFromStowed: boolean;
  worksQuoteCommand: string;
}

export interface RefitPlantAndCoreBudgetPlan {
  plantRows: RefitPlantBudgetRow[];
  coreTiers: readonly MindCoreTierSpec[];
  topPlantCraftRow: RefitPlantBudgetRow | null;
  craftableNowCount: number;
  status: "inputs_ready" | "buy_inputs";
  statusLabel: string;
  advisoryNote: string;
  coreShopCommand: string;
  inspectBayCommand: string;
  topPlantQuoteCommand: string;
}

export function buildRefitPlantAndCoreBudgetAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): RefitPlantAndCoreBudgetPlan {
  const stowed = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }

  const haveAlloys = stowed.get("structural_alloys") ?? 0;
  const haveParts = stowed.get("industrial_parts") ?? 0;
  const haveCarbon = stowed.get("carbon_ore") ?? 0;

  let craftableNowCount = 0;
  const plantRows: RefitPlantBudgetRow[] = WAVE_PR_PLANT_SPECS.map((spec) => {
    const batchInputCostMinor =
      costOfNeed(trade, "structural_alloys", spec.alloysQty) +
      costOfNeed(trade, "industrial_parts", spec.partsQty) +
      costOfNeed(trade, "carbon_ore", spec.carbonOreQty);
    const unitCraftInputMinor = Math.floor(batchInputCostMinor / spec.outputUnits);
    const unitCraftSavingsMinor = Math.max(0, spec.retailMinor - unitCraftInputMinor);
    const batchSavingsMinor = Math.max(0, spec.retailMinor * spec.outputUnits - batchInputCostMinor);
    const savingsPerWuMinor = Math.floor(batchSavingsMinor / Math.max(1, spec.workUnits));
    const canCraftFromStowed =
      haveAlloys >= spec.alloysQty && haveParts >= spec.partsQty && haveCarbon >= spec.carbonOreQty;
    if (canCraftFromStowed) craftableNowCount += 1;

    return {
      recipeId: spec.recipeId,
      partId: spec.partId,
      label: spec.label,
      massKg: spec.massKg,
      fitsHulls: spec.fitsHulls,
      outputUnits: spec.outputUnits,
      workUnits: spec.workUnits,
      batchInputCostMinor,
      unitCraftInputMinor,
      unitRetailMinor: spec.retailMinor,
      unitCraftSavingsMinor,
      batchSavingsMinor,
      savingsPerWuMinor,
      canCraftFromStowed,
      worksQuoteCommand: `+works/quote ${spec.recipeId}`,
    };
  });

  plantRows.sort((a, b) => {
    if (b.savingsPerWuMinor !== a.savingsPerWuMinor) return b.savingsPerWuMinor - a.savingsPerWuMinor;
    return a.recipeId.localeCompare(b.recipeId);
  });

  const topPlantCraftRow = plantRows[0] ?? null;
  const status: RefitPlantAndCoreBudgetPlan["status"] =
    craftableNowCount > 0 ? "inputs_ready" : "buy_inputs";
  const statusLabel =
    craftableNowCount > 0
      ? `Inputs Stowed for ${craftableNowCount}/4 Plants`
      : `Top ${formatMinorCreditsCompact(topPlantCraftRow?.savingsPerWuMinor ?? 0)}/WU ${BEFORE_WORKS_FEE}`;
  const advisoryNote = topPlantCraftRow
    ? `Top plant by work unit: ${topPlantCraftRow.label} (${formatMinorCreditsCompact(topPlantCraftRow.batchInputCostMinor)} inputs -> ${topPlantCraftRow.outputUnits}x ${formatMinorCreditsCompact(topPlantCraftRow.unitRetailMinor)} retail, ${formatMinorCreditsCompact(topPlantCraftRow.savingsPerWuMinor)}/WU ${BEFORE_WORKS_FEE}). Cores: ${WAVE_PR_MIND_CORE_TIERS.map((core) => `Class ${core.coreClass} ${core.opsPerThink / 1000}k ops`).join(" / ")} (mind license caps effective tier).`
    : "Compare buildable power plants against retail spares and match mind license rating to Class I–III compute cores.";

  return {
    plantRows,
    coreTiers: WAVE_PR_MIND_CORE_TIERS,
    topPlantCraftRow,
    craftableNowCount,
    status,
    statusLabel,
    advisoryNote,
    coreShopCommand: "+core",
    inspectBayCommand: "+bay ship",
    topPlantQuoteCommand: topPlantCraftRow ? topPlantCraftRow.worksQuoteCommand : "+works/quote plant_light",
  };
}

// ── Wave PS: NPC Hauler Competition Radar + Facility Ownership Upkeep & Mothball Reserve Calculator ──

/** The Vesta Carrying Company's own ships: what a run carries, and the least margin that starts one. */
const VESTA_HAULER_LOT_TONNES = HAULER.lot_t;
const VESTA_HAULER_MARGIN_PERMILLE = HAULER.margin_permille;
const VESTA_HAULER_HULL_COUNT = HAULER.hulls;
const VESTA_HAULER_GOODS: ReadonlySet<string> = new Set(HAULER.goods);

export type HaulerCompetitionTier = "npc_contested" | "npc_watch" | "player_uncontested";

export interface NpcHaulerLaneRow {
  goodSlug: string;
  originPortId: string;
  originPortName: string;
  destPortId: string;
  destPortName: string;
  askUnitMinor: number;
  bidUnitMinor: number;
  unitSpreadMinor: number;
  grossMarginPermille: number;
  lotTonnes: number;
  lotProfitMinor: number;
  isVestaManifestGood: boolean;
  competitionTier: HaulerCompetitionTier;
  tierLabel: string;
  planDestCommand: string;
}

export interface NpcHaulerCompetitionPlan {
  rows: NpcHaulerLaneRow[];
  npcContestedCount: number;
  playerUncontestedCount: number;
  vestaHullCount: number;
  vestaMarginFloorPermille: number;
  topContestedRow: NpcHaulerLaneRow | null;
  topUncontestedRow: NpcHaulerLaneRow | null;
  status: "npc_front_run_alert" | "player_niche_open" | "no_active_spreads";
  statusLabel: string;
  advisoryNote: string;
  refreshMarketCommand: string;
  checkChartCommand: string;
  topPlanCommand: string;
}

export function buildNpcHaulerCompetitionAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): NpcHaulerCompetitionPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const localPortName = trade?.portName?.trim() || trade?.venueId?.trim() || localPortId || "Local";

  const asksByGood = new Map<string, { portId: string; portName: string; unitMinor: number; qty: number }[]>();
  const bidsByGood = new Map<string, { portId: string; portName: string; unitMinor: number; qty: number }[]>();

  const pushAsk = (slug: string, pid: string, pname: string, unit: number, qty: number) => {
    if (!slug || !pid || unit <= 0) return;
    let arr = asksByGood.get(slug);
    if (!arr) {
      arr = [];
      asksByGood.set(slug, arr);
    }
    const existing = arr.find((x) => x.portId === pid);
    if (!existing) arr.push({ portId: pid, portName: pname, unitMinor: unit, qty: Math.max(0, Math.trunc(qty)) });
    else if (unit < existing.unitMinor) {
      existing.unitMinor = unit;
      existing.qty = Math.max(0, Math.trunc(qty));
    }
  };
  const pushBid = (slug: string, pid: string, pname: string, unit: number, qty: number) => {
    if (!slug || !pid || unit <= 0) return;
    let arr = bidsByGood.get(slug);
    if (!arr) {
      arr = [];
      bidsByGood.set(slug, arr);
    }
    const existing = arr.find((x) => x.portId === pid);
    if (!existing) arr.push({ portId: pid, portName: pname, unitMinor: unit, qty: Math.max(0, Math.trunc(qty)) });
    else if (unit > existing.unitMinor) {
      existing.unitMinor = unit;
      existing.qty = Math.max(0, Math.trunc(qty));
    }
  };

  for (const a of trade?.asks ?? []) {
    if (a.unitPriceMinor <= 0 || a.quantity <= 0) continue;
    const s = (a.goodId || "").trim().toLowerCase().replace(/^tacsim:/, "");
    pushAsk(s, localPortId || "local", localPortName, a.unitPriceMinor, a.quantity);
  }
  for (const b of trade?.bids ?? []) {
    if (b.funded === false || b.unitPriceMinor <= 0) continue;
    const s = (b.goodId || "").trim().toLowerCase().replace(/^tacsim:/, "");
    pushBid(s, localPortId || "local", localPortName, b.unitPriceMinor, b.quantity);
  }

  const byGood = trade?.marketBulletins?.byGood;
  if (byGood) {
    for (const [rawGood, quotes] of Object.entries(byGood)) {
      const s = rawGood.trim().toLowerCase().replace(/^tacsim:/, "");
      if (!s || !quotes) continue;
      for (const q of quotes) {
        const pid = normalizeSpreadPortKey(q.portId || q.venue, q.portName);
        const pname = (q.portName || q.portId || q.venue || pid).trim();
        if (q.bestAskMinor && q.bestAskMinor > 0) pushAsk(s, pid, pname, q.bestAskMinor, q.askQty);
        if (q.bestBidMinor && q.bestBidMinor > 0) pushBid(s, pid, pname, q.bestBidMinor, q.bidQty);
      }
    }
  }

  const rows: NpcHaulerLaneRow[] = [];
  let npcContestedCount = 0;
  let playerUncontestedCount = 0;

  for (const [slug, asks] of asksByGood.entries()) {
    const bids = bidsByGood.get(slug);
    if (!bids || bids.length === 0) continue;

    let bestAsk: { portId: string; portName: string; unitMinor: number; qty: number } | null = null;
    let bestBid: { portId: string; portName: string; unitMinor: number; qty: number } | null = null;
    let bestSpread = 0;
    let lotTonnes = 0;

    for (const a of asks) {
      for (const b of bids) {
        if (a.portId === b.portId) continue;
        const sp = b.unitMinor - a.unitMinor;
        const lot = Math.min(VESTA_HAULER_LOT_TONNES, a.qty, b.qty);
        if (sp * lot > bestSpread * lotTonnes) {
          bestSpread = sp;
          lotTonnes = lot;
          bestAsk = a;
          bestBid = b;
        }
      }
    }
    if (!bestAsk || !bestBid || bestSpread <= 0) continue;

    const grossMarginPermille = Math.floor((bestSpread * 1000) / bestAsk.unitMinor);
    const lotProfitMinor = bestSpread * lotTonnes;
    const isVesta = VESTA_HAULER_GOODS.has(slug);

    let tier: HaulerCompetitionTier = "player_uncontested";
    let tierLabel = "Player Niche (No NPC)";
    if (isVesta && grossMarginPermille >= VESTA_HAULER_MARGIN_PERMILLE) {
      tier = "npc_contested";
      tierLabel = `Vesta NPC Active (${Math.round(grossMarginPermille / 10)}%)`;
      npcContestedCount += 1;
    } else if (isVesta) {
      tier = "npc_watch";
      tierLabel = `Below Vesta ${VESTA_HAULER_MARGIN_PERMILLE / 10}% (${Math.round(grossMarginPermille / 10)}%)`;
    } else {
      playerUncontestedCount += 1;
    }

    rows.push({
      goodSlug: slug,
      originPortId: bestAsk.portId,
      originPortName: bestAsk.portName,
      destPortId: bestBid.portId,
      destPortName: bestBid.portName,
      askUnitMinor: bestAsk.unitMinor,
      bidUnitMinor: bestBid.unitMinor,
      unitSpreadMinor: bestSpread,
      grossMarginPermille,
      lotTonnes,
      lotProfitMinor,
      isVestaManifestGood: isVesta,
      competitionTier: tier,
      tierLabel,
      planDestCommand: planTo(trade, bestBid.portId),
    });
  }

  rows.sort((a, b) => {
    if (b.lotProfitMinor !== a.lotProfitMinor) return b.lotProfitMinor - a.lotProfitMinor;
    return a.goodSlug.localeCompare(b.goodSlug);
  });

  const topContestedRow = rows.find((r) => r.competitionTier === "npc_contested") ?? null;
  const topUncontestedRow = rows.find((r) => r.competitionTier === "player_uncontested") ?? null;
  const topActionRow = topUncontestedRow ?? topContestedRow ?? rows[0] ?? null;

  let status: NpcHaulerCompetitionPlan["status"] = "no_active_spreads";
  let statusLabel = "No Active Spreads";
  let advisoryNote =
    `Load cross-port bulletins to detect Vesta Carrying Company (${VESTA_HAULER_HULL_COUNT} Drays, ${VESTA_HAULER_LOT_TONNES}t lots >= ${VESTA_HAULER_MARGIN_PERMILLE / 10}% margin on ${HAULER.goods.join(", ")}) vs uncontested player niches.`;

  if (topContestedRow) {
    status = "npc_front_run_alert";
    statusLabel = `${npcContestedCount} NPC-Contested Lane(s)`;
    const nicheHint = topUncontestedRow
      ? ` Uncontested niche: ${topUncontestedRow.goodSlug} -> ${topUncontestedRow.destPortName} (+${formatMinorCreditsCompact(topUncontestedRow.lotProfitMinor)} / ${topUncontestedRow.lotTonnes}t).`
      : "";
    advisoryNote = `Vesta VCC-01/02/03 target ${topContestedRow.goodSlug} (${topContestedRow.originPortName} -> ${topContestedRow.destPortName}, +${Math.round(topContestedRow.grossMarginPermille / 10)}% >= ${VESTA_HAULER_MARGIN_PERMILLE / 10}% hurdle) — lock cargo early.${nicheHint}`;
  } else if (topUncontestedRow) {
    status = "player_niche_open";
    statusLabel = `${playerUncontestedCount} Player-Only Lane(s)`;
    advisoryNote = `${topUncontestedRow.goodSlug} (${topUncontestedRow.originPortName} -> ${topUncontestedRow.destPortName}, +${formatMinorCreditsCompact(topUncontestedRow.lotProfitMinor)} / ${topUncontestedRow.lotTonnes}t) is outside Vesta Carriers' manifest — zero NPC bid drain.`;
  }

  return {
    rows,
    npcContestedCount,
    playerUncontestedCount,
    vestaHullCount: VESTA_HAULER_HULL_COUNT,
    vestaMarginFloorPermille: VESTA_HAULER_MARGIN_PERMILLE,
    topContestedRow,
    topUncontestedRow,
    status,
    statusLabel,
    advisoryNote,
    refreshMarketCommand: "+market",
    checkChartCommand: "+chart",
    topPlanCommand: topActionRow?.planDestCommand ?? "",
  };
}

/** What an owner pays for a shop that stands idle, and how many days of it reopen a closed one. */
const FACILITY_IDLE_PERMILLE = CONSTANTS.facility_idle_permille;
const FACILITY_REOPEN_DAYS = CONSTANTS.facility_reopen_days;
const FACILITY_DAYS_PER_YEAR = CONSTANTS.days_per_year;
const FACILITY_WORK_UNITS_PER_DAY = CONSTANTS.work_units_per_day;

interface PortFacilityCostSpec {
  id: string;
  label: string;
  operator: string;
  slots: number;
  capitalMajor: number;
  lifetimeYears: number;
  upkeepPermille: number;
  staff: number;
  wageMajor: number;
  marginPermille: number;
}

/** The shops at Ceres that have an owner and a cost. */
const WAVE_PS_CERES_FACILITIES: readonly PortFacilityCostSpec[] = (
  [
    ["workshop", "Occator Workshop", "Berth"],
    ["refinery", "Occator Refinery", "Slot"],
    ["works", "Freeport Works", "Slot"],
    ["yard", "Freeport Shipyard", "Slot"],
    ["recovery", "Tycho Recovery", "Slot"],
  ] as const
).map(([id, name, place]) => {
  const shop = PORTS.ceres.facilities[id]!;
  return {
    id,
    label: `${name} (${shop.slots} ${place}${shop.slots === 1 ? "" : "s"})`,
    operator: shop.operator,
    slots: shop.slots,
    capitalMajor: shop.capital_major,
    lifetimeYears: shop.lifetime_years,
    upkeepPermille: shop.upkeep_permille,
    staff: shop.staff,
    wageMajor: shop.wage_major,
    marginPermille: shop.margin_permille,
  };
});

export interface FacilityUpkeepRow {
  facilityId: string;
  label: string;
  operator: string;
  slots: number;
  capitalMinor: number;
  dailyCostMinor: number;
  idleDailyCostMinor: number;
  reopenReserve7dMinor: number;
  slotHourBaseMinor: number;
  slotHourFeeWithMarginMinor: number;
  marginPermille: number;
  cashCoversReopen7d: boolean;
}

export interface FacilityUpkeepOwnershipPlan {
  rows: FacilityUpkeepRow[];
  cashMinor: number;
  cashCoversReopenCount: number;
  lowestUpkeepFacility: FacilityUpkeepRow | null;
  status: "reserve_funded" | "build_reserve";
  statusLabel: string;
  advisoryNote: string;
  listAccountsCommand: string;
}

export function buildFacilityUpkeepOwnershipAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): FacilityUpkeepOwnershipPlan {
  const cashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  let cashCoversReopenCount = 0;

  const rows: FacilityUpkeepRow[] = WAVE_PS_CERES_FACILITIES.map((spec) => {
    // Exact integer math matching crates/mush-industry/src/cost.rs::daily_cost_minor
    const capitalMinor = spec.capitalMajor * 100;
    const lifetimeDays = Math.max(1, spec.lifetimeYears * FACILITY_DAYS_PER_YEAR);
    const writeOff = Math.floor((capitalMinor + lifetimeDays - 1) / lifetimeDays);
    const upkeepDenom = 1000 * FACILITY_DAYS_PER_YEAR;
    const upkeep = Math.floor((capitalMinor * spec.upkeepPermille + upkeepDenom - 1) / upkeepDenom);
    const payroll = spec.staff * spec.wageMajor * 100;
    const dailyCostMinor = writeOff + upkeep + payroll;
    const idleDailyCostMinor = Math.floor((dailyCostMinor * FACILITY_IDLE_PERMILLE) / 1000);
    const reopenReserve7dMinor = idleDailyCostMinor * FACILITY_REOPEN_DAYS;
    const slotHoursPerDay = Math.max(1, spec.slots) * FACILITY_WORK_UNITS_PER_DAY;
    const slotHourBaseMinor = Math.floor(dailyCostMinor / slotHoursPerDay);
    const feeDenom = slotHoursPerDay * 1000 * 100;
    const slotHourFeeWithMarginMinor =
      Math.floor((dailyCostMinor * (1000 + spec.marginPermille) + feeDenom - 1) / feeDenom) * 100;
    const cashCoversReopen7d = cashMinor >= reopenReserve7dMinor;
    if (cashCoversReopen7d) cashCoversReopenCount += 1;

    return {
      facilityId: spec.id,
      label: spec.label,
      operator: spec.operator,
      slots: spec.slots,
      capitalMinor,
      dailyCostMinor,
      idleDailyCostMinor,
      reopenReserve7dMinor,
      slotHourBaseMinor,
      slotHourFeeWithMarginMinor,
      marginPermille: spec.marginPermille,
      cashCoversReopen7d,
    };
  });

  rows.sort((a, b) => a.dailyCostMinor - b.dailyCostMinor);
  const lowest = rows[0] ?? null;

  const status: FacilityUpkeepOwnershipPlan["status"] =
    cashCoversReopenCount > 0 ? "reserve_funded" : "build_reserve";
  const statusLabel =
    cashCoversReopenCount > 0
      ? `7d Reserve Covers ${cashCoversReopenCount}/${rows.length}`
      : `Need ${formatMinorCreditsCompact(lowest?.reopenReserve7dMinor ?? 0)} Reserve`;
  const advisoryNote = lowest
    ? `Lowest Ceres burn: ${lowest.label} at ${formatMinorCreditsCompact(lowest.dailyCostMinor)}/d full (${formatMinorCreditsCompact(lowest.idleDailyCostMinor)}/d 10% idle, ${formatMinorCreditsCompact(lowest.reopenReserve7dMinor)} 7d reopen buffer; ${formatMinorCreditsCompact(lowest.slotHourFeeWithMarginMinor)}/WU fee). Mothballed owners suffer +10%/wk ask throttle & frozen bids.`
    : "Track daily facility upkeep, 10% idle slot share, and 7-day mothball reopen reserves.";

  return {
    rows,
    cashMinor,
    cashCoversReopenCount,
    lowestUpkeepFacility: lowest,
    status,
    statusLabel,
    advisoryNote,
    listAccountsCommand: "@account/list",
  };
}

// ── Wave PT: Surface Mining Site Directory & Bonded Paper Planner + Hull Resale Admission Checklist ──

export type SurfaceSiteTenureTier = "commons" | "open_claim" | "bonded_paper";

const formatWholeCredits = (minor: number): string => `${(minor / 100).toLocaleString("en-US")}cr`;

interface SurfaceSiteSpec {
  portWord: string;
  name: string;
  tenureTier: SurfaceSiteTenureTier;
  stakeMinor: number;
  bondMinor: number;
  workFloorTonnes: number;
  preWorkedPct: number;
  paperContract: string;
  note: string;
}

/** The mining sites: free commons, open blocks of the Registry, and Occator Rim's blocks, which take a bond for their paper. */
const WAVE_PT_SURFACE_SITES: readonly SurfaceSiteSpec[] = PORT_IDS.flatMap((portWord) => {
  const { name, site } = PORTS[portWord];
  if (!site) return [];
  const commons = site.tenure === "commons";
  const tenureTier: SurfaceSiteTenureTier = commons ? "commons" : site.paper ? "bonded_paper" : "open_claim";
  const stakeMinor = commons ? 0 : CLAIM_STAKE_FEE_MINOR;
  const workFloorTonnes = commons ? 0 : site.paper ? CLAIM_REGISTRAR_PAPER_FLOOR_T : CLAIM_STANDARD_FLOOR_T;
  const preWorkedPct = site.worked_permille / 10;
  const stake = `${formatWholeCredits(stakeMinor)} stake`;
  const note = commons
    ? preWorkedPct > 0
      ? `Every block ${preWorkedPct}% pre-worked; free starter commons.`
      : "Fresh unworked commons; zero stake required."
    : site.paper
      ? `Bonded Syndicate blocks (${formatWholeCredits(site.paper_bond_minor)} bond + ${stake}, ${workFloorTonnes}t work floor, higher prospectivity).`
      : `Open Registry blocks (${stake}, ${workFloorTonnes}t work floor).`;
  return [
    {
      portWord,
      name,
      tenureTier,
      stakeMinor,
      bondMinor: site.paper_bond_minor,
      workFloorTonnes,
      preWorkedPct,
      paperContract: site.paper ?? "",
      note,
    },
  ];
});

const PROSPECTING_LICENSE_FEE_MINOR = CONSTANTS.license_fee_minor;

export interface SurfaceMiningSiteRow {
  portWord: string;
  name: string;
  tenureTier: SurfaceSiteTenureTier;
  tierLabel: string;
  stakeMinor: number;
  bondMinor: number;
  upfrontMinor: number;
  totalWithLicenseMinor: number;
  workFloorTonnes: number;
  preWorkedPct: number;
  paperContract: string;
  affordableNow: boolean;
  isCurrentSite: boolean;
  planCommand: string;
  note: string;
}

export interface SurfaceMiningSiteDirectoryPlan {
  rows: SurfaceMiningSiteRow[];
  cashMinor: number;
  licenseValid: boolean | null;
  affordableCount: number;
  recommendedSite: SurfaceMiningSiteRow | null;
  status: "bonded_tier_ready" | "open_claim_ready" | "commons_starter";
  statusLabel: string;
  advisoryNote: string;
  checkClaimsCommand: string;
  checkLicenseCommand: string;
  recommendedPlanCommand: string;
}

export function buildSurfaceMiningSiteDirectoryAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  licenseState?: string | null,
): SurfaceMiningSiteDirectoryPlan {
  const cashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const lic = parseWavePpLicenseState(licenseState);

  let affordableCount = 0;
  const rows: SurfaceMiningSiteRow[] = WAVE_PT_SURFACE_SITES.map((spec) => {
    const upfrontMinor = spec.stakeMinor + spec.bondMinor;
    // A claim needs the license, the commons do not. Until a license is read, its fee counts (53a B-240, B-280).
    const totalWithLicenseMinor =
      lic.valid === true || spec.tenureTier === "commons" ? upfrontMinor : upfrontMinor + PROSPECTING_LICENSE_FEE_MINOR;
    const affordableNow = cashMinor >= totalWithLicenseMinor;
    if (affordableNow) affordableCount += 1;
    const isCurrentSite = localPortId === spec.portWord;
    const tierLabel =
      spec.tenureTier === "bonded_paper"
        ? `Bonded Paper (${upfrontMinor / 100_000}k cr)`
        : spec.tenureTier === "open_claim"
          ? `Open Claim (${upfrontMinor / 100_000}k cr)`
          : "Free Commons";

    return {
      portWord: spec.portWord,
      name: spec.name,
      tenureTier: spec.tenureTier,
      tierLabel,
      stakeMinor: spec.stakeMinor,
      bondMinor: spec.bondMinor,
      upfrontMinor,
      totalWithLicenseMinor,
      workFloorTonnes: spec.workFloorTonnes,
      preWorkedPct: spec.preWorkedPct,
      paperContract: spec.paperContract,
      affordableNow,
      isCurrentSite,
      planCommand: planTo(trade, spec.portWord),
      note: spec.note,
    };
  });

  const occatorRow = rows.find((r) => r.portWord === "occator") ?? null;
  const ahunaRow = rows.find((r) => r.portWord === "ahuna") ?? null;
  const rheasilviaRow = rows.find((r) => r.portWord === "rheasilvia") ?? rows[0] ?? null;

  let recommendedSite = rheasilviaRow;
  let status: SurfaceMiningSiteDirectoryPlan["status"] = "commons_starter";
  let statusLabel = "Commons Tier (0cr Stake)";
  let advisoryNote =
    `Start at Rheasilvia Commons (fresh) or Freeport Commons (every block ${PORTS.commons.site!.worked_permille / 10}% worked) with 0cr stake; save ${formatWholeCredits(CLAIM_STAKE_FEE_MINOR)} for open Registry claims or ${formatWholeCredits(occatorRow?.upfrontMinor ?? 0)} for Occator Rim bonded blocks.`;

  if (lic.valid !== false && occatorRow && cashMinor >= occatorRow.totalWithLicenseMinor) {
    recommendedSite = occatorRow;
    status = "bonded_tier_ready";
    statusLabel = `Bonded Occator Ready (${rows.length}/${rows.length} Sites)`;
    advisoryNote = `Bankroll (${formatMinorCreditsCompact(cashMinor)}) covers Occator Rim bonded papered blocks (${formatWholeCredits(occatorRow.bondMinor)} ${occatorRow.paperContract} bond + ${formatWholeCredits(occatorRow.stakeMinor)} stake, ${occatorRow.workFloorTonnes}t work floor, higher prospectivity) plus all ${rows.filter((r) => r.tenureTier === "open_claim").length} open ${CLAIM_STANDARD_FLOOR_T}t sites and ${rows.filter((r) => r.tenureTier === "commons").length} free commons.`;
  } else if (lic.valid !== false && ahunaRow && cashMinor >= ahunaRow.totalWithLicenseMinor) {
    recommendedSite = ahunaRow;
    status = "open_claim_ready";
    statusLabel = `Open Claims Ready (${affordableCount}/${rows.length} Sites)`;
    advisoryNote = `Bankroll (${formatMinorCreditsCompact(cashMinor)}) covers ${formatWholeCredits(CLAIM_STAKE_FEE_MINOR)} Registry claims at Ahuna Flank, Kerwan Floor, Juling Shadow, or Urvara Reach (${CLAIM_STANDARD_FLOOR_T}t work floor); need ${formatMinorCreditsCompact(Math.max(0, (occatorRow?.totalWithLicenseMinor ?? 0) - cashMinor))} more for Occator Rim bonded blocks.`;
  }
  if (lic.valid === null) {
    advisoryNote += ` Your license is not read yet (+license), so its ${formatMinorCreditsCompact(PROSPECTING_LICENSE_FEE_MINOR)} fee is counted.`;
  }

  return {
    rows,
    cashMinor,
    licenseValid: lic.valid,
    affordableCount,
    recommendedSite,
    status,
    statusLabel,
    advisoryNote,
    checkClaimsCommand: "+claim",
    checkLicenseCommand: "+license",
    recommendedPlanCommand: recommendedSite ? recommendedSite.planCommand : "",
  };
}

export interface HullResaleGateRow {
  gateId: string;
  label: string;
  passed: boolean;
  detail: string;
}

export interface HullResaleReadinessPlan {
  hullId: string;
  gates: HullResaleGateRow[];
  blockerCount: number;
  isCharterLocked: boolean;
  inWorkshopBay: boolean;
  nonConsumableCargoUnits: number;
  fuelTonnesAboard: number;
  provisionsDaysAboard: number;
  fuelAndStoresForfeitMinor: number;
  status: "ready_to_price" | "blocked";
  statusLabel: string;
  advisoryNote: string;
  listAssetsCommand: string;
  inspectBayCommand: string;
  checkCoreCommand: string;
}

export function buildHullResaleReadinessAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  bayReport?: ParsedBayReport | null,
  coopStatement?: ParsedCoopStatement | null,
): HullResaleReadinessPlan {
  const hullId = (trade?.hullId || bayReport?.hullRef || "").trim();
  const isCharterLocked = Boolean(
    coopStatement && coopStatement.hasStatement && coopStatement.charterStatus === "in_force",
  );
  const inWorkshopBay = Boolean(bayReport && bayReport.hasReport && bayReport.inWorkshop);

  let nonConsumableCargoUnits = 0;
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && s !== "propellant" && s !== "provisions" && q > 0) nonConsumableCargoUnits += q;
  }

  let fuelTonnesAboard = Math.max(0, Math.floor((trade?.stowage?.propellantKg ?? 0) / 1000));
  let provisionsDaysAboard = Math.max(0, Math.trunc(trade?.stowage?.provisionsCrewDays ?? 0));
  for (const sLine of trade?.stowage?.supplyLines ?? []) {
    const s = (sLine.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(sLine.qty || 0));
    if (s === "propellant" && fuelTonnesAboard === 0) fuelTonnesAboard = q;
    if (s === "provisions" && provisionsDaysAboard === 0) provisionsDaysAboard = q;
  }

  const fuelAndStoresForfeitMinor =
    costOfNeed(trade, "propellant", fuelTonnesAboard) + costOfNeed(trade, "provisions", provisionsDaysAboard);

  const gates: HullResaleGateRow[] = [
    {
      gateId: "hull_known",
      label: "Your Ship Is Here",
      passed: hullId !== "",
      detail: hullId !== "" ? `Hull ${hullId}.` : "No ship of yours is here.",
    },
    {
      gateId: "title_unencumbered",
      label: "Private Title (No Co-op Charter)",
      passed: !isCharterLocked,
      detail: isCharterLocked
        ? "Chartered Co-op Dray is owned by the Trust — complete +coop/buyout before listing."
        : "No active Co-op charter lock detected.",
    },
    {
      gateId: "empty_hold",
      label: "Empty Non-Consumable Hold",
      passed: nonConsumableCargoUnits === 0,
      detail:
        nonConsumableCargoUnits > 0
          ? `${nonConsumableCargoUnits}u non-store cargo still in hold — unload first (hold transfers to buyer).`
          : "Cargo hold is empty of trade/ore goods.",
    },
    {
      gateId: "not_in_bay",
      label: "Stowed Out of Workshop Bay",
      passed: !inWorkshopBay,
      detail: inWorkshopBay
        ? "Hull is currently in a workshop bay — stow her out of the bay before posting."
        : "Not standing in a workshop bay.",
    },
  ];

  const blockerCount = gates.filter((g) => !g.passed).length;
  const status: HullResaleReadinessPlan["status"] = blockerCount > 0 ? "blocked" : "ready_to_price";
  const statusLabel = blockerCount > 0 ? `${blockerCount} Resale Blocker(s)` : "Ready to List";
  const forfeitText =
    fuelAndStoresForfeitMinor > 0
      ? ` Include ${formatMinorCreditsCompact(fuelAndStoresForfeitMinor)} of onboard fuel/stores (${fuelTonnesAboard}t + ${provisionsDaysAboard}d transfer with hull) in your price.`
      : "";
  const advisoryNote =
    blockerCount > 0
      ? `Cannot list on +market/post yet: ${gates
          .filter((g) => !g.passed)
          .map((g) => g.label)
          .join(", ")}. Remember: hulls with a governed core sell only via private +core/offer.`
      : `Hold, bay, and title gates clear for +market/post ${hullId} price=<n> (ensure no governed core fitted, no leased rig aboard, and clear occupants ashore; cored hulls use +core/offer).${forfeitText}`;

  return {
    hullId,
    gates,
    blockerCount,
    isCharterLocked,
    inWorkshopBay,
    nonConsumableCargoUnits,
    fuelTonnesAboard,
    provisionsDaysAboard,
    fuelAndStoresForfeitMinor,
    status,
    statusLabel,
    advisoryNote,
    listAssetsCommand: "@asset/list",
    inspectBayCommand: "+bay ship",
    checkCoreCommand: "+core",
  };
}

// ── Wave PU: System Export Faucet Demand Sinks + Surface Landing TWR & Brachistochrone Throttle Optimizer ──

interface ExportFaucetSinkSpec {
  portId: string;
  portName: string;
  orgName: string;
  goodSlug: GoodId;
  perIcDay: number;
  authoredBidMinor: number;
  exportMinorPerDay: number;
  intakeCap: number;
}

/** The houses that use up what they buy, and so go on buying. Luna's board also uses provisions, but it makes them itself. */
const WAVE_PU_EXPORT_SINKS: readonly ExportFaucetSinkSpec[] = PORT_IDS.flatMap((portId) =>
  PORTS[portId].exports.flatMap((sink) => {
    const bid = PORTS[portId].bids.find((row) => row.org === sink.org && row.good === sink.good);
    if (!bid) return [];
    return [
      {
        portId,
        portName: PORTS[portId].name,
        orgName: bid.buyer,
        goodSlug: sink.good as GoodId,
        perIcDay: sink.per_ic_day,
        authoredBidMinor: bid.price_minor,
        exportMinorPerDay: sink.export_minor_per_ic_day,
        intakeCap: bid.cap,
      },
    ];
  }),
);

export interface ExportFaucetSinkRow {
  portId: string;
  portName: string;
  orgName: string;
  goodSlug: string;
  perIcDay: number;
  intakeCap: number;
  effectiveBidMinor: number;
  exportMinorPerDay: number;
  cheapestAskMinor: number;
  unitMarginMinor: number;
  dailyMarginMinor: number;
  playerStowedQty: number;
  stowedSinkValueMinor: number;
  planSinkCommand: string;
}

export interface ExportFaucetDemandSinkPlan {
  rows: ExportFaucetSinkRow[];
  totalSystemFaucetMinorPerDay: number;
  topFaucetSink: ExportFaucetSinkRow | null;
  matchedStowedSink: ExportFaucetSinkRow | null;
  status: "stowed_sink_match" | "faucet_routes_open";
  statusLabel: string;
  advisoryNote: string;
  refreshMarketCommand: string;
  checkChartCommand: string;
  topPlanCommand: string;
}

export function buildExportFaucetDemandSinkAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): ExportFaucetDemandSinkPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const stowed = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }

  const resolveSinkLiveBid = (portId: string, goodSlug: string, authoredBid: number): PricedUnits => {
    const quotes = trade?.marketBulletins?.byGood?.[goodSlug] ?? [];
    for (const q of quotes) {
      const pid = normalizeSpreadPortKey(q.portId || q.venue, q.portName);
      if (pid === portId && q.bestBidMinor && q.bestBidMinor > 0) return { unitMinor: q.bestBidMinor, qty: q.bidQty };
    }
    return { unitMinor: authoredBid, qty: Number.POSITIVE_INFINITY };
  };

  let totalSystemFaucetMinorPerDay = 0;
  const rows: ExportFaucetSinkRow[] = WAVE_PU_EXPORT_SINKS.map((spec) => {
    totalSystemFaucetMinorPerDay += spec.exportMinorPerDay;
    const sinkBid = resolveSinkLiveBid(spec.portId, spec.goodSlug, spec.authoredBidMinor);
    const effectiveBidMinor = sinkBid.unitMinor;
    const cheapestAskMinor = sourceUnitMinor(trade, spec.goodSlug, spec.perIcDay) ?? GOODS[spec.goodSlug].reference_minor;
    const unitMarginMinor = effectiveBidMinor - cheapestAskMinor;
    const dailyMarginMinor = unitMarginMinor > 0 ? unitMarginMinor * spec.perIcDay : 0;
    const playerStowedQty = stowed.get(spec.goodSlug) ?? 0;
    const stowedSinkValueMinor = Math.min(playerStowedQty, sinkBid.qty) * effectiveBidMinor;
    return {
      portId: spec.portId,
      portName: spec.portName,
      orgName: spec.orgName,
      goodSlug: spec.goodSlug,
      perIcDay: spec.perIcDay,
      intakeCap: spec.intakeCap,
      effectiveBidMinor,
      exportMinorPerDay: spec.exportMinorPerDay,
      cheapestAskMinor,
      unitMarginMinor,
      dailyMarginMinor,
      playerStowedQty,
      stowedSinkValueMinor,
      planSinkCommand: planTo(trade, spec.portId),
    };
  });

  rows.sort((a, b) => {
    if (b.dailyMarginMinor !== a.dailyMarginMinor) return b.dailyMarginMinor - a.dailyMarginMinor;
    if (b.exportMinorPerDay !== a.exportMinorPerDay) return b.exportMinorPerDay - a.exportMinorPerDay;
    return a.portId.localeCompare(b.portId);
  });

  const topFaucetSink = rows[0] ?? null;
  const matchedStowedSink =
    [...rows]
      .filter((r) => r.playerStowedQty > 0)
      .sort((a, b) => b.stowedSinkValueMinor - a.stowedSinkValueMinor)[0] ?? null;

  const status: ExportFaucetDemandSinkPlan["status"] = matchedStowedSink ? "stowed_sink_match" : "faucet_routes_open";
  const statusLabel = matchedStowedSink
    ? `Stowed Sink Match (${formatMinorCreditsCompact(matchedStowedSink.stowedSinkValueMinor)})`
    : `Faucet ${formatMinorCreditsCompact(totalSystemFaucetMinorPerDay)}/day`;
  const targetSink = matchedStowedSink ?? topFaucetSink;
  const advisoryNote = matchedStowedSink
    ? `Your ${matchedStowedSink.playerStowedQty}u ${matchedStowedSink.goodSlug} feeds ${matchedStowedSink.orgName} at ${matchedStowedSink.portName} (${matchedStowedSink.perIcDay}/IC day permanent faucet @ ${formatMinorCreditsCompact(matchedStowedSink.effectiveBidMinor)} = ${formatMinorCreditsCompact(matchedStowedSink.stowedSinkValueMinor)}). System faucet total: ${formatMinorCreditsCompact(totalSystemFaucetMinorPerDay)}/day.`
    : `Top permanent export faucet: ${topFaucetSink?.orgName ?? "Syrtis Bonded"} at ${topFaucetSink?.portName ?? "Deimos"} consumes ${topFaucetSink?.perIcDay ?? 26}/d ${topFaucetSink?.goodSlug ?? "instrument_boards"} (${formatMinorCreditsCompact(topFaucetSink?.dailyMarginMinor ?? 0)}/d margin; ${formatMinorCreditsCompact(totalSystemFaucetMinorPerDay)}/d system-wide credit inflow).`;

  return {
    rows,
    totalSystemFaucetMinorPerDay,
    topFaucetSink,
    matchedStowedSink,
    status,
    statusLabel,
    advisoryNote,
    refreshMarketCommand: "+market",
    checkChartCommand: "+chart",
    topPlanCommand: targetSink?.planSinkCommand ?? "",
  };
}

/** A Dray's landing (`passage.rs`): the thrust that it lands on, for the weight that it may have. */
const DRAY_DRY_MASS_KG = UNITS.dray.dry_mass_kg;
const DRAY_PAYLOAD_CEILING_KG = UNITS.dray.payload_ceiling_kg;
const DRAY_LANDING_ACCEL_MG = UNITS.dray.landing_accel_mg;
const LANDING_TWR_MIN_PERMILLE = CONSTANTS.landing_twr_permille;

interface GravityBodySpec {
  bodyId: string;
  label: string;
  surfaceMg: number;
  ascentMps: number;
  samplePortWord: string;
}

const WAVE_PU_GRAVITY_BODIES: readonly GravityBodySpec[] = (
  [
    ["ceres", "Ceres Surface", "ahuna"],
    ["vesta", "Vesta Surface", "rheasilvia"],
    ["pallas", "Pallas Surface", ""],
    ["luna", "Luna Surface (Orbital Dock Only)", "luna"],
  ] as const
).map(([bodyId, label, samplePortWord]) => {
  const { surface_mg, ascent_mps } = BODIES[bodyId];
  return { bodyId, label, surfaceMg: surface_mg!, ascentMps: ascent_mps!, samplePortWord };
});

export interface BodyLandingTwrRow {
  bodyId: string;
  label: string;
  surfaceMg: number;
  ascentMps: number;
  twrAtFullPermille: number;
  minSafeThrottlePermille: number | null;
  canLand: boolean;
}

export interface ThrottleTradeoffTier {
  throttlePermille: number;
  timeMultiplierPct: number;
  fuelBurnPct: number;
  fuelSavedPct: number;
  ceresLandingSafe: boolean;
  vestaLandingSafe: boolean;
}

export interface LandingTwrAndThrottlePlan {
  payloadKg: number;
  totalDepartureMassKg: number;
  bodyRows: BodyLandingTwrRow[];
  throttleTiers: ThrottleTradeoffTier[];
  ceresMinThrottlePermille: number;
  vestaMinThrottlePermille: number;
  status: "heavy_throttle_floor" | "light_eco_ready";
  statusLabel: string;
  advisoryNote: string;
  planCeresSafeCommand: string;
  planEcoOrbitalCommand: string;
  checkChartCommand: string;
}

export function buildLandingTwrAndThrottleOptimizer(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): LandingTwrAndThrottlePlan {
  const cargoKg = Math.max(0, Math.trunc(trade?.stowage?.cargoKg ?? 0));
  const propKg = Math.max(0, Math.trunc(trade?.stowage?.propellantKg ?? 0));
  const provKg = Math.max(0, Math.trunc(trade?.stowage?.provisionsCrewDays ?? 0)) * GOODS.provisions.mass_kg;
  const payloadKg = Math.min(DRAY_PAYLOAD_CEILING_KG, cargoKg + propKg + provKg + UNITS.dray.occupant_kg);
  const totalDepartureMassKg = DRAY_DRY_MASS_KG + payloadKg;
  const ratedMassKg = DRAY_DRY_MASS_KG + DRAY_PAYLOAD_CEILING_KG;
  const perThrottle = DRAY_LANDING_ACCEL_MG * ratedMassKg;

  const bodyRows: BodyLandingTwrRow[] = WAVE_PU_GRAVITY_BODIES.map((b) => {
    const denom = totalDepartureMassKg * b.surfaceMg;
    const twrAtFullPermille = denom > 0 ? Math.floor((perThrottle * MAX_DEPART_THROTTLE_PERMILLE) / denom) : 0;
    const need = LANDING_TWR_MIN_PERMILLE * denom;
    const rawFloor = Math.max(MIN_DEPART_THROTTLE_PERMILLE, Math.floor((need + perThrottle - 1) / perThrottle));
    const canLand = rawFloor <= MAX_DEPART_THROTTLE_PERMILLE;
    return {
      bodyId: b.bodyId,
      label: b.label,
      surfaceMg: b.surfaceMg,
      ascentMps: b.ascentMps,
      twrAtFullPermille,
      minSafeThrottlePermille: canLand ? rawFloor : null,
      canLand,
    };
  });

  const ceresMin = bodyRows.find((b) => b.bodyId === "ceres")?.minSafeThrottlePermille ?? MAX_DEPART_THROTTLE_PERMILLE;
  const vestaMin = bodyRows.find((b) => b.bodyId === "vesta")?.minSafeThrottlePermille ?? MAX_DEPART_THROTTLE_PERMILLE;

  const presetThrottles = DEPART_THROTTLE_PRESETS.map((preset) => preset.permille);
  const throttleTiers: ThrottleTradeoffTier[] = presetThrottles.map((t) => {
    const ratio = t / 1000;
    const timeMultiplierPct = Math.round((100 / Math.sqrt(ratio)));
    const fuelBurnPct = Math.round(Math.sqrt(ratio) * 100);
    return {
      throttlePermille: t,
      timeMultiplierPct,
      fuelBurnPct,
      fuelSavedPct: Math.max(0, 100 - fuelBurnPct),
      ceresLandingSafe: t >= ceresMin,
      vestaLandingSafe: t >= vestaMin,
    };
  });

  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const withThrottle = (plan: string, permille: number): string => (plan ? `${plan} throttle=${permille}` : "");

  const status: LandingTwrAndThrottlePlan["status"] = ceresMin >= 550 ? "heavy_throttle_floor" : "light_eco_ready";
  const statusLabel = `Ceres Min ${ceresMin}‰ · Vesta ${vestaMin}‰`;
  const advisoryNote = `At ${Math.round(payloadKg / 1000)}t payload (${Math.round(totalDepartureMassKg / 1000)}t gross), ${(LANDING_TWR_MIN_PERMILLE / 1000).toFixed(2)}x landing TWR requires >= ${ceresMin}‰ throttle on Ceres (${BODIES.ceres.surface_mg} mg, ${BODIES.ceres.ascent_mps} m/s ascent) and >= ${vestaMin}‰ on Vesta (${BODIES.vesta.surface_mg} mg, ${BODIES.vesta.ascent_mps} m/s). Orbital station runs allow ${MIN_DEPART_THROTTLE_PERMILLE}‰ cruise (-50% fuel at 2.0x transit time).`;

  return {
    payloadKg,
    totalDepartureMassKg,
    bodyRows,
    throttleTiers,
    ceresMinThrottlePermille: ceresMin,
    vestaMinThrottlePermille: vestaMin,
    status,
    statusLabel,
    advisoryNote,
    planCeresSafeCommand: withThrottle(planTo(trade, "ahuna", "occator"), ceresMin),
    planEcoOrbitalCommand: withThrottle(planTo(trade, localPortId === "stickney" ? "ceres" : "stickney"), MIN_DEPART_THROTTLE_PERMILLE),
    checkChartCommand: "+chart",
  };
}

// ── Wave PV: Entanglement Relay Service Tariff Economics + Passenger Cabin Berth & Provisions Margin Advisor ──

export interface RelayTariffTierRow {
  tierId: "sovereign" | "priority" | "standard";
  label: string;
  dailyRevenueMinor: number;
}

/** Bare `+relaypair` reads the foundry's stock. `+relaypair/stock` issues it, once (53a B-028). */
const RELAY_STOCK_READ_COMMAND = "+relaypair";

export interface RelayServiceTariffPlan {
  pairInputBomMinor: number;
  retailStandardMinor: number;
  retailPriorityMinor: number;
  tiers: RelayTariffTierRow[];
  governmentAnchorCount: number;
  statusLabel: string;
  advisoryNote: string;
  relayPairCommand: string;
  relayStockCommand: string;
  relayFleetCommand: string;
}

export function buildRelayServiceTariffAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): RelayServiceTariffPlan {
  const pairInputBomMinor = relayInputCosts(trade).pairInputMinor;

  const tiers: RelayTariffTierRow[] = [
    {
      tierId: "sovereign",
      label: `Sovereign Institutional (${formatWholeCredits(RELAYS.sovereign_daily_minor)}/d)`,
      dailyRevenueMinor: RELAYS.sovereign_daily_minor,
    },
    {
      tierId: "priority",
      label: `Priority Subscription (${formatWholeCredits(RELAYS.priority_daily_minor)}/d)`,
      dailyRevenueMinor: RELAYS.priority_daily_minor,
    },
    {
      tierId: "standard",
      label: `Standard Subscription (${formatWholeCredits(RELAYS.standard_daily_minor)}/d)`,
      dailyRevenueMinor: RELAYS.standard_daily_minor,
    },
  ];

  const statusLabel = `Pair BOM ${formatMinorCreditsCompact(pairInputBomMinor)}, ${BEFORE_WORKS_FEE}`;
  const advisoryNote = `Relay pair BOM ${formatMinorCreditsCompact(pairInputBomMinor)} ${BEFORE_WORKS_FEE}. A Sovereign anchor pays ${formatWholeCredits(RELAYS.sovereign_daily_minor)}/d, Priority ${formatWholeCredits(RELAYS.priority_daily_minor)}/d, Standard ${formatWholeCredits(RELAYS.standard_daily_minor)}/d, and a retail Priority dispatch ${formatWholeCredits(RELAYS.priority_minor)}/msg (${RELAYS.governments} institutional government ports).`;

  return {
    pairInputBomMinor,
    retailStandardMinor: RELAYS.standard_minor,
    retailPriorityMinor: RELAYS.priority_minor,
    tiers,
    governmentAnchorCount: RELAYS.governments,
    statusLabel,
    advisoryNote,
    relayPairCommand: "+relaypair",
    relayStockCommand: RELAY_STOCK_READ_COMMAND,
    relayFleetCommand: "+relayfleet",
  };
}

interface CorridorPassengerSpec {
  id: string;
  name: string;
  originPort: string;
  destPort: string;
  roomLabel: string;
  openingFareMinor: number;
  maxFareMinor: number;
  estTripDays: number;
  hasFollowUpQuest: boolean;
}

/** The two travelers who look for a passage, each at their own bar. The stores are for each whole IC day begun. */
const WAVE_PV_CORRIDOR_PASSENGERS: readonly CorridorPassengerSpec[] = TRAVELERS.map((traveler) => ({
  id: traveler.id.replace("passenger.", ""),
  name: traveler.name,
  originPort: traveler.from,
  destPort: traveler.to,
  roomLabel: traveler.from === "ceres" ? "The Slack Line" : "The Shift Board",
  openingFareMinor: traveler.opening_fare_minor,
  maxFareMinor: traveler.max_fare_minor,
  estTripDays: storesDays(quickestSecs(traveler.from, traveler.to)!),
  hasFollowUpQuest: traveler.id === "passenger.leila",
}));

/** The crew-days of stores that one person takes on a passage: a day begun is a day eaten (`passage.rs`, `crew_days`). */
function storesDays(secs: number): number {
  return Math.ceil(secs / 86_400);
}

const DRAY_TOTAL_BERTHS = UNITS.dray.berths;
const DRAY_SPARE_PASSENGER_BERTHS = DRAY_TOTAL_BERTHS - 1;
const DRAY_OCCUPANT_ALLOWANCE_KG = UNITS.dray.occupant_kg;

export interface PassengerFareRow {
  id: string;
  name: string;
  originPort: string;
  destPort: string;
  roomLabel: string;
  openingFareMinor: number;
  maxFareMinor: number;
  estTripDays: number;
  extraProvisionsCostMinor: number;
  openingNetMarginMinor: number;
  maxNetMarginMinor: number;
  isAtCurrentPort: boolean;
  hasFollowUpQuest: boolean;
}

export interface PassengerBerthEconomicsPlan {
  totalBerths: number;
  sparePassengerBerths: number;
  occupantAllowanceKg: number;
  storesCrewDaysAboard: number;
  requiredTwoSoulDays: number;
  missingProvisionsDays: number;
  rows: PassengerFareRow[];
  localTraveler: PassengerFareRow | null;
  status: "local_traveler_ready" | "top_up_provisions" | "no_local_traveler";
  statusLabel: string;
  advisoryNote: string;
  checkPassageCommand: string;
  checkShipCommand: string;
  buyProvisionsPreviewCommand: string;
}

export function buildPassengerBerthEconomicsAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): PassengerBerthEconomicsPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);

  let storesCrewDaysAboard = Math.max(0, Math.trunc(trade?.stowage?.provisionsCrewDays ?? 0));
  if (storesCrewDaysAboard === 0) {
    for (const sLine of trade?.stowage?.supplyLines ?? []) {
      const s = (sLine.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
      if (s === "provisions") storesCrewDaysAboard += Math.max(0, Math.trunc(sLine.qty || 0));
    }
  }

  const rows: PassengerFareRow[] = WAVE_PV_CORRIDOR_PASSENGERS.map((p) => {
    const extraProv = costOfNeed(trade, "provisions", p.estTripDays);
    return {
      id: p.id,
      name: p.name,
      originPort: p.originPort,
      destPort: p.destPort,
      roomLabel: p.roomLabel,
      openingFareMinor: p.openingFareMinor,
      maxFareMinor: p.maxFareMinor,
      estTripDays: p.estTripDays,
      extraProvisionsCostMinor: extraProv,
      openingNetMarginMinor: p.openingFareMinor - extraProv,
      maxNetMarginMinor: p.maxFareMinor - extraProv,
      isAtCurrentPort: localPortId === p.originPort,
      hasFollowUpQuest: p.hasFollowUpQuest,
    };
  });

  const localTraveler = rows.find((r) => r.isAtCurrentPort) ?? null;
  const tripDays = (localTraveler ?? rows[0]!).estTripDays;
  const requiredTwoSoulDays = tripDays * DRAY_TOTAL_BERTHS;
  const missingProvisionsDays = Math.max(0, requiredTwoSoulDays - storesCrewDaysAboard);

  let status: PassengerBerthEconomicsPlan["status"] = "no_local_traveler";
  let statusLabel = `${DRAY_SPARE_PASSENGER_BERTHS} Spare Berth Open`;
  let advisoryNote = `Dray carries ${DRAY_TOTAL_BERTHS} berths (${DRAY_SPARE_PASSENGER_BERTHS} spare passenger bunk, +${DRAY_OCCUPANT_ALLOWANCE_KG} kg allowance). Corridor travelers at Ceres (Nadia -> Stickney) & Stickney (Leila -> Ceres) pay ${formatMinorCreditsCompact(rows[0]!.openingFareMinor)}–${formatMinorCreditsCompact(rows[0]!.maxFareMinor)} gross (~${formatMinorCreditsCompact(rows[0]!.openingNetMarginMinor)}–${formatMinorCreditsCompact(rows[0]!.maxNetMarginMinor)} net after ${tripDays}d provisions).`;

  if (localTraveler && missingProvisionsDays > 0) {
    status = "top_up_provisions";
    statusLabel = `Need +${missingProvisionsDays}d Stores`;
    advisoryNote = `${localTraveler.name} (${localTraveler.roomLabel} -> ${localTraveler.destPort}) pays ${formatMinorCreditsCompact(localTraveler.openingFareMinor)}–${formatMinorCreditsCompact(localTraveler.maxFareMinor)} (${formatMinorCreditsCompact(localTraveler.openingNetMarginMinor)}–${formatMinorCreditsCompact(localTraveler.maxNetMarginMinor)} net) — top up +${missingProvisionsDays} crew-days of provisions before boarding.`;
  } else if (localTraveler) {
    status = "local_traveler_ready";
    statusLabel = `${localTraveler.name} (${formatMinorCreditsCompact(localTraveler.maxNetMarginMinor)} Max Net)`;
    const questHint = localTraveler.hasFollowUpQuest ? " Unlocks follow-up quest at Ceres." : "";
    advisoryNote = `${localTraveler.name} at ${localTraveler.roomLabel} seeks passage to ${localTraveler.destPort}: negotiate ${formatMinorCreditsCompact(localTraveler.openingFareMinor)}–${formatMinorCreditsCompact(localTraveler.maxFareMinor)} (${formatMinorCreditsCompact(localTraveler.openingNetMarginMinor)}–${formatMinorCreditsCompact(localTraveler.maxNetMarginMinor)} net over ${localTraveler.estTripDays}d stores; ${storesCrewDaysAboard}d aboard ready).${questHint}`;
  }

  return {
    totalBerths: DRAY_TOTAL_BERTHS,
    sparePassengerBerths: DRAY_SPARE_PASSENGER_BERTHS,
    occupantAllowanceKg: DRAY_OCCUPANT_ALLOWANCE_KG,
    storesCrewDaysAboard,
    requiredTwoSoulDays,
    missingProvisionsDays,
    rows,
    localTraveler,
    status,
    statusLabel,
    advisoryNote,
    checkPassageCommand: "+passage",
    checkShipCommand: "+ship",
    buyProvisionsPreviewCommand:
      missingProvisionsDays > 0 ? `+market/buy provisions ${missingProvisionsDays}` : "",
  };
}

// ── Wave PW: Surface Sortie Crew & Tender Support Roster + Port Release Fee, Locker Arrears & Workshop Tariff Advisor ──

interface AuthoredCrewOfferSpec {
  id: string;
  name: string;
  portId: string;
  roomLabel: string;
  missionScope: "subordinate_operator" | "detachment_commander";
  duties: readonly string[];
  hiringFeeMinor: number;
  note: string;
}

/** The people for hire at the Slack Line. They take no money at the hiring. */
const WAVE_PW_CREW_OFFERS: readonly AuthoredCrewOfferSpec[] = CREW.map((person) => ({
  id: person.id,
  name: person.name,
  portId: person.port,
  roomLabel: "The Slack Line",
  missionScope: person.scope as AuthoredCrewOfferSpec["missionScope"],
  duties: person.duties,
  hiringFeeMinor: 0,
  note: person.duties.includes("combat")
    ? "Armed escort driver/gunner; takes combat contracts only (no mining)."
    : person.scope === "detachment_commander"
      ? "Field forewoman; accepts detachment command for mining & recovery."
      : "Subordinate rig operator for leased prospectors & recovery.",
}));

/** How far a tender works from its own hull. */
const TENDER_REACH_M = UNITS.tv_tender.service_reach_cm / 100;

interface SupportVehicleLeaseSpec {
  word: "prospector" | "tender" | "wrecker" | "escort";
  label: string;
  pool: number;
  feeMinor: number;
  depositMinor: number;
  termIcDays: number;
  dryMassTonnes: number;
  towRatingTonnes: number;
  storesKg: number;
  storesLiters: number;
  gated: boolean;
}

/** Occator's vehicles for rent. */
const WAVE_PW_OCCATOR_FLEET: readonly SupportVehicleLeaseSpec[] = (
  [
    ["prospector", "Prospector Rig"],
    ["tender", "Tender Support TV"],
    ["wrecker", "Wrecker Recovery TV"],
    ["escort", "Armed Escort TV"],
  ] as const
).map(([word, label]) => {
  const lease = leaseOf(word);
  const unit = UNITS[lease.unit as UnitId];
  return {
    word,
    label,
    pool: lease.pool,
    feeMinor: lease.fee_minor,
    depositMinor: lease.deposit_minor,
    termIcDays: lease.term_ic_days,
    dryMassTonnes: tonnes(unit.dry_mass_kg),
    towRatingTonnes: tonnes(unit.tow_kg),
    storesKg: unit.stores_kg,
    storesLiters: unit.stores_l,
    gated: lease.needs_escort_job,
  };
});

export interface SortieCrewRosterRow {
  id: string;
  name: string;
  portId: string;
  roomLabel: string;
  missionScope: "subordinate_operator" | "detachment_commander";
  duties: string[];
  hiringFeeMinor: number;
  isAtCurrentPort: boolean;
  note: string;
}

export interface SupportVehicleLeaseRow {
  word: "prospector" | "tender" | "wrecker" | "escort";
  label: string;
  pool: number;
  feeMinor: number;
  depositMinor: number;
  upfrontTotalMinor: number;
  termIcDays: number;
  dryMassTonnes: number;
  towRatingTonnes: number;
  storesKg: number;
  storesLiters: number;
  gated: boolean;
  affordableNow: boolean;
}

export interface SortieCrewAndSupportPlan {
  isAtCeres: boolean;
  cashMinor: number;
  crewRows: SortieCrewRosterRow[];
  fleetRows: SupportVehicleLeaseRow[];
  miningCrewCount: number;
  combatCrewCount: number;
  affordableFleetCount: number;
  canAffordTender: boolean;
  tenderUpfrontMinor: number;
  tenderServiceReachMeters: number;
  status: "ceres_full_support_ready" | "ceres_crew_ready" | "away_from_ceres";
  statusLabel: string;
  advisoryNote: string;
  checkCrewCommand: string;
  checkTvCommand: string;
}

export function buildSortieCrewAndSupportAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SortieCrewAndSupportPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const isAtCeres = localPortId === "ceres";
  const cashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));

  const crewRows: SortieCrewRosterRow[] = WAVE_PW_CREW_OFFERS.map((c) => ({
    id: c.id,
    name: c.name,
    portId: c.portId,
    roomLabel: c.roomLabel,
    missionScope: c.missionScope,
    duties: [...c.duties],
    hiringFeeMinor: c.hiringFeeMinor,
    isAtCurrentPort: localPortId === c.portId,
    note: c.note,
  }));

  const fleetRows: SupportVehicleLeaseRow[] = WAVE_PW_OCCATOR_FLEET.map((v) => {
    const upfrontTotalMinor = v.feeMinor + v.depositMinor;
    return {
      word: v.word,
      label: v.label,
      pool: v.pool,
      feeMinor: v.feeMinor,
      depositMinor: v.depositMinor,
      upfrontTotalMinor,
      termIcDays: v.termIcDays,
      dryMassTonnes: v.dryMassTonnes,
      towRatingTonnes: v.towRatingTonnes,
      storesKg: v.storesKg,
      storesLiters: v.storesLiters,
      gated: v.gated,
      affordableNow: cashMinor >= upfrontTotalMinor,
    };
  });

  const miningCrewCount = crewRows.filter((c) => c.duties.includes("mining")).length;
  const combatCrewCount = crewRows.filter((c) => c.duties.includes("combat")).length;
  const affordableFleetCount = fleetRows.filter((v) => v.affordableNow).length;
  const tenderRow = fleetRows.find((v) => v.word === "tender")!;
  const wreckerRow = fleetRows.find((v) => v.word === "wrecker")!;
  const tenderStores = `${tonnes(tenderRow.storesKg)}t/${tenderRow.storesLiters / 1000}kL`;
  const canAffordTender = tenderRow.affordableNow;

  let status: SortieCrewAndSupportPlan["status"] = "away_from_ceres";
  let statusLabel = "Ceres Roster (3 Crew · 4 TVs)";
  let advisoryNote = `Ceres Slack Line hosts ${miningCrewCount} mining/recovery crew (Ilya operator, Sana commander) + ${combatCrewCount} combat escort (Rook) at 0cr upfront; Occator Vehicle Shed leases Tender (${formatWholeCredits(tenderRow.upfrontTotalMinor)}: ${tenderStores} field repair bin, ${tenderRow.towRatingTonnes}t tow, ${TENDER_REACH_M}m reach) & Wrecker (${formatWholeCredits(wreckerRow.upfrontTotalMinor)}: ${wreckerRow.towRatingTonnes}t tow).`;

  if (isAtCeres && canAffordTender) {
    status = "ceres_full_support_ready";
    statusLabel = `Ceres Ready (${affordableFleetCount}/4 TVs Funded)`;
    advisoryNote = `At Ceres Slack Line: 3 persistent crew (Ilya/Sana mining+recovery, Rook combat) hire at 0cr upfront, and cash covers ${affordableFleetCount}/4 Occator support leases including Tender (${formatMinorCreditsCompact(tenderRow.upfrontTotalMinor)}: ${tenderStores} stores, ${TENDER_REACH_M}m reach, ${tenderRow.towRatingTonnes}t tow).`;
  } else if (isAtCeres) {
    status = "ceres_crew_ready";
    statusLabel = "0cr Crew Ready · Build TV Deposit";
    const gap = Math.max(0, tenderRow.upfrontTotalMinor - cashMinor);
    advisoryNote = `At Ceres Slack Line: hire Ilya/Sana (mining+recovery) or Rook (combat) at 0cr via +sortie/crew; need +${formatMinorCreditsCompact(gap)} more for Tender lease (${formatMinorCreditsCompact(tenderRow.upfrontTotalMinor)} incl. ${formatWholeCredits(tenderRow.depositMinor)} refundable deposit).`;
  }

  return {
    isAtCeres,
    cashMinor,
    crewRows,
    fleetRows,
    miningCrewCount,
    combatCrewCount,
    affordableFleetCount,
    canAffordTender,
    tenderUpfrontMinor: tenderRow.upfrontTotalMinor,
    tenderServiceReachMeters: TENDER_REACH_M,
    status,
    statusLabel,
    advisoryNote,
    checkCrewCommand: "+sortie/crew",
    checkTvCommand: "+tv",
  };
}

interface PortServiceSpec {
  portId: string;
  portName: string;
  authority: string;
  releaseFeeMinor: number;
  workshopOperator: string;
  workshopBerths: number;
  workshopMultiplierPermille: number;
  medicalBeds: number;
}

/** What a port asks to give back a held ship. All the ports ask the same. */
const PORT_RELEASE_FEE_MINOR = PORTS.ceres.release_fee_minor!;
const LOCKER_MINOR_PER_T_DAY = CONSTANTS.locker_minor_per_t_day;

const WAVE_PW_PORT_SERVICES: readonly PortServiceSpec[] = MARKET_PORT_IDS.map((portId) => {
  const port = PORTS[portId];
  const shop = port.facilities.workshop;
  return {
    portId,
    portName: port.name,
    authority: port.authority ?? "",
    releaseFeeMinor: port.release_fee_minor ?? 0,
    workshopOperator: shop?.operator ?? "",
    workshopBerths: shop?.slots ?? 0,
    workshopMultiplierPermille: shop?.multiplier_permille ?? 0,
    medicalBeds: port.medical_beds,
  };
});

/** A workshop's rate as the desks write it: `1.20x`. */
const rateAt = (portId: PortId): string => `${(workshopMultiplierAt(portId) / 1000).toFixed(2)}x`;
const berthsAt = (portId: PortId): number => PORTS[portId].facilities.workshop?.slots ?? 0;

/** The workshop's rate at a port, per mille of the base tariff, or 0 where there is no workshop (53a B-232). */
function workshopMultiplierAt(portId: string): number {
  return WAVE_PW_PORT_SERVICES.find((p) => p.portId === portId)?.workshopMultiplierPermille ?? 0;
}

/** The label of a card on the port here, in flight and in the rooms of no port: the server names none (53a B-233, B-239). */
const NO_PORT_HERE = "No Port Here";

const NO_WORKSHOP_HERE = `There is no workshop here. Stickney works at ${rateAt("stickney")} of the base tariff and Ceres at ${rateAt("ceres")}.`;

export interface PortServiceTariffRow {
  portId: string;
  portName: string;
  authority: string;
  releaseFeeMinor: number;
  workshopOperator: string;
  workshopBerths: number;
  workshopMultiplierPermille: number;
  medicalBeds: number;
  isCurrentPort: boolean;
}

export interface PortServicesAndReleaseFeePlan {
  localPortId: string;
  localPortName: string;
  cashMinor: number;
  releaseFeeMinor: number;
  lockerOpen: boolean;
  lockerDailyRentMinor: number;
  lockerRent7dMinor: number;
  lockerArrearsMinor: number;
  totalCashReserveNeededMinor: number;
  cashCoversReleaseAndArrears: boolean;
  localWorkshopBerths: number;
  localWorkshopMultiplierPermille: number;
  localMedicalBeds: number;
  /** The labor of the quoted jobs. A port's rate is on labor alone: a part or a round costs the same at each. */
  laborQuoteMinor: number;
  stickneyLaborMinor: number;
  stickneyLaborSavingsMinor: number;
  rows: PortServiceTariffRow[];
  status: "arrears_or_reserve_short" | "divert_stickney_saves" | "no_local_workshop" | "services_covered";
  statusLabel: string;
  advisoryNote: string;
  checkBayCommand: string;
  checkLockerCommand: string;
  planWorkshopPortCommand: string;
}

export function buildPortServicesAndReleaseFeeAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  bayReport?: ParsedBayReport | null,
): PortServicesAndReleaseFeePlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName) || "ceres";
  const cashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));

  const lockerOpen = Boolean(trade?.locker?.open);
  const lockerMassKg = Math.max(0, Math.trunc(trade?.locker?.massKg ?? 0));
  const startedTonnes = lockerMassKg > 0 ? Math.ceil(lockerMassKg / 1_000) : 0;
  const lockerDailyRentMinor = lockerOpen
    ? (trade?.locker?.rateMinor && trade.locker.rateMinor > 0
      ? Math.trunc(trade.locker.rateMinor)
      : startedTonnes * LOCKER_MINOR_PER_T_DAY)
    : 0;
  const lockerRent7dMinor = lockerDailyRentMinor * 7;
  const lockerArrearsMinor = lockerOpen ? Math.max(0, Math.trunc(trade?.locker?.arrearsMinor ?? 0)) : 0;

  const totalCashReserveNeededMinor = PORT_RELEASE_FEE_MINOR + lockerArrearsMinor;
  const cashCoversReleaseAndArrears = cashMinor >= totalCashReserveNeededMinor;

  const rows: PortServiceTariffRow[] = WAVE_PW_PORT_SERVICES.map((p) => ({
    ...p,
    isCurrentPort: p.portId === localPortId,
  }));
  const localSpec = rows.find((r) => r.isCurrentPort) ?? rows[0]!;

  const laborQuoteMinor = bayLaborMinor(bayReport);
  const stickneyLaborMinor = Math.round((laborQuoteMinor * workshopMultiplierAt("stickney")) / Math.max(workshopMultiplierAt("stickney"), localSpec.isCurrentPort ? localSpec.workshopMultiplierPermille : 0));
  const stickneyLaborSavingsMinor = laborQuoteMinor - stickneyLaborMinor;

  const releaseFee = formatWholeCredits(PORT_RELEASE_FEE_MINOR);
  let status: PortServicesAndReleaseFeePlan["status"] = "services_covered";
  let statusLabel =
    localSpec.portId === "stickney"
      ? `Stickney ${rateAt("stickney")} Best Rate`
      : `Reserve OK · ${localSpec.workshopMultiplierPermille / 1000}x Yard`;
  let advisoryNote = `${localSpec.portName}: ${releaseFee} release reserve covered (${formatMinorCreditsCompact(lockerDailyRentMinor)}/d locker rent). Stickney Yards Workshop runs ${rateAt("stickney")} (${berthsAt("stickney")} berths, ${PORTS.stickney.medical_beds} med beds) vs Ceres Occator ${rateAt("ceres")} (${berthsAt("ceres")} berths, ${PORTS.ceres.medical_beds} med beds) — labor is ${(100 - (workshopMultiplierAt("stickney") * 100) / workshopMultiplierAt("ceres")).toFixed(1)}% cheaper at Stickney.`;

  if (lockerArrearsMinor > 0 || !cashCoversReleaseAndArrears) {
    status = "arrears_or_reserve_short";
    const gap = Math.max(0, totalCashReserveNeededMinor - cashMinor);
    statusLabel =
      lockerArrearsMinor > 0
        ? `Arrears ${formatMinorCreditsCompact(lockerArrearsMinor)}`
        : `Release Reserve -${formatMinorCreditsCompact(gap)}`;
    advisoryNote =
      lockerArrearsMinor > 0
        ? `Locker holds ${formatMinorCreditsCompact(lockerArrearsMinor)} unpaid arrears (swept automatically on next credit inflow) plus ${releaseFee} port captive release reserve = ${formatMinorCreditsCompact(totalCashReserveNeededMinor)} needed.`
        : `Liquid cash ${formatMinorCreditsCompact(cashMinor)} is ${formatMinorCreditsCompact(gap)} below the ${releaseFee} port captive release fee reserve (uniform across all ${WAVE_PW_PORT_SERVICES.length} major ports).`;
  } else if (stickneyLaborSavingsMinor > 0) {
    status = "divert_stickney_saves";
    statusLabel = `Save ${formatMinorCreditsCompact(stickneyLaborSavingsMinor)} @ Stickney`;
    advisoryNote = `The labor of the quoted work, ${formatMinorCreditsCompact(laborQuoteMinor)} here, is ~${formatMinorCreditsCompact(stickneyLaborMinor)} at Stickney Yards (${rateAt("stickney")}, ${berthsAt("stickney")} berths): ${formatMinorCreditsCompact(stickneyLaborSavingsMinor)} less. Parts and rounds cost the same at every port.`;
  } else if (localSpec.workshopBerths === 0) {
    status = "no_local_workshop";
    statusLabel = "No Local Workshop (0 Berths)";
    advisoryNote = `${localSpec.portName} has no bay refit workshop or medical beds (${releaseFee} release fee reserve covered). Plan transit to Stickney Yards (${rateAt("stickney")}, ${berthsAt("stickney")} berths) or Ceres (${rateAt("ceres")}, ${berthsAt("ceres")} berths) for repairs.`;
  }

  return {
    localPortId,
    localPortName: localSpec.portName,
    cashMinor,
    releaseFeeMinor: PORT_RELEASE_FEE_MINOR,
    lockerOpen,
    lockerDailyRentMinor,
    lockerRent7dMinor,
    lockerArrearsMinor,
    totalCashReserveNeededMinor,
    cashCoversReleaseAndArrears,
    localWorkshopBerths: localSpec.workshopBerths,
    localWorkshopMultiplierPermille: localSpec.workshopMultiplierPermille,
    localMedicalBeds: localSpec.medicalBeds,
    laborQuoteMinor,
    stickneyLaborMinor,
    stickneyLaborSavingsMinor,
    rows,
    status,
    statusLabel,
    advisoryNote,
    checkBayCommand: "+bay ship",
    checkLockerCommand: "+locker",
    planWorkshopPortCommand: planTo(trade, "stickney", "ceres"),
  };
}

// ── Wave PX: Ground Combat Vehicle Munitions Refit Cost Estimator + Co-op Charter Dormancy & Release Forfeit Guard ──

interface GroundAmmoGoodSpec {
  goodSlug: "ammo_ap_30" | "ammo_ball_762" | "ammo_he_105" | "ammo_missile";
  label: string;
  worksRecipeId: "ap_30" | "ball_762" | "he_105" | "missile";
  batchOutputUnits: number;
  unitMassKg: number;
  unitVolumeL: number;
}

/** The rounds of the ground units. */
const WAVE_PX_GROUND_AMMO_SPECS: readonly GroundAmmoGoodSpec[] = (
  ["ap_30", "ball_762", "he_105", "missile"] as const
).map((worksRecipeId) => {
  const { label, output, output_qty } = RECIPES[worksRecipeId];
  const goodSlug = output as GroundAmmoGoodSpec["goodSlug"];
  return {
    goodSlug,
    label,
    worksRecipeId,
    batchOutputUnits: output_qty,
    unitMassKg: GOODS[goodSlug].mass_kg,
    unitVolumeL: GOODS[goodSlug].volume_l,
  };
});

interface GroundChassisAmmoLoadSpec {
  chassisId: "scout_mk1" | "line_tank" | "heavy_mk1" | "line_tank_laser";
  label: string;
  ap30Qty: number;
  ball762Boxes: number;
  he105Qty: number;
  missileQty: number;
}

/** The full magazines of each kind of hull. A laser tank and the Mk2 biped keep the 105 mm gun beside the laser. */
const WAVE_PX_GROUND_CHASSIS_LOADS: readonly GroundChassisAmmoLoadSpec[] = (
  [
    ["scout_mk1", "Mk1 Scout Car"],
    ["line_tank", "Line Tank / Escort / Biped"],
    ["heavy_mk1", "Mk1 Heavy Tank"],
    ["line_tank_laser", "Laser Tank / Biped Mk2"],
  ] as const
).map(([chassisId, label]) => {
  const { rounds } = UNITS[chassisId];
  return {
    chassisId,
    label,
    ap30Qty: rounds.ammo_ap_30 ?? 0,
    ball762Boxes: rounds.ammo_ball_762 ?? 0,
    he105Qty: rounds.ammo_he_105 ?? 0,
    missileQty: rounds.ammo_missile ?? 0,
  };
});

export interface GroundAmmoCraftRow {
  goodSlug: "ammo_ap_30" | "ammo_ball_762" | "ammo_he_105" | "ammo_missile";
  label: string;
  worksRecipeId: "ap_30" | "ball_762" | "he_105" | "missile";
  batchOutputUnits: number;
  marketBatchValueMinor: number;
  worksBatchBomMinor: number;
  worksUnitBomMinor: number;
  batchSavingsMinor: number;
  stowedUnits: number;
}

export interface GroundChassisMunitionsRow {
  chassisId: "scout_mk1" | "line_tank" | "heavy_mk1" | "line_tank_laser";
  label: string;
  fullLoadMarketMinor: number;
  fullLoadWorksBomMinor: number;
  fullLoadSavingsMinor: number;
  loadMassKg: number;
  loadVolumeL: number;
  stowedCoversFullLoad: boolean;
}

export interface GroundMunitionsRefitPlan {
  worksBatchBomMinor: number;
  ammoRows: GroundAmmoCraftRow[];
  chassisRows: GroundChassisMunitionsRow[];
  bestCraftAmmo: GroundAmmoCraftRow;
  heavyTankFullLoadMarketMinor: number;
  lineTankFullLoadMarketMinor: number;
  scoutFullLoadMarketMinor: number;
  totalStowedGroundAmmoUnits: number;
  status: "restock" | "stowed_ready";
  statusLabel: string;
  advisoryNote: string;
  quoteWorksCommand: string;
  checkMarketCommand: string;
  checkBayCommand: string;
}

export function buildGroundMunitionsRefitAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): GroundMunitionsRefitPlan {
  const stowed = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }

  // The four recipes take the same goods.
  const worksBatchBomMinor = batchInputCost(trade, "ap_30");

  const ammoBySlug = new Map<string, GroundAmmoCraftRow>();
  let totalStowedGroundAmmoUnits = 0;

  const ammoRows: GroundAmmoCraftRow[] = WAVE_PX_GROUND_AMMO_SPECS.map((spec) => {
    const marketBatchValueMinor = costOfNeed(trade, spec.goodSlug, spec.batchOutputUnits);
    const worksUnitBomMinor = Math.ceil(worksBatchBomMinor / spec.batchOutputUnits);
    const batchSavingsMinor = marketBatchValueMinor - worksBatchBomMinor;
    const stowedUnits = stowed.get(spec.goodSlug) ?? 0;
    totalStowedGroundAmmoUnits += stowedUnits;
    const row: GroundAmmoCraftRow = {
      goodSlug: spec.goodSlug,
      label: spec.label,
      worksRecipeId: spec.worksRecipeId,
      batchOutputUnits: spec.batchOutputUnits,
      marketBatchValueMinor,
      worksBatchBomMinor,
      worksUnitBomMinor,
      batchSavingsMinor,
      stowedUnits,
    };
    ammoBySlug.set(spec.goodSlug, row);
    return row;
  });

  const bestCraftAmmo =
    [...ammoRows].sort((a, b) => {
      if (b.batchSavingsMinor !== a.batchSavingsMinor) return b.batchSavingsMinor - a.batchSavingsMinor;
      return a.goodSlug.localeCompare(b.goodSlug);
    })[0] ?? ammoRows[0]!;

  const ap30Row = ammoBySlug.get("ammo_ap_30")!;
  const ballRow = ammoBySlug.get("ammo_ball_762")!;
  const he105Row = ammoBySlug.get("ammo_he_105")!;
  const missileRow = ammoBySlug.get("ammo_missile")!;

  const chassisRows: GroundChassisMunitionsRow[] = WAVE_PX_GROUND_CHASSIS_LOADS.map((ch) => {
    const fullLoadMarketMinor =
      costOfNeed(trade, "ammo_ap_30", ch.ap30Qty) +
      costOfNeed(trade, "ammo_ball_762", ch.ball762Boxes) +
      costOfNeed(trade, "ammo_he_105", ch.he105Qty) +
      costOfNeed(trade, "ammo_missile", ch.missileQty);
    const fullLoadWorksBomMinor =
      ch.ap30Qty * ap30Row.worksUnitBomMinor +
      ch.ball762Boxes * ballRow.worksUnitBomMinor +
      ch.he105Qty * he105Row.worksUnitBomMinor +
      ch.missileQty * missileRow.worksUnitBomMinor;
    const fullLoadSavingsMinor = Math.max(0, fullLoadMarketMinor - fullLoadWorksBomMinor);
    const load = (size: "mass_kg" | "volume_l"): number =>
      ch.ap30Qty * GOODS.ammo_ap_30[size] +
      ch.ball762Boxes * GOODS.ammo_ball_762[size] +
      ch.he105Qty * GOODS.ammo_he_105[size] +
      ch.missileQty * GOODS.ammo_missile[size];
    const loadMassKg = load("mass_kg");
    const loadVolumeL = load("volume_l");
    const stowedCoversFullLoad =
      ap30Row.stowedUnits >= ch.ap30Qty &&
      ballRow.stowedUnits >= ch.ball762Boxes &&
      he105Row.stowedUnits >= ch.he105Qty &&
      missileRow.stowedUnits >= ch.missileQty;
    return {
      chassisId: ch.chassisId,
      label: ch.label,
      fullLoadMarketMinor,
      fullLoadWorksBomMinor,
      fullLoadSavingsMinor,
      loadMassKg,
      loadVolumeL,
      stowedCoversFullLoad,
    };
  });

  const scoutRow = chassisRows.find((r) => r.chassisId === "scout_mk1")!;
  const lineRow = chassisRows.find((r) => r.chassisId === "line_tank")!;
  const heavyRow = chassisRows.find((r) => r.chassisId === "heavy_mk1")!;

  const lineCovered = lineRow.stowedCoversFullLoad;
  const status: GroundMunitionsRefitPlan["status"] = lineCovered ? "stowed_ready" : "restock";
  const statusLabel = lineCovered
    ? `Stowed Ready (${totalStowedGroundAmmoUnits}u)`
    : `Batch Inputs ${formatMinorCreditsCompact(worksBatchBomMinor)}, ${BEFORE_WORKS_FEE}`;
  const advisoryNote = `Full ammo loads at market: Scout ${formatMinorCreditsCompact(scoutRow.fullLoadMarketMinor)}, Line Tank ${formatMinorCreditsCompact(lineRow.fullLoadMarketMinor)}, Heavy Tank ${formatMinorCreditsCompact(heavyRow.fullLoadMarketMinor)}. Crafting ${bestCraftAmmo.worksRecipeId} at Works takes ~${formatMinorCreditsCompact(worksBatchBomMinor)} BOM ${BEFORE_WORKS_FEE} vs ${formatMinorCreditsCompact(bestCraftAmmo.marketBatchValueMinor)} market. The quote has the fee.`;

  return {
    worksBatchBomMinor,
    ammoRows,
    chassisRows,
    bestCraftAmmo,
    heavyTankFullLoadMarketMinor: heavyRow.fullLoadMarketMinor,
    lineTankFullLoadMarketMinor: lineRow.fullLoadMarketMinor,
    scoutFullLoadMarketMinor: scoutRow.fullLoadMarketMinor,
    totalStowedGroundAmmoUnits,
    status,
    statusLabel,
    advisoryNote,
    quoteWorksCommand: `+works/quote ${bestCraftAmmo.worksRecipeId}`,
    checkMarketCommand: "+market",
    checkBayCommand: "+bay ship",
  };
}

/** How long a Co-op ship may lie at a berth before the charter ends. An IC day is a real hour (24:1). */
const COOP_DORMANCY_REAL_DAYS = COOP.dormancy_real_days;
const COOP_DORMANCY_IC_DAYS = COOP_DORMANCY_REAL_DAYS * 24;
const COOP_FORFEIT_WARN_MINOR = 50_000; // 500.00cr

export interface CoopReleaseGateRow {
  gateId: "docked_ceres" | "hold_empty" | "bay_clear";
  label: string;
  passed: boolean;
  detail: string;
}

export interface CoopDormancyAndReleaseGuardPlan {
  dormancyRealDays: number;
  dormancyIcDays: number;
  charterStatus: string;
  isAtCeres: boolean;
  nonConsumableCargoUnits: number;
  hasOpenBayOrder: boolean;
  propellantTonnesAboard: number;
  provisionsDaysAboard: number;
  forfeitValueMinor: number;
  gates: CoopReleaseGateRow[];
  blockerCount: number;
  status:
    | "graduated_or_owned"
    | "no_active_charter"
    | "release_blocked"
    | "high_forfeit_exposure"
    | "release_ready_low_forfeit";
  statusLabel: string;
  advisoryNote: string;
  checkCoopCommand: string;
  checkOrdersCommand: string;
  planCeresCommand: string;
}

export function buildCoopDormancyAndReleaseGuard(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  coop?: ParsedCoopStatement | null,
  bayReport?: ParsedBayReport | null,
): CoopDormancyAndReleaseGuardPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const isAtCeres = localPortId === "ceres";
  const charterStatus = coop?.hasStatement ? coop.charterStatus : "unknown";

  let nonConsumableCargoUnits = 0;
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (q > 0 && s !== "propellant" && s !== "provisions") {
      nonConsumableCargoUnits += q;
    }
  }

  const hasOpenBayOrder = Boolean(bayReport?.hasReport && bayReport.activeOrderStatus === "open");

  const propellantTonnesAboard = Math.floor(Math.max(0, Math.trunc(trade?.stowage?.propellantKg ?? 0)) / 1_000);
  let provisionsDaysAboard = Math.max(0, Math.trunc(trade?.stowage?.provisionsCrewDays ?? 0));
  if (provisionsDaysAboard === 0) {
    for (const sLine of trade?.stowage?.supplyLines ?? []) {
      const s = (sLine.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
      if (s === "provisions") provisionsDaysAboard += Math.max(0, Math.trunc(sLine.qty || 0));
    }
  }

  const forfeitValueMinor =
    costOfNeed(trade, "propellant", propellantTonnesAboard) + costOfNeed(trade, "provisions", provisionsDaysAboard);

  const gates: CoopReleaseGateRow[] = [
    {
      gateId: "docked_ceres",
      label: "Docked at Ceres Freeport",
      passed: isAtCeres,
      detail: isAtCeres
        ? "Docked at Ceres (Co-op registry desk)"
        : "Must return and dock at Ceres to hand back or release charter",
    },
    {
      gateId: "hold_empty",
      label: "Empty Cargo Hold",
      passed: nonConsumableCargoUnits === 0,
      detail:
        nonConsumableCargoUnits === 0
          ? "Cargo hold empty"
          : `${nonConsumableCargoUnits}u cargo still stowed (must unload before release)`,
    },
    {
      gateId: "bay_clear",
      label: "No Open Bay Work",
      passed: !hasOpenBayOrder,
      detail: hasOpenBayOrder
        ? "Open bay work order must finish or be canceled first"
        : "No open bay work order (return any leased bay rigs before +coop/release)",
    },
  ];
  const blockerCount = gates.filter((g) => !g.passed).length;

  let status: CoopDormancyAndReleaseGuardPlan["status"] = "release_ready_low_forfeit";
  let statusLabel = "Release Ready · Low Forfeit";
  let advisoryNote = `Co-op charter recalls after ${COOP_DORMANCY_REAL_DAYS} real days (${COOP_DORMANCY_IC_DAYS} IC days) without a departure (your stake stays yours, but ${propellantTonnesAboard}t fuel + ${provisionsDaysAboard}d stores = ${formatMinorCreditsCompact(forfeitValueMinor)} stay aboard). All Ceres return gates are clear.`;

  if (charterStatus === "bought_out") {
    status = "graduated_or_owned";
    statusLabel = "Graduated · Dormancy Immune";
    advisoryNote = `Charter bought out — hull title is yours and exempt from the ${COOP_DORMANCY_REAL_DAYS} real-day (${COOP_DORMANCY_IC_DAYS} IC-day) Co-op dormancy recall clock.`;
  } else if (coop?.noCharter || charterStatus === "ended") {
    status = "no_active_charter";
    statusLabel = "No Active Charter";
    advisoryNote = `No live First Captain charter detected. Co-op charters recall after ${COOP_DORMANCY_REAL_DAYS} real days (${COOP_DORMANCY_IC_DAYS} IC days) without departure; stake stays yours while fuel & stores stay with the hull.`;
  } else if (blockerCount > 0) {
    status = "release_blocked";
    statusLabel = `${blockerCount} Release Gate(s) Open`;
    const blockedLabels = gates.filter((g) => !g.passed).map((g) => g.label).join(", ");
    advisoryNote = `Charter recall/release clock is ${COOP_DORMANCY_REAL_DAYS} real days (${COOP_DORMANCY_IC_DAYS} IC days) without departure; ${blockerCount} return gate(s) open (${blockedLabels}). Onboard fuel (${propellantTonnesAboard}t) + stores (${provisionsDaysAboard}d) worth ${formatMinorCreditsCompact(forfeitValueMinor)} would stay with the hull.`;
  } else if (forfeitValueMinor >= COOP_FORFEIT_WARN_MINOR) {
    status = "high_forfeit_exposure";
    statusLabel = `Forfeit Risk ${formatMinorCreditsCompact(forfeitValueMinor)}`;
    advisoryNote = `Docked at Ceres with empty hold, but ${propellantTonnesAboard}t fuel + ${provisionsDaysAboard}d stores (${formatMinorCreditsCompact(forfeitValueMinor)}) are forfeit inside the hull on +coop/release or ${COOP_DORMANCY_REAL_DAYS}d (${COOP_DORMANCY_IC_DAYS} IC-day) dormancy recall — burn down or depart first!`;
  }

  return {
    dormancyRealDays: COOP_DORMANCY_REAL_DAYS,
    dormancyIcDays: COOP_DORMANCY_IC_DAYS,
    charterStatus,
    isAtCeres,
    nonConsumableCargoUnits,
    hasOpenBayOrder,
    propellantTonnesAboard,
    provisionsDaysAboard,
    forfeitValueMinor,
    gates,
    blockerCount,
    status,
    statusLabel,
    advisoryNote,
    checkCoopCommand: "+coop",
    checkOrdersCommand: "+ship/orders",
    planCeresCommand: planTo(trade, "ceres"),
  };
}

// ── Wave PY: Multi-Port Refinery & Process Mill Feedstock Arbitrage + Sensor & EW Refit Pod Comparison Advisor ──

const strategicAt = (portId: PortId): number => postedBid(portId, "strategic_ore")!.price_minor;

interface ProcessMillFeedstockSpec {
  id: string;
  portId: string;
  portName: string;
  orgName: string;
  feedstockSlug: string;
  outputSummary: string;
  authoredBidMinor: number;
  intakeCap: number;
  refreshPerIcDay: number;
  cheapestSourcePort: string;
  cheapestSourceAskMinor: number;
}

/** The houses past Ceres that buy what their own mills take. */
const WAVE_PY_PROCESS_MILLS: readonly ProcessMillFeedstockSpec[] = (
  [
    ["stickney", "strategic_ore"],
    ["luna", "strategic_ore"],
    ["stickney", "metals"],
    ["luna", "metals"],
    ["stickney", "volatiles"],
    ["luna", "carbon_feedstock"],
    ["titan", "carbon_ore"],
  ] as const
).map(([portId, feedstockSlug]) => {
  const mill = PORTS[portId].mills.find((row) => row.takes === feedstockSlug || row.with === feedstockSlug);
  // Of two houses that bid, the one whose mill takes the good.
  const bid =
    PORTS[portId].bids.find((row) => row.good === feedstockSlug && row.org === mill?.org) ??
    postedBid(portId, feedstockSlug)!;
  const source = bestPostedAsk(feedstockSlug)!;
  const makes = mill
    ? `${mill.in_qty} ${mill.takes}${mill.with ? ` + ${mill.with_qty} ${mill.with}` : ""} -> ${mill.out_qty.toLocaleString("en-US")} ${mill.makes}`
    : `Sold on, not milled (${bid.cap.toLocaleString("en-US")}t cap)`;
  return {
    id: `${portId}_${feedstockSlug === "strategic_ore" ? "strategic" : feedstockSlug}`,
    portId,
    portName: PORTS[portId].name,
    orgName: bid.buyer,
    feedstockSlug,
    outputSummary: makes,
    authoredBidMinor: bid.price_minor,
    intakeCap: bid.cap,
    refreshPerIcDay: bid.per_ic_day,
    cheapestSourcePort: source.port,
    cheapestSourceAskMinor: source.minor,
  };
});

export interface ProcessMillFeedstockRow {
  id: string;
  portId: string;
  portName: string;
  orgName: string;
  feedstockSlug: string;
  outputSummary: string;
  effectiveBidMinor: number;
  sourceAskMinor: number;
  unitSpreadMinor: number;
  intakeCap: number;
  refreshPerIcDay: number;
  dailySpreadValueMinor: number;
  stowedQty: number;
  stowedRevenueMinor: number;
  planCommand: string;
}

export interface ProcessMillFeedstockPlan {
  rows: ProcessMillFeedstockRow[];
  topArbitrageRow: ProcessMillFeedstockRow;
  matchedStowedRow: ProcessMillFeedstockRow | null;
  status: "stowed_mill_match" | "mill_arbitrage_open";
  statusLabel: string;
  advisoryNote: string;
  planBestMillCommand: string;
  checkMarketCommand: string;
  checkDepthCommand: string;
}

export function buildProcessMillFeedstockAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): ProcessMillFeedstockPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const stowed = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }

  const resolvePortBid = (portId: string, goodSlug: string, fallbackBid: number): PricedUnits => {
    const quotes = trade?.marketBulletins?.byGood?.[goodSlug] ?? [];
    for (const q of quotes) {
      const pid = normalizeSpreadPortKey(q.portId || q.venue, q.portName);
      if (pid === portId && q.bestBidMinor && q.bestBidMinor > 0) return { unitMinor: q.bestBidMinor, qty: q.bidQty };
    }
    return { unitMinor: fallbackBid, qty: Number.POSITIVE_INFINITY };
  };

  const rows: ProcessMillFeedstockRow[] = WAVE_PY_PROCESS_MILLS.map((m) => {
    const millBid = resolvePortBid(m.portId, m.feedstockSlug, m.authoredBidMinor);
    const effectiveBidMinor = millBid.unitMinor;
    const sourceAskMinor =
      sourceUnitMinor(trade, m.feedstockSlug, m.refreshPerIcDay || m.intakeCap) ?? m.cheapestSourceAskMinor;
    const unitSpreadMinor = effectiveBidMinor - sourceAskMinor;
    const dailySpreadValueMinor = unitSpreadMinor > 0 ? unitSpreadMinor * m.refreshPerIcDay : 0;
    const stowedQty = stowed.get(m.feedstockSlug) ?? 0;
    const stowedRevenueMinor = Math.min(stowedQty, millBid.qty) * effectiveBidMinor;
    return {
      id: m.id,
      portId: m.portId,
      portName: m.portName,
      orgName: m.orgName,
      feedstockSlug: m.feedstockSlug,
      outputSummary: m.outputSummary,
      effectiveBidMinor,
      sourceAskMinor,
      unitSpreadMinor,
      intakeCap: m.intakeCap,
      refreshPerIcDay: m.refreshPerIcDay,
      dailySpreadValueMinor,
      stowedQty,
      stowedRevenueMinor,
      planCommand: planTo(trade, m.portId),
    };
  });

  rows.sort((a, b) => {
    if (b.dailySpreadValueMinor !== a.dailySpreadValueMinor) return b.dailySpreadValueMinor - a.dailySpreadValueMinor;
    if (b.unitSpreadMinor !== a.unitSpreadMinor) return b.unitSpreadMinor - a.unitSpreadMinor;
    return a.id.localeCompare(b.id);
  });

  const topArbitrageRow = rows[0]!;
  const matchedStowedRow =
    [...rows]
      .filter((r) => r.stowedQty > 0)
      .sort((a, b) => {
        if (b.stowedRevenueMinor !== a.stowedRevenueMinor) return b.stowedRevenueMinor - a.stowedRevenueMinor;
        return b.effectiveBidMinor - a.effectiveBidMinor;
      })[0] ?? null;

  const target = matchedStowedRow ?? topArbitrageRow;
  const topIntake =
    topArbitrageRow.refreshPerIcDay > 0
      ? `${topArbitrageRow.refreshPerIcDay}t/d intake`
      : `takes ${topArbitrageRow.intakeCap.toLocaleString("en-US")} t, no refill`;
  const status: ProcessMillFeedstockPlan["status"] = matchedStowedRow ? "stowed_mill_match" : "mill_arbitrage_open";
  const statusLabel = matchedStowedRow
    ? `Stowed Mill Match (${formatMinorCreditsCompact(matchedStowedRow.stowedRevenueMinor)})`
    : `Top Mill +${formatMinorCreditsCompact(Math.max(0, topArbitrageRow.unitSpreadMinor))}/t`;
  const advisoryNote = matchedStowedRow
    ? `Your ${matchedStowedRow.stowedQty}t ${matchedStowedRow.feedstockSlug} fetches ${formatMinorCreditsCompact(matchedStowedRow.effectiveBidMinor)}/t (${formatMinorCreditsCompact(matchedStowedRow.stowedRevenueMinor)} total) at ${matchedStowedRow.orgName} (${matchedStowedRow.portName}: ${matchedStowedRow.outputSummary}).`
    : `Top outer-port mill spread: ${topArbitrageRow.feedstockSlug} to ${topArbitrageRow.orgName} (${topArbitrageRow.portName}) @ ${formatMinorCreditsCompact(topArbitrageRow.effectiveBidMinor)}/t (+${formatMinorCreditsCompact(Math.max(0, topArbitrageRow.unitSpreadMinor))}/t, ${topIntake}). Stickney also pays ${formatWholeCredits(strategicAt("stickney"))}/t for strategic_ore (+${formatWholeCredits(strategicAt("stickney") - strategicAt("ceres"))} vs Ceres).`;

  return {
    rows,
    topArbitrageRow,
    matchedStowedRow,
    status,
    statusLabel,
    advisoryNote,
    planBestMillCommand: target.planCommand,
    checkMarketCommand: "+market",
    checkDepthCommand: `+market/depth tacsim:${target.feedstockSlug}`,
  };
}

const JAMMING = SENSORS.ecm_mk1.jamming;
const RECOVERY = SENSORS.eccm_mk1.recovery;
const sightWords = (id: "visual_mk1" | "thermal_mk1"): string => {
  const { range_cells, attenuation, classify_ms, heavy_woods_permille } = SENSORS[id];
  return `${range_cells * 10}m range, ${attenuation} atten, ${classify_ms / 1000}s classify; ${heavy_woods_permille}‰`;
};

interface SensorEwPodSpec {
  partId: string;
  shortId: "visual_mk1" | "thermal_mk1" | "ecm_mk1" | "eccm_mk1";
  label: string;
  worksRecipeId: "sight_visual" | "sight_thermal" | "pod_ecm" | "pod_eccm";
  batchOutputUnits: number;
  workUnits: number;
  strategicOreQty: number;
  boardsQty: number;
  partsQty: number;
  refMinor: number;
  vendorBuybackMinor: number;
  massKg: number;
  volumeL: number;
  tacticalSummary: string;
}

/** The sights and pods: how far each sees in meters, how much cover it sees through, and how long it takes to name a unit. */
const WAVE_PY_SENSOR_EW_PODS: readonly SensorEwPodSpec[] = (
  [
    ["visual_mk1", "Mk1 Visual Sight", "sight_visual", `${sightWords("visual_mk1")} heavy woods sig`],
    ["thermal_mk1", "Mk1 Thermal Sight", "sight_thermal", `${sightWords("thermal_mk1")} heavy woods (sees through foliage)`],
    [
      "ecm_mk1",
      "Mk1 ECM Jamming Pod",
      "pod_ecm",
      `${JAMMING.radius_cells * 10}m bubble, -${JAMMING.attenuation_cost} atten, ${JAMMING.signature_permille}‰ sig clamp (540m visual cut to 81m)`,
    ],
    [
      "eccm_mk1",
      "Mk1 ECCM Filter Pod",
      "pod_eccm",
      `+${RECOVERY.attenuation_recovery} atten recovery (negates 1 ECM pod), +${RECOVERY.signature_recovery_permille}‰ sig recovery (81m -> 121m)`,
    ],
  ] as const
).map(([shortId, label, worksRecipeId, tacticalSummary]) => {
  const { partId, massKg, volumeL, referenceMinor, buybackMinor, outputQty, workUnits } = partMade(worksRecipeId);
  return {
    partId,
    shortId,
    label,
    worksRecipeId,
    batchOutputUnits: outputQty,
    workUnits,
    strategicOreQty: inputQty(worksRecipeId, "strategic_ore"),
    boardsQty: inputQty(worksRecipeId, "instrument_boards"),
    partsQty: inputQty(worksRecipeId, "industrial_parts"),
    refMinor: referenceMinor,
    vendorBuybackMinor: buybackMinor,
    massKg,
    volumeL,
    tacticalSummary,
  };
});

export interface SensorEwPodRow {
  partId: string;
  shortId: "visual_mk1" | "thermal_mk1" | "ecm_mk1" | "eccm_mk1";
  label: string;
  worksRecipeId: "sight_visual" | "sight_thermal" | "pod_ecm" | "pod_eccm";
  batchOutputUnits: number;
  workUnits: number;
  batchBomMinor: number;
  unitCraftBomMinor: number;
  refMinor: number;
  vendorBuybackMinor: number;
  batchBuybackMarginMinor: number;
  massKg: number;
  volumeL: number;
  stowedQty: number;
  tacticalSummary: string;
}

export interface SensorEwRefitPlan {
  rows: SensorEwPodRow[];
  topCraftPod: SensorEwPodRow;
  totalStowedPods: number;
  stowedBuybackValueMinor: number;
  vendorDailyBuybackCapPerPod: number;
  status: "stowed_pods_liquidate" | "works_pod_margin";
  statusLabel: string;
  advisoryNote: string;
  quoteTopPodCommand: string;
  checkBayCommand: string;
  checkVendorsCommand: string;
}

export function buildSensorEwRefitAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SensorEwRefitPlan {
  const stowed = new Map<string, number>();
  for (const c of trade?.stowage?.cargoLines ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }
  for (const c of trade?.locker?.items ?? []) {
    const s = (c.good || "").trim().toLowerCase().replace(/^tacsim:/, "");
    const q = Math.max(0, Math.trunc(c.qty || 0));
    if (s && q > 0) stowed.set(s, (stowed.get(s) ?? 0) + q);
  }

  let totalStowedPods = 0;
  let stowedBuybackValueMinor = 0;

  const rows: SensorEwPodRow[] = WAVE_PY_SENSOR_EW_PODS.map((p) => {
    const batchBomMinor =
      costOfNeed(trade, "strategic_ore", p.strategicOreQty) +
      costOfNeed(trade, "instrument_boards", p.boardsQty) +
      costOfNeed(trade, "industrial_parts", p.partsQty);
    const unitCraftBomMinor = Math.ceil(batchBomMinor / p.batchOutputUnits);
    const batchBuybackMarginMinor = p.vendorBuybackMinor * p.batchOutputUnits - batchBomMinor;
    const stowedQty = stowed.get(p.partId) ?? 0;
    totalStowedPods += stowedQty;
    stowedBuybackValueMinor += stowedQty * p.vendorBuybackMinor;
    return {
      partId: p.partId,
      shortId: p.shortId,
      label: p.label,
      worksRecipeId: p.worksRecipeId,
      batchOutputUnits: p.batchOutputUnits,
      workUnits: p.workUnits,
      batchBomMinor,
      unitCraftBomMinor,
      refMinor: p.refMinor,
      vendorBuybackMinor: p.vendorBuybackMinor,
      batchBuybackMarginMinor,
      massKg: p.massKg,
      volumeL: p.volumeL,
      stowedQty,
      tacticalSummary: p.tacticalSummary,
    };
  });

  const topCraftPod =
    [...rows].sort((a, b) => {
      if (b.batchBuybackMarginMinor !== a.batchBuybackMarginMinor) {
        return b.batchBuybackMarginMinor - a.batchBuybackMarginMinor;
      }
      return a.shortId.localeCompare(b.shortId);
    })[0] ?? rows[0]!;

  const status: SensorEwRefitPlan["status"] = totalStowedPods > 0 ? "stowed_pods_liquidate" : "works_pod_margin";
  const statusLabel =
    totalStowedPods > 0
      ? `${totalStowedPods} Pod(s) Stowed (${formatMinorCreditsCompact(stowedBuybackValueMinor)})`
      : `${topCraftPod.label}: ${formatMinorCreditsCompact(topCraftPod.unitCraftBomMinor)}/Pod ${BEFORE_WORKS_FEE}`;
  const advisoryNote =
    totalStowedPods > 0
      ? `You hold ${totalStowedPods} sensor/EW pod(s) worth ${formatMinorCreditsCompact(stowedBuybackValueMinor)} at the vendors' posted buyback (Occator/Stickney Yards accept 1/IC day, cap ${PART_BUYBACK_CAP} per part) or fit via +bay ship.`
      : `Works batch ${topCraftPod.worksRecipeId} yields ${topCraftPod.batchOutputUnits}× ${topCraftPod.label} for ${formatMinorCreditsCompact(topCraftPod.batchBomMinor)} BOM ${BEFORE_WORKS_FEE} (${formatMinorCreditsCompact(topCraftPod.unitCraftBomMinor)}/pod vs ${formatMinorCreditsCompact(topCraftPod.vendorBuybackMinor)} vendor buyback, ${formatMinorCreditsCompact(topCraftPod.refMinor)} ref). ECM cuts visual 540m -> 81m; ECCM restores 121m.`;

  return {
    rows,
    topCraftPod,
    totalStowedPods,
    stowedBuybackValueMinor,
    vendorDailyBuybackCapPerPod: PART_BUYBACK_CAP,
    status,
    statusLabel,
    advisoryNote,
    quoteTopPodCommand: `+works/quote ${topCraftPod.worksRecipeId}`,
    checkBayCommand: "+bay ship",
    checkVendorsCommand: "+market/vendors",
  };
}

// ── Wave PZ: Bulk Cargo Density Cube-Out vs Weigh-Out Optimizer + Heavy Recovery & Salvage Fleet Comparison Advisor ──

interface CargoDensityGoodSpec {
  goodSlug: string;
  label: string;
  volLPerTonne: number;
  oreOnly: boolean;
}

/** What a tonne of each good takes in the hold, the densest first. */
const WAVE_PZ_CARGO_DENSITIES: readonly CargoDensityGoodSpec[] = (
  [
    ["structural_alloys", "Structural Alloys"],
    ["metals", "Metal Concentrate"],
    ["metal_ore", "Metal Ore"],
    ["carbon_feedstock", "Carbon Feedstock"],
    ["strategic_ore", "Strategic Ore"],
    ["ice_ore", "Ice Ore"],
    ["carbon_ore", "Carbon Ore"],
    ["volatiles", "Volatiles (Ice)"],
    ["industrial_parts", "Industrial Parts"],
    ["instrument_boards", "Instrument Boards"],
  ] as const
)
  .map(([goodSlug, label]) => ({
    goodSlug,
    label,
    volLPerTonne: GOODS[goodSlug].volume_l,
    oreOnly: GOODS[goodSlug].stowage === "stow.ore",
  }))
  .sort((a, b) => a.volLPerTonne - b.volLPerTonne);

export interface CargoDensityGoodRow {
  goodSlug: string;
  label: string;
  volLPerTonne: number;
  soloMaxTonnes: number;
  massUtilPct: number;
  volumeUtilPct: number;
  limitKind: "weigh_out" | "cube_out" | "balanced";
}

export interface BalancedCargoPairSplit {
  pairId: string;
  laneLabel: string;
  denseGood: string;
  bulkyGood: string;
  denseTonnes: number;
  bulkyTonnes: number;
  totalTonnes: number;
  totalVolumeL: number;
  soloBulkyMaxTonnes: number;
  extraTonnesUtilized: number;
}

export interface CargoDensityCubeOutPlan {
  holdCapTonnes: number;
  holdCapL: number;
  holdNeutralLPerT: number;
  liveCargoKg: number;
  liveCargoL: number;
  liveDensityLPerT: number | null;
  goodRows: CargoDensityGoodRow[];
  pairSplits: BalancedCargoPairSplit[];
  status: "hold_cubing_out" | "hold_weighing_out" | "hold_balanced" | "empty_pairing_ready";
  statusLabel: string;
  advisoryNote: string;
  checkShipCommand: string;
  checkMarketCommand: string;
  checkChartCommand: string;
}

const perTonne = (good: GoodId): string => `${GOODS[good].volume_l.toLocaleString("en-US")} L/t`;

function solveBalancedDensitySplit(
  pairId: string,
  laneLabel: string,
  denseGood: GoodId,
  bulkyGood: GoodId,
  capTonnes: number,
  capL: number,
): BalancedCargoPairSplit {
  const denseLPerT = GOODS[denseGood].volume_l;
  const bulkyLPerT = GOODS[bulkyGood].volume_l;
  // Solve denseLPerT * d + bulkyLPerT * (capTonnes - d) = capL
  const denom = Math.max(1, bulkyLPerT - denseLPerT);
  const rawDense = Math.ceil((bulkyLPerT * capTonnes - capL) / denom);
  const denseTonnes = Math.max(0, Math.min(capTonnes, rawDense));
  const bulkyTonnes = Math.max(0, capTonnes - denseTonnes);
  const totalTonnes = denseTonnes + bulkyTonnes;
  const totalVolumeL = denseTonnes * denseLPerT + bulkyTonnes * bulkyLPerT;
  const soloBulkyMaxTonnes = Math.min(capTonnes, Math.floor(capL / bulkyLPerT));
  const extraTonnesUtilized = Math.max(0, totalTonnes - soloBulkyMaxTonnes);
  return {
    pairId,
    laneLabel,
    denseGood,
    bulkyGood,
    denseTonnes,
    bulkyTonnes,
    totalTonnes,
    totalVolumeL,
    soloBulkyMaxTonnes,
    extraTonnesUtilized,
  };
}

export function buildCargoDensityCubeOutOptimizer(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): CargoDensityCubeOutPlan {
  const isDrayP = shipUnitKey(trade) === "dray_p";
  const { cargo_kg: defaultCapKg, cargo_l: defaultCapL } = isDrayP ? UNITS.dray_p : UNITS.dray;

  const capKg = Math.max(1_000, Math.trunc(trade?.stowage?.cargoMaxKg || defaultCapKg));
  const capL = Math.max(1_000, Math.trunc(trade?.stowage?.cargoMaxL || defaultCapL));
  const holdCapTonnes = Math.max(1, Math.floor(capKg / 1_000));
  const holdNeutralLPerT = Math.round(capL / holdCapTonnes);

  const liveCargoKg = Math.max(0, Math.trunc(trade?.stowage?.cargoKg ?? 0));
  const liveCargoL = Math.max(0, Math.trunc(trade?.stowage?.cargoL ?? 0));
  const liveDensityLPerT = liveCargoKg > 0 && liveCargoL > 0 ? Math.round((liveCargoL * 1_000) / liveCargoKg) : null;

  const goodRows: CargoDensityGoodRow[] = WAVE_PZ_CARGO_DENSITIES.map((g) => {
    const soloMaxTonnes = Math.min(holdCapTonnes, Math.floor(capL / g.volLPerTonne));
    const massUtilPct = Math.round((soloMaxTonnes * 100) / holdCapTonnes);
    const volumeUtilPct = Math.min(100, Math.round((soloMaxTonnes * g.volLPerTonne * 100) / capL));
    const limitKind: CargoDensityGoodRow["limitKind"] =
      g.volLPerTonne > holdNeutralLPerT
        ? "cube_out"
        : g.volLPerTonne < holdNeutralLPerT
          ? "weigh_out"
          : "balanced";
    return {
      goodSlug: g.goodSlug,
      label: g.label,
      volLPerTonne: g.volLPerTonne,
      soloMaxTonnes,
      massUtilPct,
      volumeUtilPct,
      limitKind,
    };
  });

  const pairSplits: BalancedCargoPairSplit[] = [
    solveBalancedDensitySplit("ceres_stickney", "Ceres -> Stickney", "metals", "volatiles", holdCapTonnes, capL),
    solveBalancedDensitySplit("stickney_ceres", "Stickney -> Ceres", "structural_alloys", "industrial_parts", holdCapTonnes, capL),
    solveBalancedDensitySplit("luna_deimos", "Luna -> Deimos", "structural_alloys", "instrument_boards", holdCapTonnes, capL),
  ];

  const retSplit = pairSplits[1]!;
  const outSplit = pairSplits[0]!;

  let status: CargoDensityCubeOutPlan["status"] = "empty_pairing_ready";
  let statusLabel = `Hold ${holdNeutralLPerT} L/t · Pair ${retSplit.denseTonnes}t/${retSplit.bulkyTonnes}t`;
  let advisoryNote = `${holdCapTonnes}t/${Math.round(capL / 1000)}m³ hold (${holdNeutralLPerT} L/t neutral): solo industrial_parts cubes out at ${retSplit.soloBulkyMaxTonnes}t & boards at ${pairSplits[2]!.soloBulkyMaxTonnes}t. Pair ${retSplit.denseTonnes}t alloys + ${retSplit.bulkyTonnes}t parts (Stickney->Ceres) or ${outSplit.denseTonnes}t metals + ${outSplit.bulkyTonnes}t volatiles (Ceres->Stickney) for 100% mass & volume!`;

  if (liveDensityLPerT !== null) {
    if (liveDensityLPerT > holdNeutralLPerT + 200) {
      status = "hold_cubing_out";
      statusLabel = `Cubing Out (${liveDensityLPerT} L/t)`;
      advisoryNote = `Current cargo averages ${liveDensityLPerT} L/t vs ${holdNeutralLPerT} L/t hold ratio — volume will cap before mass. Top off remaining capacity with dense alloys (${perTonne("structural_alloys")}), metals (${perTonne("metals")}), or carbon_feedstock (${perTonne("carbon_feedstock")}).`;
    } else if (liveDensityLPerT < holdNeutralLPerT - 200) {
      status = "hold_weighing_out";
      statusLabel = `Weighing Out (${liveDensityLPerT} L/t)`;
      advisoryNote = `Current cargo averages ${liveDensityLPerT} L/t vs ${holdNeutralLPerT} L/t hold ratio — mass will cap with spare cubic volume. Pair with bulky industrial_parts (${perTonne("industrial_parts")}), boards (${perTonne("instrument_boards")}), or volatiles (${perTonne("volatiles")}).`;
    } else {
      status = "hold_balanced";
      statusLabel = `Balanced Hold (${liveDensityLPerT} L/t)`;
      advisoryNote = `Current hold density (${liveDensityLPerT} L/t) closely matches your ${holdNeutralLPerT} L/t hold ratio — maximizing both tonnage and cubic volume simultaneously.`;
    }
  }

  return {
    holdCapTonnes,
    holdCapL: capL,
    holdNeutralLPerT,
    liveCargoKg,
    liveCargoL,
    liveDensityLPerT,
    goodRows,
    pairSplits,
    status,
    statusLabel,
    advisoryNote,
    checkShipCommand: "+ship",
    checkMarketCommand: "+market",
    checkChartCommand: "+chart",
  };
}

const LINE_TANK_T = tonnes(UNITS.line_tank.dry_mass_kg);
const DRAY_P_BAY = UNITS.dray_p.bay!;
const LIFTER_BAY = `${tonnes(UNITS.tycho_lifter.bay!.mass_kg)}t/${(UNITS.tycho_lifter.bay!.volume_l / 1000).toLocaleString("en-US")}m³`;

interface RecoveryAssetTierSpec {
  id: "tv_prospector" | "tv_tender" | "tv_wrecker" | "tycho_crawler" | "tycho_lifter";
  label: string;
  acquisitionMode: "occator_lease" | "heavy_yard_build";
  dryMassTonnes: number;
  towCapTonnes: number;
  leaseUpfrontMinor: number;
  yardAlloysQty: number;
  yardPartsQty: number;
  workUnits: number;
  capabilityNote: string;
}

/** What can fetch a wreck, from the lightest: Occator rents out the first three, and a heavy yard builds the others. */
const WAVE_PZ_RECOVERY_TIERS: readonly RecoveryAssetTierSpec[] = (
  [
    ["tv_prospector", "Prospector Rig", "prospector", "recovers drones & light prospectors"],
    ["tv_tender", "Tender Support TV", "tender", `${tonnes(UNITS.tv_tender.stores_kg)}t/${UNITS.tv_tender.stores_l / 1000}kL field repair bale`],
    ["tv_wrecker", "Wrecker Recovery TV", "wrecker", `takes raider Line Tanks (${LINE_TANK_T}t); rides Dray-P ${tonnes(DRAY_P_BAY.mass_kg)}t bay beside prospector`],
    ["tycho_crawler", "Tycho Recovery Crawler", null, "recovers fueled Dray-P with bay rigs aboard"],
    ["tycho_lifter", "Tycho Heavy Lifter", null, `${LIFTER_BAY} bay (crawler + hauler casualty); Stickney Heavy Yard`],
  ] as const
).map(([id, label, word, use]) => {
  const unit = UNITS[id];
  const lease = word && leaseOf(word);
  const { alloysQty, partsQty, workUnits } = yardBill(id);
  // The lifter carries what it fetches, and tows nothing.
  const towCapTonnes = tonnes(id === "tycho_lifter" ? unit.bay!.mass_kg : unit.tow_kg);
  return {
    id,
    label,
    acquisitionMode: lease ? "occator_lease" : "heavy_yard_build",
    dryMassTonnes: tonnes(unit.dry_mass_kg),
    towCapTonnes,
    leaseUpfrontMinor: lease ? lease.fee_minor + lease.deposit_minor : 0,
    yardAlloysQty: alloysQty,
    yardPartsQty: partsQty,
    workUnits,
    capabilityNote: id === "tycho_lifter" ? use : `${towCapTonnes}t tow: ${use}`,
  };
});

export interface RecoveryFleetTierRow {
  id: "tv_prospector" | "tv_tender" | "tv_wrecker" | "tycho_crawler" | "tycho_lifter";
  label: string;
  acquisitionMode: "occator_lease" | "heavy_yard_build";
  dryMassTonnes: number;
  towCapTonnes: number;
  leaseUpfrontMinor: number;
  /** The bulk materials of a new hull, without its parts and the yard fee. */
  yardBomMinor: number;
  workUnits: number;
  capabilityNote: string;
}

export interface HeavyRecoveryFleetPlan {
  cashMinor: number;
  rows: RecoveryFleetTierRow[];
  wreckerLeaseMinor: number;
  tychoCrawlerBomMinor: number;
  tychoLifterBomMinor: number;
  cashCoversWreckerLease: boolean;
  ceresHouseMarks: string;
  status: "wrecker_lease_funded" | "use_tycho_house";
  statusLabel: string;
  advisoryNote: string;
  checkSalvageCommand: string;
  quoteCrawlerCommand: string;
  checkTvCommand: string;
}

export function buildHeavyRecoveryFleetAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): HeavyRecoveryFleetPlan {
  const cashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));
  const rows: RecoveryFleetTierRow[] = WAVE_PZ_RECOVERY_TIERS.map((t) => {
    const yardBomMinor =
      costOfNeed(trade, "structural_alloys", t.yardAlloysQty) + costOfNeed(trade, "industrial_parts", t.yardPartsQty);
    return {
      id: t.id,
      label: t.label,
      acquisitionMode: t.acquisitionMode,
      dryMassTonnes: t.dryMassTonnes,
      towCapTonnes: t.towCapTonnes,
      leaseUpfrontMinor: t.leaseUpfrontMinor,
      yardBomMinor,
      workUnits: t.workUnits,
      capabilityNote: t.capabilityNote,
    };
  });

  const wreckerRow = rows.find((r) => r.id === "tv_wrecker")!;
  const crawlerRow = rows.find((r) => r.id === "tycho_crawler")!;
  const lifterRow = rows.find((r) => r.id === "tycho_lifter")!;
  const cashCoversWreckerLease = cashMinor >= wreckerRow.leaseUpfrontMinor;
  const tychoPairNote = `A Stickney Heavy Yard Crawler (${crawlerRow.towCapTonnes}t tow) takes ${formatMinorCreditsCompact(crawlerRow.yardBomMinor)} and a Lifter (${LIFTER_BAY} bay) ${formatMinorCreditsCompact(lifterRow.yardBomMinor)} of ${BULK_MATERIALS_ONLY}. Quote Crawler has the whole bill.`;

  let status: HeavyRecoveryFleetPlan["status"] = "use_tycho_house";
  let statusLabel = "Use Tycho Mutual House";
  let advisoryNote = `Hauler casualties (>${wreckerRow.towCapTonnes}t) exceed Occator TVs (Wrecker ${wreckerRow.towCapTonnes}t max = raider Line Tank ${LINE_TANK_T}t @ ${formatWholeCredits(wreckerRow.leaseUpfrontMinor)} lease). Tycho Mutual at Ceres (TMA-LF-01 / TMA-CR-01, ${crawlerRow.towCapTonnes}t crawler tow) handles heavy lifts. ${tychoPairNote}`;

  if (cashCoversWreckerLease) {
    status = "wrecker_lease_funded";
    statusLabel = `Wrecker Lease Funded (${wreckerRow.towCapTonnes}t Tow)`;
    advisoryNote = `Cash covers Occator Wrecker lease (${formatMinorCreditsCompact(wreckerRow.leaseUpfrontMinor)}, ${wreckerRow.towCapTonnes}t tow — hauls raider ${LINE_TANK_T}t Line Tanks & fits Dray-P ${tonnes(DRAY_P_BAY.mass_kg)}t bay beside a ${tonnes(UNITS.tv_prospector.dry_mass_kg)}t Prospector). Heavy hauler lifts need Tycho Mutual house (TMA-LF-01/CR-01). ${tychoPairNote}`;
  }

  return {
    cashMinor,
    rows,
    wreckerLeaseMinor: wreckerRow.leaseUpfrontMinor,
    tychoCrawlerBomMinor: crawlerRow.yardBomMinor,
    tychoLifterBomMinor: lifterRow.yardBomMinor,
    cashCoversWreckerLease,
    ceresHouseMarks: "TMA-LF-01 / TMA-CR-01",
    status,
    statusLabel,
    advisoryNote,
    checkSalvageCommand: "+salvage",
    quoteCrawlerCommand: "+yard/quote tycho_crawler",
    checkTvCommand: "+tv",
  };
}

// ── Wave QA: Workshop Labor Tariff Schedule Estimator + Governed Hardware Core Integration & Monthly Die Quota Advisor ──

export interface WorkshopLaborRateRow {
  opId: "structural_100pts" | "repair_component" | "replace_component" | "reconstruct_section" | "rearm_40rds";
  label: string;
  baseCostMinor: number;
  localCostMinor: number;
  durationIcMinutes: number;
}

export interface WorkshopLaborSchedulePlan {
  localPortId: string;
  localMultiplierPermille: number;
  missingStructuralPoints: number;
  destroyedSectionsCount: number;
  damagedComponentsCount: number;
  destroyedComponentsCount: number;
  missingAmmoRounds: number;
  estimatedBaseLaborMinor: number;
  estimatedLocalLaborMinor: number;
  estimatedStickneyLaborMinor: number;
  estimatedStickneySavingsMinor: number;
  estimatedTurnaroundIcMinutes: number;
  rateRows: WorkshopLaborRateRow[];
  status: "active_damage_billed" | "tariff_reference_ready" | "no_workshop";
  statusLabel: string;
  advisoryNote: string;
  inspectBayCommand: string;
  quoteBayCommand: string;
  planWorkshopCommand: string;
}

export function buildWorkshopLaborScheduleAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  bayReport?: ParsedBayReport | null,
): WorkshopLaborSchedulePlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const localMultiplierPermille = workshopMultiplierAt(localPortId);
  const hasWorkshop = localMultiplierPermille > 0;

  const scaleLocal = (baseMinor: number): number =>
    Math.round((baseMinor * localMultiplierPermille) / 1_000);

  let missingStructuralPoints = 0;
  let destroyedSectionsCount = 0;
  let damagedComponentsCount = 0;
  let destroyedComponentsCount = 0;
  let missingAmmoRounds = 0;
  let rearmComponentCount = 0;

  if (bayReport?.hasReport) {
    for (const sec of bayReport.sections ?? []) {
      const missing = Math.max(0, Math.trunc((sec.max || 0) - (sec.current || 0)));
      missingStructuralPoints += missing;
      const cond = (sec.condition || "").toLowerCase();
      if (cond.includes("destroyed") || cond.includes("wreck") || (sec.max > 0 && sec.current <= 0)) {
        destroyedSectionsCount++;
      }
    }
    for (const comp of bayReport.components ?? []) {
      const work = componentWork(comp.condition);
      if (work === "replace") destroyedComponentsCount++;
      else if (work === "repair") damagedComponentsCount++;
      if (comp.ammoMax && comp.ammoMax > 0 && comp.ammoCurrent !== null && comp.ammoCurrent < comp.ammoMax) {
        missingAmmoRounds += comp.ammoMax - Math.max(0, comp.ammoCurrent);
        rearmComponentCount++;
      }
    }
  }

  const estimatedBaseLaborMinor =
    missingStructuralPoints * WORKSHOP_TARIFF_STRUCTURAL_PT_MINOR +
    destroyedSectionsCount * WORKSHOP_TARIFF_RECONSTRUCT_MINOR +
    damagedComponentsCount * WORKSHOP_TARIFF_REPAIR_COMP_MINOR +
    destroyedComponentsCount * WORKSHOP_TARIFF_REPLACE_COMP_MINOR +
    missingAmmoRounds * WORKSHOP_TARIFF_AMMO_ROUND_MINOR;

  const estimatedLocalLaborMinor = scaleLocal(estimatedBaseLaborMinor);
  const estimatedStickneyLaborMinor = estimatedBaseLaborMinor;
  const estimatedStickneySavingsMinor = Math.max(0, estimatedLocalLaborMinor - estimatedStickneyLaborMinor);

  const totalSec =
    missingStructuralPoints * WORKSHOP_TARIFF_STRUCTURAL_PT_IC_SECS +
    destroyedSectionsCount * WORKSHOP_TARIFF_RECONSTRUCT_IC_SECS +
    damagedComponentsCount * WORKSHOP_TARIFF_REPAIR_COMP_IC_SECS +
    destroyedComponentsCount * WORKSHOP_TARIFF_REPLACE_COMP_IC_SECS +
    rearmComponentCount * WORKSHOP_TARIFF_REARM_IC_SECS;
  const estimatedTurnaroundIcMinutes = Math.ceil(totalSec / 60);

  const rateRows: WorkshopLaborRateRow[] = [
    {
      opId: "structural_100pts",
      label: `100 Structural Pts (${tariffHours(100 * WORKSHOP_TARIFF_STRUCTURAL_PT_IC_SECS)})`,
      baseCostMinor: 100 * WORKSHOP_TARIFF_STRUCTURAL_PT_MINOR,
      localCostMinor: scaleLocal(100 * WORKSHOP_TARIFF_STRUCTURAL_PT_MINOR),
      durationIcMinutes: (100 * WORKSHOP_TARIFF_STRUCTURAL_PT_IC_SECS) / 60,
    },
    {
      opId: "repair_component",
      label: `Component Repair (${tariffHours(WORKSHOP_TARIFF_REPAIR_COMP_IC_SECS)})`,
      baseCostMinor: WORKSHOP_TARIFF_REPAIR_COMP_MINOR,
      localCostMinor: scaleLocal(WORKSHOP_TARIFF_REPAIR_COMP_MINOR),
      durationIcMinutes: WORKSHOP_TARIFF_REPAIR_COMP_IC_SECS / 60,
    },
    {
      opId: "replace_component",
      label: `Component Replace / Refit (${tariffHours(WORKSHOP_TARIFF_REPLACE_COMP_IC_SECS)})`,
      baseCostMinor: WORKSHOP_TARIFF_REPLACE_COMP_MINOR,
      localCostMinor: scaleLocal(WORKSHOP_TARIFF_REPLACE_COMP_MINOR),
      durationIcMinutes: WORKSHOP_TARIFF_REPLACE_COMP_IC_SECS / 60,
    },
    {
      opId: "reconstruct_section",
      label: `Section Shell Rebuild (${tariffHours(WORKSHOP_TARIFF_RECONSTRUCT_IC_SECS)})`,
      baseCostMinor: WORKSHOP_TARIFF_RECONSTRUCT_MINOR,
      localCostMinor: scaleLocal(WORKSHOP_TARIFF_RECONSTRUCT_MINOR),
      durationIcMinutes: WORKSHOP_TARIFF_RECONSTRUCT_IC_SECS / 60,
    },
    {
      opId: "rearm_40rds",
      label: `Rearm 40 Rounds (${WORKSHOP_TARIFF_REARM_IC_SECS / 60}m)`,
      baseCostMinor: 40 * WORKSHOP_TARIFF_AMMO_ROUND_MINOR,
      localCostMinor: scaleLocal(40 * WORKSHOP_TARIFF_AMMO_ROUND_MINOR),
      durationIcMinutes: WORKSHOP_TARIFF_REARM_IC_SECS / 60,
    },
  ];

  const hasDamage = estimatedBaseLaborMinor > 0;
  const status: WorkshopLaborSchedulePlan["status"] = !hasWorkshop
    ? "no_workshop"
    : hasDamage
      ? "active_damage_billed"
      : "tariff_reference_ready";
  const multStr = `${(localMultiplierPermille / 1000).toFixed(2)}x`;
  const statusLabel = !hasWorkshop
    ? localPortId ? "No Workshop Here" : NO_PORT_HERE
    : hasDamage
      ? `Est. Labor ${formatMinorCreditsCompact(estimatedLocalLaborMinor)} (${(estimatedTurnaroundIcMinutes / 60).toFixed(1)}h)`
      : `Tariff ${multStr} (${TARIFF_HOUR_CR}cr/h Base)`;
  const savingsHint =
    estimatedStickneySavingsMinor > 0
      ? ` Stickney (${rateAt("stickney")}) saves ${formatMinorCreditsCompact(estimatedStickneySavingsMinor)}.`
      : "";
  const advisoryNote = !hasWorkshop
    ? `${NO_WORKSHOP_HERE}${hasDamage ? ` The labor on the hull damage is about ${formatMinorCreditsCompact(estimatedStickneyLaborMinor)} at Stickney.` : ""}`
    : hasDamage
      ? `Parsed hull damage (${missingStructuralPoints} pts, ${destroyedSectionsCount} shell rebuild, ${damagedComponentsCount} comp repair, ${destroyedComponentsCount} replace, ${missingAmmoRounds} rds rearm): est. ${formatMinorCreditsCompact(estimatedLocalLaborMinor)} labor @ ${multStr} (${(estimatedTurnaroundIcMinutes / 60).toFixed(1)} IC hrs).${savingsHint}`
      : `Workshop schedule (${multStr}): ${rateRows.map((r) => `${r.label} ${formatMinorCreditsCompact(r.localCostMinor)}`).join(", ")}.`;

  return {
    localPortId,
    localMultiplierPermille,
    missingStructuralPoints,
    destroyedSectionsCount,
    damagedComponentsCount,
    destroyedComponentsCount,
    missingAmmoRounds,
    estimatedBaseLaborMinor,
    estimatedLocalLaborMinor,
    estimatedStickneyLaborMinor,
    estimatedStickneySavingsMinor,
    estimatedTurnaroundIcMinutes,
    rateRows,
    status,
    statusLabel,
    advisoryNote,
    inspectBayCommand: "+bay ship",
    quoteBayCommand: "+bay/quote ship",
    planWorkshopCommand: planTo(trade, "stickney", "ceres"),
  };
}

interface GovernedCoreClassSpec {
  coreClass: "I" | "II" | "III";
  label: string;
  moduleRecipeId: "module_doctrine" | "module_line" | "module_command";
  corePriceMinor: number;
  monthlyDies: number;
  boardsPerDie: number;
  strategicOrePerDie: number;
  integrateWu: number;
  refitWu: number;
  opsPerThink: number;
  thinkMs: number;
  contactRows: number;
  oddsRows: number;
  memoryKeys: number;
}

/** What the core shop asks to certify a core and to fit it. */
const CORE_INTEGRATION_PERMILLE = CORE_INTEGRATION;
const CORE_FITTING_MINOR = CORE_FITTING;

const WAVE_QA_GOVERNED_CORES: readonly GovernedCoreClassSpec[] = (
  [
    ["I", "Doctrine Core", "module_doctrine"],
    ["II", "Line Core", "module_line"],
    ["III", "Command Core", "module_command"],
  ] as const
).map(([coreClass, name, moduleRecipeId]) => {
  const core = CORES[coreClass];
  return {
    coreClass,
    label: `Class ${coreClass} ${name}`,
    moduleRecipeId,
    corePriceMinor: core.price_minor,
    monthlyDies: core.monthly_dies,
    boardsPerDie: inputQty(moduleRecipeId, "instrument_boards"),
    strategicOrePerDie: inputQty(moduleRecipeId, "strategic_ore"),
    integrateWu: core.integrate_work_units,
    refitWu: core.refit_work_units,
    opsPerThink: core.ops_per_think,
    thinkMs: core.think_ms,
    contactRows: core.contact_rows,
    oddsRows: core.odds_rows,
    memoryKeys: core.memory_keys,
  };
});

export interface GovernedCoreClassRow {
  coreClass: "I" | "II" | "III";
  label: string;
  moduleRecipeId: "module_doctrine" | "module_line" | "module_command";
  corePriceMinor: number;
  integrationFeeMinor: number;
  fittingFeeMinor: number;
  totalTurnkeyMinor: number;
  monthlyDies: number;
  dieChainBomMinor: number;
  integrateWu: number;
  refitWu: number;
  opsPerThink: number;
  thinkMs: number;
  contactRows: number;
  oddsRows: number;
  memoryKeys: number;
  affordableTurnkey: boolean;
}

export interface GovernedCoreDieChainPlan {
  cashMinor: number;
  rows: GovernedCoreClassRow[];
  affordableClassCount: number;
  highestAffordableClass: "III" | "II" | "I" | "none";
  totalMonthlySystemDies: number;
  status: "class_iii_funded" | "class_ii_funded" | "class_i_funded" | "build_core_capital";
  statusLabel: string;
  advisoryNote: string;
  checkCoreCommand: string;
  quoteModuleCommand: string;
  checkMindsCommand: string;
}

export function buildGovernedCoreDieChainAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): GovernedCoreDieChainPlan {
  const cashMinor = Math.max(0, Math.trunc(trade?.creditsMinor ?? 0));

  let totalMonthlySystemDies = 0;
  let affordableClassCount = 0;

  const rows: GovernedCoreClassRow[] = WAVE_QA_GOVERNED_CORES.map((c) => {
    totalMonthlySystemDies += c.monthlyDies;
    const integrationFeeMinor = Math.round((c.corePriceMinor * CORE_INTEGRATION_PERMILLE) / 1_000);
    const totalTurnkeyMinor = c.corePriceMinor + integrationFeeMinor + CORE_FITTING_MINOR;
    const dieChainBomMinor =
      costOfNeed(trade, "instrument_boards", c.boardsPerDie) + costOfNeed(trade, "strategic_ore", c.strategicOrePerDie);
    const affordableTurnkey = cashMinor >= totalTurnkeyMinor;
    if (affordableTurnkey) {
      affordableClassCount++;
    }
    return {
      coreClass: c.coreClass,
      label: c.label,
      moduleRecipeId: c.moduleRecipeId,
      corePriceMinor: c.corePriceMinor,
      integrationFeeMinor,
      fittingFeeMinor: CORE_FITTING_MINOR,
      totalTurnkeyMinor,
      monthlyDies: c.monthlyDies,
      dieChainBomMinor,
      integrateWu: c.integrateWu,
      refitWu: c.refitWu,
      opsPerThink: c.opsPerThink,
      thinkMs: c.thinkMs,
      contactRows: c.contactRows,
      oddsRows: c.oddsRows,
      memoryKeys: c.memoryKeys,
      affordableTurnkey,
    };
  });

  const c1 = rows[0]!;
  const c2 = rows[1]!;
  const c3 = rows[2]!;
  const highestAffordableClass: GovernedCoreDieChainPlan["highestAffordableClass"] =
    c3.affordableTurnkey ? "III" : c2.affordableTurnkey ? "II" : c1.affordableTurnkey ? "I" : "none";

  let status: GovernedCoreDieChainPlan["status"] = "build_core_capital";
  let statusLabel = `Class I Turnkey ${formatMinorCreditsCompact(c1.totalTurnkeyMinor)}`;
  let quoteRecipe = "module_doctrine";
  const bill = (r: GovernedCoreClassRow): string =>
    `${formatWholeCredits(r.corePriceMinor)} core + ${formatWholeCredits(r.integrationFeeMinor)} cert + ${formatWholeCredits(r.fittingFeeMinor)} fit; ${r.opsPerThink.toLocaleString("en-US")} ops/${r.thinkMs}ms`;
  let advisoryNote = `Governed core turnkey (price + ${CORE_INTEGRATION_PERMILLE / 10}% cert + ${formatWholeCredits(CORE_FITTING_MINOR)} fit): ${rows.map((r) => `Class ${r.coreClass} ${formatMinorCreditsCompact(r.totalTurnkeyMinor)} (${r.monthlyDies} dies/mo, ${r.opsPerThink.toLocaleString("en-US")} ops/${r.thinkMs}ms)`).join(", ")}. Die BOM: ${formatMinorCreditsCompact(c1.dieChainBomMinor)} / ${formatMinorCreditsCompact(c2.dieChainBomMinor)} / ${formatMinorCreditsCompact(c3.dieChainBomMinor)}.`;

  if (highestAffordableClass === "III") {
    status = "class_iii_funded";
    statusLabel = `Class III Funded (${c3.monthlyDies}/mo Quota)`;
    quoteRecipe = "module_command";
    advisoryNote = `Cash covers Class III Command Core turnkey (${formatMinorCreditsCompact(c3.totalTurnkeyMinor)}: ${bill(c3)}, ${c3.contactRows} contacts, ${c3.oddsRows} odds, only ${c3.monthlyDies} dies/mo system-wide). Die-chain BOM ${formatMinorCreditsCompact(c3.dieChainBomMinor)}.`;
  } else if (highestAffordableClass === "II") {
    status = "class_ii_funded";
    statusLabel = `Class II Funded (${c2.monthlyDies}/mo Quota)`;
    quoteRecipe = "module_line";
    advisoryNote = `Cash covers Class II Line Core turnkey (${formatMinorCreditsCompact(c2.totalTurnkeyMinor)}: ${bill(c2)}, ${c2.monthlyDies} dies/mo). Class III needs ${formatMinorCreditsCompact(c3.totalTurnkeyMinor)} (only ${c3.monthlyDies} dies/mo).`;
  } else if (highestAffordableClass === "I") {
    status = "class_i_funded";
    statusLabel = `Class I Funded (${c1.monthlyDies}/mo Quota)`;
    quoteRecipe = "module_doctrine";
    advisoryNote = `Cash covers Class I Doctrine Core turnkey (${formatMinorCreditsCompact(c1.totalTurnkeyMinor)}: ${bill(c1)}, ${c1.monthlyDies} dies/mo).`;
  }

  return {
    cashMinor,
    rows,
    affordableClassCount,
    highestAffordableClass,
    totalMonthlySystemDies,
    status,
    statusLabel,
    advisoryNote,
    checkCoreCommand: "+core",
    quoteModuleCommand: `+works/quote ${quoteRecipe}`,
    checkMindsCommand: "+minds",
  };
}

// ── Wave QB: Surface Raider Threat & Raid Director Advisor + Core Drill Richness & Survey Mast Energy Planner ──

interface SurfaceRaiderFixtureSpec {
  id: string;
  siteWord: string;
  siteName: string;
  organization: string;
  leader: string;
  resolvePermille: number;
  carrierName: string;
  armedHullCount: number;
  armedHullClass: string;
  presenceFlightsTrigger: number;
  oreTriggerKg: number;
  cooldownIcHours: number;
}

/** The raiders of the frontier sites, and what draws them. */
const WAVE_QB_RAIDER_FIXTURES: readonly SurfaceRaiderFixtureSpec[] = RAIDERS.map((raider) => ({
  id: raider.id,
  siteWord: raider.site,
  siteName: PORTS[raider.site as PortId].name,
  organization: raider.organization,
  leader: raider.leader,
  resolvePermille: raider.resolve_permille,
  carrierName: raider.carrier,
  armedHullCount: raider.hulls,
  armedHullClass: raider.hull_unit,
  presenceFlightsTrigger: raider.presence_flights,
  oreTriggerKg: raider.ore_kg,
  cooldownIcHours: raider.cooldown_ic_secs / 3600,
}));

const WAVE_QB_SAFE_UNRAIDED_SITES: ReadonlySet<string> = new Set(
  PORT_IDS.filter((id) => PORTS[id].site && !RAIDERS.some((raider) => raider.site === id)),
);

export interface SurfaceRaiderSiteRow {
  id: string;
  siteWord: string;
  siteName: string;
  organization: string;
  leader: string;
  resolvePermille: number;
  carrierName: string;
  armedHullCount: number;
  armedHullClass: string;
  presenceFlightsTrigger: number;
  oreTriggerKg: number;
  cooldownIcHours: number;
  isCurrentSite: boolean;
}

export interface SurfaceRaiderThreatPlan {
  localPortId: string;
  isAtRaidedSite: boolean;
  isAtSafeMiningSite: boolean;
  activeSiteRaider: SurfaceRaiderSiteRow | null;
  raiderRows: SurfaceRaiderSiteRow[];
  safeUnraidedSiteCount: number;
  directorFlightsTrigger: number;
  directorOreTriggerKg: number;
  directorCooldownIcHours: number;
  status: "at_raided_site" | "safe_mining_site" | "in_port_advisory";
  statusLabel: string;
  advisoryNote: string;
  checkGroundChartCommand: string;
  checkTvCommand: string;
  planSafeSiteCommand: string;
}

export function buildSurfaceRaiderThreatAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SurfaceRaiderThreatPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const raiderRows: SurfaceRaiderSiteRow[] = WAVE_QB_RAIDER_FIXTURES.map((r) => ({
    ...r,
    isCurrentSite: localPortId === r.siteWord,
  }));

  const activeSiteRaider = raiderRows.find((r) => r.isCurrentSite) ?? null;
  const isAtRaidedSite = activeSiteRaider !== null;
  const isAtSafeMiningSite = WAVE_QB_SAFE_UNRAIDED_SITES.has(localPortId);

  const director = raiderRows[0]!;
  const safeSites = [...WAVE_QB_SAFE_UNRAIDED_SITES].map((id) => PORTS[id as PortId].name).join(", ");
  let status: SurfaceRaiderThreatPlan["status"] = "in_port_advisory";
  let statusLabel = `${raiderRows.length} Raided Sites · ${WAVE_QB_SAFE_UNRAIDED_SITES.size} Safe`;
  let advisoryNote = `Authored surface raiders sit at ${raiderRows.map((r) => `${r.siteName} (${r.organization}, ${r.resolvePermille}‰ resolve, ${r.armedHullCount}x ${r.armedHullClass})`).join(" & ")}. Raid Director triggers at >=${director.presenceFlightsTrigger} flights out + >=${tonnes(director.oreTriggerKg)}t ore (${director.cooldownIcHours}h cooldown). ${safeSites} are unraided.`;

  if (activeSiteRaider) {
    status = "at_raided_site";
    statusLabel = `Raided Site (${activeSiteRaider.organization} · ${activeSiteRaider.resolvePermille}‰)`;
    const resolveNote =
      activeSiteRaider.resolvePermille <= 500
        ? `breaks/yields early under fire (${tonnes(UNITS.tv_wrecker.tow_kg)}t Wrecker can salvage surrendered ${LINE_TANK_T}t Line Tanks)`
        : "high resolve — fights nearly to destruction; bring escort firepower";
    advisoryNote = `${activeSiteRaider.siteName} hosts ${activeSiteRaider.organization} (${activeSiteRaider.leader}, ${activeSiteRaider.armedHullCount}x ${activeSiteRaider.armedHullClass} off ${activeSiteRaider.carrierName}, ${activeSiteRaider.resolvePermille}‰ resolve — ${resolveNote}). Director triggers at >=${activeSiteRaider.presenceFlightsTrigger} flights + >=${tonnes(activeSiteRaider.oreTriggerKg)}t ore (${activeSiteRaider.cooldownIcHours}h cooldown).`;
  } else if (isAtSafeMiningSite) {
    status = "safe_mining_site";
    statusLabel = "Unraided Site (0 Raider Fixtures)";
    advisoryNote = `No authored surface raider fixtures at this site (${WAVE_QB_SAFE_UNRAIDED_SITES.size} safe sites: ${safeSites}). Only ${raiderRows.map((r) => `${r.siteName} (${r.resolvePermille}‰)`).join(" & ")} carry raid director triggers.`;
  }

  return {
    localPortId,
    isAtRaidedSite,
    isAtSafeMiningSite,
    activeSiteRaider,
    raiderRows,
    safeUnraidedSiteCount: WAVE_QB_SAFE_UNRAIDED_SITES.size,
    directorFlightsTrigger: director.presenceFlightsTrigger,
    directorOreTriggerKg: director.oreTriggerKg,
    directorCooldownIcHours: director.cooldownIcHours,
    status,
    statusLabel,
    advisoryNote,
    checkGroundChartCommand: "+chart/ground",
    checkTvCommand: "+tv",
    planSafeSiteCommand: planTo(trade, "kerwan", "juling"),
  };
}

/** What the battery takes from the bay in the time of one unloading. */
const RIG_UMBILICAL_UNLOAD_REGAIN_CU = Math.floor((RIG_BAY_RECHARGE_CU_PER_IC_HR * CONSTANTS.unload_ic_secs) / 3600);

export interface DrillRichnessTierRow {
  richness: "rich" | "fair" | "lean";
  label: string;
  tonnesPerCycle: number;
  cuPerTonne: number;
  cyclesPerFullHopper: number;
  hoursPerFullHopperTenths: number; // e.g. 20 = 2.0h
  cuPerFullHopper: number;
  netBatteryDeltaAfterUnloadCu: number;
  selfSustainingOnUnload: boolean;
  metalOreHourlyValueMinor: number;
}

export interface CoreDrillAndMastEnergyPlan {
  batteryCapacityCu: number;
  usableBatteryCu: number;
  unloadRegainCu: number;
  driveRegolithCuPerKm: number;
  wideScanCu: number;
  wideScanRadiusCells: number;
  soundingCu: number;
  soundingRadiusCells: number;
  quietSoundingRadiusCells: number;
  metalOreBidMinor: number;
  bestOreSlug: string;
  bestOreBidMinor: number;
  bestOreRichHopperMinor: number;
  richnessRows: DrillRichnessTierRow[];
  status: "rich_self_sustaining";
  statusLabel: string;
  advisoryNote: string;
  checkTvCommand: string;
  checkSurveyCommand: string;
  checkGroundChartCommand: string;
}

export function buildCoreDrillAndMastEnergyPlanner(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): CoreDrillAndMastEnergyPlan {
  const resolveOreBid = (slug: string, fallback: number): number => {
    let best: number | null = null;
    for (const b of trade?.bids ?? []) {
      if (b.unitPriceMinor <= 0 || b.quantity <= 0) continue;
      const s = (b.goodId || "").trim().toLowerCase().replace(/^tacsim:/, "");
      if (s === slug && (best === null || b.unitPriceMinor > best)) best = b.unitPriceMinor;
    }
    return best ?? fallback;
  };

  const metalBid = resolveOreBid("metal_ore", GOODS.metal_ore.reference_minor);
  const iceBid = resolveOreBid("ice_ore", GOODS.ice_ore.reference_minor);
  const carbonBid = resolveOreBid("carbon_ore", GOODS.carbon_ore.reference_minor);
  const stratBid = resolveOreBid("strategic_ore", GOODS.strategic_ore.reference_minor);

  const oreCandidates: Array<{ slug: string; bid: number }> = [
    { slug: "strategic_ore", bid: stratBid },
    { slug: "metal_ore", bid: metalBid },
    { slug: "carbon_ore", bid: carbonBid },
    { slug: "ice_ore", bid: iceBid },
  ];
  oreCandidates.sort((a, b) => b.bid - a.bid);
  const bestOre = oreCandidates[0]!;
  const bestOreRichHopperMinor = bestOre.bid * PROSPECTOR_STANDARD_TRIP_T;

  const tiers: Array<{ richness: "rich" | "fair" | "lean"; label: string; tPerCycle: number }> = [
    ...RIG_RICHNESS_YIELDS.map(({ grade, yieldT }) => ({
      richness: grade,
      label: `${grade.charAt(0).toUpperCase()}${grade.slice(1)} Pocket (${yieldT}t/${RIG_DRILL_CYCLE_IC_MINS}m)`,
      tPerCycle: yieldT,
    })),
  ];

  const richnessRows: DrillRichnessTierRow[] = tiers.map((t) => {
    const cycles = Math.ceil(PROSPECTOR_STANDARD_TRIP_T / t.tPerCycle);
    const hoursTenths = Math.round((cycles * RIG_DRILL_CYCLE_IC_MINS * 10) / 60); // 4*30=120m -> 20 (2.0h)
    const cuFull = cycles * RIG_DRILL_CYCLE_CU;
    const netDelta = RIG_UMBILICAL_UNLOAD_REGAIN_CU - cuFull;
    const metalHourly = Math.round((PROSPECTOR_STANDARD_TRIP_T * metalBid * 10) / hoursTenths);
    return {
      richness: t.richness,
      label: t.label,
      tonnesPerCycle: t.tPerCycle,
      cuPerTonne: Math.round(RIG_DRILL_CYCLE_CU / t.tPerCycle),
      cyclesPerFullHopper: cycles,
      hoursPerFullHopperTenths: hoursTenths,
      cuPerFullHopper: cuFull,
      netBatteryDeltaAfterUnloadCu: netDelta,
      selfSustainingOnUnload: netDelta >= 0,
      metalOreHourlyValueMinor: metalHourly,
    };
  });

  const richRow = richnessRows[0]!;
  const leanRow = richnessRows[2]!;

  return {
    batteryCapacityCu: RIG_BATTERY_CAPACITY_CU,
    usableBatteryCu: RIG_BATTERY_USABLE_CU,
    unloadRegainCu: RIG_UMBILICAL_UNLOAD_REGAIN_CU,
    driveRegolithCuPerKm: RIG_DRIVE_REGOLITH_CU_PER_KM,
    wideScanCu: TOOLS.mast.scan_cu,
    wideScanRadiusCells: TOOLS.mast.scan_radius_cells,
    soundingCu: RIG_SOUND_CU,
    soundingRadiusCells: TOOLS.mast.sound_radius_cells,
    quietSoundingRadiusCells: TOOLS.mast.quiet_radius_cells,
    metalOreBidMinor: metalBid,
    bestOreSlug: bestOre.slug,
    bestOreBidMinor: bestOre.bid,
    bestOreRichHopperMinor,
    richnessRows,
    status: "rich_self_sustaining",
    statusLabel: `Rich ${(richRow.hoursPerFullHopperTenths / 10).toFixed(1)}h / ${richRow.cuPerFullHopper / 1000}k cu (Self-Sustaining)`,
    advisoryNote: `Rich pockets (${richRow.tonnesPerCycle}t/${RIG_DRILL_CYCLE_IC_MINS}m) fill a ${PROSPECTOR_STANDARD_TRIP_T}t hopper in ${richRow.cyclesPerFullHopper} cycles (${richRow.cuPerFullHopper} cu) — 100% recharged during a single ${CONSTANTS.unload_ic_secs / 60}m unload (+${RIG_UMBILICAL_UNLOAD_REGAIN_CU} cu) vs Lean (${leanRow.cyclesPerFullHopper} cycles, ${leanRow.cuPerFullHopper} cu, ${richRow.tonnesPerCycle / leanRow.tonnesPerCycle}x slower). Mast: Scan ${TOOLS.mast.scan_cu / 1000}k cu/${TOOLS.mast.scan_radius_cells} cells, Sound ${RIG_SOUND_CU / 1000}k cu/${TOOLS.mast.sound_radius_cells} cells (${TOOLS.mast.quiet_radius_cells} quiet). Best ${PROSPECTOR_STANDARD_TRIP_T}t hopper (${bestOre.slug}): ${formatMinorCreditsCompact(bestOreRichHopperMinor)}.`,
    checkTvCommand: "+tv",
    checkSurveyCommand: "+survey",
    checkGroundChartCommand: "+chart/ground",
  };
}

// ── Wave QC: Space Interdiction Encounter & Kirkwood Route Threat Advisor + Shipyard Light vs Heavy Hull Commission & Lead-Time Scheduler ──

const WAVE_QC_DIRECT_ROUTE_SECS = routeSecs("ceres_stickney_direct");
const WAVE_QC_KIRKWOOD_TOTAL_SECS = routeSecs("ceres_stickney");
const WAVE_QC_KIRKWOOD_HAZARD = ROUTES.ceres_stickney.hazard;
const WAVE_QC_KIRKWOOD_INTERDICTION = ROUTES.ceres_stickney.interdiction;
/** The duty hangs on who holds the approach, and no feed says that (53a B-108). */
const WAVE_QC_KIRKWOOD_DUTY_NOTE = "+ship/plan names any transit duty before you file (help law).";

/** How far a laser in defense reaches, and how often it fires. */
const DEFENSE_LASER = `${SPACE_MOUNTS.laser.defence_range_m / 1000} km / ${SPACE_MOUNTS.laser.modes.defence.cycle_ms / 1000}s cycle`;
/** The authored passages between Ceres and Stickney, in days. */
const daysOf = (route: RouteId): string => (routeSecs(route) / 86_400).toFixed(1);

export interface SpaceEncounterActorRow {
  id: "raider" | "corvette" | "interdictor";
  hullName: string;
  commander: string;
  organization: string;
  spawnRangeKm: number;
  spinalMuzzleKps: number;
  spinalDamage: number;
  torpedoSalvo: number;
  torpedoDamage: number;
  laserMaxDamage: number;
  rotaryPdCount: number;
  decoys: number;
  tacticalNote: string;
}

export interface SpaceInterdictionThreatPlan {
  localPortId: string;
  directTransitSeconds: number;
  viaKirkwoodTransitSeconds: number;
  directTimeSavedHoursTenths: number; // e.g. 145 = 14.5h
  kirkwoodHazard: number;
  kirkwoodInterdiction: number;
  stowedCargoValueMinor: number;
  haulerLaserCount: number;
  haulerRotaryPdCount: number;
  haulerDefenseRule: string;
  encounterCast: SpaceEncounterActorRow[];
  status: "kirkwood_exposure" | "direct_recommended" | "corridor_advisory";
  statusLabel: string;
  advisoryNote: string;
  checkChartCommand: string;
  checkShipCommand: string;
  planDirectCommand: string;
}

export function buildSpaceInterdictionThreatAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SpaceInterdictionThreatPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const cargoLines = trade?.stowage?.cargoLines ?? [];
  const priceLookup = new Map<string, number>();
  for (const l of [...(trade?.bids ?? []), ...(trade?.asks ?? [])]) {
    if (l.unitPriceMinor <= 0 || l.quantity <= 0) continue;
    const slug = l.goodId.replace(/^tacsim:/i, "").trim().toLowerCase();
    if (!priceLookup.has(slug)) priceLookup.set(slug, l.unitPriceMinor);
  }

  let stowedCargoValueMinor = 0;
  for (const line of cargoLines) {
    if (line.qty <= 0) continue;
    const slug = line.good.replace(/^tacsim:/i, "").trim().toLowerCase();
    const unitVal = priceLookup.get(slug) ?? refPriceMinor(slug) ?? 0;
    stowedCargoValueMinor += unitVal * line.qty;
  }

  const directTimeSavedHoursTenths = Math.round(
    ((WAVE_QC_KIRKWOOD_TOTAL_SECS - WAVE_QC_DIRECT_ROUTE_SECS) * 10) / 3_600,
  );

  const encounterCast: SpaceEncounterActorRow[] = (
    [
      ["raider", (gun: string, tubes: string) => `${gun}, dodge by lateral burn) + twin ${tubes} torps; warship screen.`],
      ["corvette", (gun: string) => `${gun}) + ${SPACE_MOUNTS.laser_short.base_damage}-dmg short-reach heavy laser + twin tubes; ${Math.floor(PICKETS.corvette.range_m / 1000)} km spawn.`],
      ["interdictor", (gun: string) => `Close ${PICKETS.interdictor.range_m / 1000} km intercept, ${gun}), with warship defense screen (1 defense laser + 2 rotaries).`],
    ] as const
  ).map(([id, note]) => {
    const picket = PICKETS[id];
    const fit = SPACE_FITS[picket.fit as keyof typeof SPACE_FITS];
    const { tubes, spinal, laser, laser_short } = SPACE_MOUNTS;
    const muzzleKps = fit.spinal_mps / 1000;
    return {
      id,
      hullName: picket.hull_name,
      commander: picket.commander,
      organization: picket.organization ?? "Interdictor Patrol",
      spawnRangeKm: Math.floor(picket.range_m / 1000),
      spinalMuzzleKps: muzzleKps,
      spinalDamage: spinal.round_damage,
      torpedoSalvo: tubes.salvo,
      torpedoDamage: tubes.warhead_damage,
      laserMaxDamage: id === "corvette" ? laser_short.base_damage : laser.base_damage,
      rotaryPdCount: fit.pd_mounts,
      decoys: fit.decoys,
      tacticalNote: note(`${muzzleKps} km/s spinal (${spinal.round_damage} dmg`, `${tubes.warhead_damage}-dmg`),
    };
  });

  const raider = encounterCast[0]!;
  const haulerDefenseRule =
    `Dray starts with both dual-mode lasers in offense: ${SPACE_FITS.dray.pd_mounts} rotary PD alone leak 1 torpedo in 2 (${SPACE_MOUNTS.tubes.warhead_damage} dmg). Switch at least 1 laser to defense (${DEFENSE_LASER}) to stop a twin salvo.`;
  const planDirectCommand = planTo(trade, "stickney", "ceres");

  let status: SpaceInterdictionThreatPlan["status"] = "corridor_advisory";
  let statusLabel = `Direct Saves ${(directTimeSavedHoursTenths / 10).toFixed(1)}h · 0 Hazard`;
  let advisoryNote = `Ceres<->Stickney Direct (${daysOf("ceres_stickney_direct")}d, hazard ${ROUTES.ceres_stickney_direct.hazard}) beats Via-Kirkwood (${daysOf("ceres_stickney")}d, hazard ${WAVE_QC_KIRKWOOD_HAZARD} / interdiction ${WAVE_QC_KIRKWOOD_INTERDICTION}). ${WAVE_QC_KIRKWOOD_DUTY_NOTE} ${haulerDefenseRule}`;

  if (localPortId === "kirkwood" || stowedCargoValueMinor >= 1_000_000) {
    status = "kirkwood_exposure";
    statusLabel = "High Exposure · Skip Kirkwood";
    advisoryNote = `Cargo at risk: ${formatMinorCreditsCompact(stowedCargoValueMinor)}. ${WAVE_QC_KIRKWOOD_DUTY_NOTE} Belt Raider ${raider.commander} (${raider.spawnRangeKm} km, ${raider.spinalMuzzleKps} km/s spinal ${raider.spinalDamage} dmg, twin ${raider.torpedoDamage}-dmg torps) & Interdictor (${encounterCast[2]!.spawnRangeKm} km) patrol Kirkwood approach — fly Direct to save ${(directTimeSavedHoursTenths / 10).toFixed(1)}h and avoid interdiction. ${haulerDefenseRule}`;
  } else if (localPortId === "ceres" || localPortId === "stickney") {
    status = "direct_recommended";
    statusLabel = `Direct Saves ${(directTimeSavedHoursTenths / 10).toFixed(1)}h · Skip Kirkwood`;
    advisoryNote = `From ${localPortId === "ceres" ? "Ceres" : "Stickney"}, Direct corridor (${daysOf("ceres_stickney_direct")}d) saves ${(directTimeSavedHoursTenths / 10).toFixed(1)}h and avoids Kirkwood hazard ${WAVE_QC_KIRKWOOD_HAZARD} / interdiction ${WAVE_QC_KIRKWOOD_INTERDICTION}. ${WAVE_QC_KIRKWOOD_DUTY_NOTE} ${haulerDefenseRule}`;
  }

  return {
    localPortId,
    directTransitSeconds: WAVE_QC_DIRECT_ROUTE_SECS,
    viaKirkwoodTransitSeconds: WAVE_QC_KIRKWOOD_TOTAL_SECS,
    directTimeSavedHoursTenths,
    kirkwoodHazard: WAVE_QC_KIRKWOOD_HAZARD,
    kirkwoodInterdiction: WAVE_QC_KIRKWOOD_INTERDICTION,
    stowedCargoValueMinor,
    haulerLaserCount: 2,
    haulerRotaryPdCount: 2,
    haulerDefenseRule,
    encounterCast,
    status,
    statusLabel,
    advisoryNote,
    checkChartCommand: "+chart",
    checkShipCommand: "+ship",
    planDirectCommand,
  };
}

interface ShipyardHullSpecDef {
  hullId: string;
  label: string;
  yardTier: "light" | "heavy";
  alloysQty: number;
  partsQty: number;
  workUnits: number;
}

/** The hulls that a yard builds. The three other line tanks have the plain one's bill. */
const WAVE_QC_SHIPYARD_HULLS: readonly ShipyardHullSpecDef[] = (
  [
    ["tv_escort", "Escort TV"],
    ["tv_prospector", "Prospector TV"],
    ["tv_tender", "Tender TV"],
    ["tv_wrecker", "Wrecker TV"],
    ["dray", "Dray Hauler"],
    ["dray_p", "Dray-P Prospector"],
    ["scout_mk1", "Mk1 Scout Car"],
    ["line_tank", "Line Tank (+ECM/ECCM/Thermal)"],
    ["line_tank_laser", "Line Tank (Laser)"],
    ["heavy_mk1", "Mk1 Heavy Tank"],
    ["biped_mk1", "Mk1 Biped Walker"],
    ["biped_mk2", "Mk2 Biped Walker"],
    ["tycho_crawler", "Tycho Crawler"],
    ["tycho_lifter", "Tycho Lifter"],
  ] as const
).map(([hullId, label]) => ({
  hullId,
  label,
  yardTier: RECIPES[hullId].shop === "heavy_yard" ? "heavy" : "light",
  ...yardBill(hullId),
}));

const yardDays = (hull: RecipeId): number => RECIPES[hull].work_units / FACILITY_WORK_UNITS_PER_DAY;

export interface ShipyardHullCommissionRow {
  hullId: string;
  label: string;
  yardTier: "light" | "heavy";
  alloysQty: number;
  partsQty: number;
  workUnits: number;
  leadTimeDaysTenths: number; // e.g. 20 = 2.0d, 120 = 12.0d, 300 = 30.0d
  /** The bulk materials alone, without the hull's parts and the yard fee. */
  bomCostMinor: number;
  localYardEligible: boolean;
  holdCanSupply: boolean;
  quoteCommand: string;
}

export interface ShipyardHullCommissionPlan {
  localPortId: string;
  localYardCapability: "heavy" | "light" | "none";
  localYardSlots: number;
  holdAlloysTonnes: number;
  holdPartsTonnes: number;
  lightHullCount: number;
  heavyHullCount: number;
  eligibleHereCount: number;
  rows: ShipyardHullCommissionRow[];
  recommendedHullId: string;
  status: "heavy_yard_ready" | "light_yard_only" | "no_local_yard";
  statusLabel: string;
  advisoryNote: string;
  quoteBestHullCommand: string;
  checkAlloysDepthCommand: string;
  planHeavyYardCommand: string;
}

export function buildShipyardHullCommissionScheduler(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): ShipyardHullCommissionPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const localYardCapability: ShipyardHullCommissionPlan["localYardCapability"] =
    localPortId === "stickney" ? "heavy" : localPortId === "ceres" ? "light" : "none";
  const localYardSlots = portRef(localPortId)?.facilities.yard?.slots ?? 0;

  let holdAlloysTonnes = 0;
  let holdPartsTonnes = 0;
  for (const line of trade?.stowage?.cargoLines ?? []) {
    if (line.qty <= 0) continue;
    const slug = line.good.replace(/^tacsim:/i, "").trim().toLowerCase();
    if (slug === "structural_alloys") holdAlloysTonnes += line.qty;
    if (slug === "industrial_parts") holdPartsTonnes += line.qty;
  }

  const rows: ShipyardHullCommissionRow[] = WAVE_QC_SHIPYARD_HULLS.map((h) => {
    const bomCostMinor =
      costOfNeed(trade, "structural_alloys", h.alloysQty) + costOfNeed(trade, "industrial_parts", h.partsQty);
    const localYardEligible =
      localYardCapability === "heavy" || (localYardCapability === "light" && h.yardTier === "light");
    return {
      hullId: h.hullId,
      label: h.label,
      yardTier: h.yardTier,
      alloysQty: h.alloysQty,
      partsQty: h.partsQty,
      workUnits: h.workUnits,
      leadTimeDaysTenths: Math.round((h.workUnits * 10) / FACILITY_WORK_UNITS_PER_DAY),
      bomCostMinor,
      localYardEligible,
      holdCanSupply: holdAlloysTonnes >= h.alloysQty && holdPartsTonnes >= h.partsQty,
      quoteCommand: `+yard/quote ${h.hullId}`,
    };
  });

  const lightHullCount = rows.filter((r) => r.yardTier === "light").length;
  const heavyHullCount = rows.filter((r) => r.yardTier === "heavy").length;
  const eligibleHereCount = rows.filter((r) => r.localYardEligible).length;

  // The hull whose bulk goods are in the hold, else the first that the yard here builds.
  const eligible = rows.filter((r) => r.localYardEligible);
  const recommendedHullId = ([...eligible].reverse().find((r) => r.holdCanSupply) ?? eligible[0] ?? rows[1]!).hullId;
  const drayRow = rows.find((r) => r.hullId === "dray")!;
  const lifterRow = rows.find((r) => r.hullId === "tycho_lifter")!;

  let status: ShipyardHullCommissionPlan["status"] = "no_local_yard";
  let statusLabel = "No Public Yard · Sail Ceres/Stickney";
  let advisoryNote = `No public shipyard at this port. Ceres builds ${lightHullCount} Light hulls (TVs ${yardDays("tv_escort")}d, Dray ${yardDays("dray")}d / ${formatMinorCreditsCompact(drayRow.bomCostMinor)}); Stickney Heavy Yard unlocks all ${rows.length} classes including armor, walkers (${yardDays("biped_mk1")}d), Crawler (${yardDays("tycho_crawler")}d) & Lifter (${yardDays("tycho_lifter")}d / ${formatMinorCreditsCompact(lifterRow.bomCostMinor)}). Prices are ${BULK_MATERIALS_ONLY}.`;

  if (localYardCapability === "heavy") {
    status = "heavy_yard_ready";
    statusLabel = `Heavy Yard (${localYardSlots} Slots) · ${eligibleHereCount} Eligible Here`;
    advisoryNote = `Stickney Heavy Yard (${localYardSlots} public slots) builds all ${rows.length} hulls: TVs/Scout/Line Tanks ${yardDays("line_tank")}d, Heavy/Bipeds ${yardDays("heavy_mk1")}d, Crawler ${yardDays("tycho_crawler")}d, Dray ${yardDays("dray")}d (${formatMinorCreditsCompact(drayRow.bomCostMinor)}), Lifter ${yardDays("tycho_lifter")}d (${formatMinorCreditsCompact(lifterRow.bomCostMinor)}). Prices are ${BULK_MATERIALS_ONLY}. Hold: ${holdAlloysTonnes}t alloys, ${holdPartsTonnes}t parts.`;
  } else if (localYardCapability === "light") {
    status = "light_yard_only";
    statusLabel = `Light Yard (${localYardSlots} Slots) · ${eligibleHereCount} Eligible Here`;
    advisoryNote = `Ceres Freeport Works (${localYardSlots} slots) lays up ${lightHullCount} Light hulls (TVs ${RECIPES.tv_escort.work_units} WU / ${yardDays("tv_escort")}d; Dray/Dray-P ${drayRow.workUnits} WU / ${yardDays("dray")}d at ${formatMinorCreditsCompact(drayRow.bomCostMinor)} of ${BULK_MATERIALS_ONLY}). ${heavyHullCount} combat/heavy hulls require Stickney Heavy Yard. Hold: ${holdAlloysTonnes}t alloys, ${holdPartsTonnes}t parts.`;
  }

  return {
    localPortId,
    localYardCapability,
    localYardSlots,
    holdAlloysTonnes,
    holdPartsTonnes,
    lightHullCount,
    heavyHullCount,
    eligibleHereCount,
    rows,
    recommendedHullId,
    status,
    statusLabel,
    advisoryNote,
    quoteBestHullCommand: `+yard/quote ${recommendedHullId}`,
    checkAlloysDepthCommand: "+market/depth tacsim:structural_alloys",
    planHeavyYardCommand: planTo(trade, "stickney"),
  };
}

// ── Wave QD: Ground Weapon Mount Craft-vs-Buyback & Beam Anti-Drone Refit Advisor ──

interface WeaponMountCraftDef {
  recipeId: string;
  partId: string;
  label: string;
  alloysQty: number;
  partsQty: number;
  boardsQty: number;
  workUnits: number;
  outputQty: number;
  massKg: number;
  referenceMinor: number;
  vendorBuybackMinor: number;
  cycleMs: number;
  damagePerVolley: number;
  loadRounds: number;
  roleSummary: string;
}

const WAVE_QD_WEAPON_MOUNTS: readonly WeaponMountCraftDef[] = (
  [
    ["mount_mg", "mg_coax", "Coaxial MG", `soft targets, drones & track wear; Ceres & Stickney each buy up to ${PART_BUYBACK_CAP}, refill 1 per IC day.`],
    ["rack_lr", "missile_lr", "Long-Range Missile Rack", "lethal to stationary hulls; moving targets dodge."],
    ["mount_105", "cannon_105", "105 mm Cannon Mount", "primary anti-armor main gun."],
    ["mount_laser", "laser_mk1", "Mk1 Pulse Laser Mount", `anti-drone specialist: ${CONSTANTS.beam_armor_permille / 10}% dmg vs armor, 100% vs internals; keep kinetic gun for armor.`],
    ["mount_30", "autocannon_30", "30 mm Autocannon Mount", "sustained scout fire."],
  ] as const
).map(([recipeId, gunId, label, use]) => {
  const { partId, massKg, referenceMinor, buybackMinor, outputQty, workUnits } = partMade(recipeId);
  const gun = WEAPONS[gunId];
  const speed = gun.muzzle_mps > 0 ? `, ${gun.muzzle_mps.toLocaleString("en-US")} m/s` : "";
  return {
    recipeId,
    partId,
    label: outputQty > 1 ? `${label} (${outputQty}x Batch)` : label,
    alloysQty: inputQty(recipeId, "structural_alloys"),
    partsQty: inputQty(recipeId, "industrial_parts"),
    boardsQty: inputQty(recipeId, "instrument_boards"),
    workUnits,
    outputQty,
    massKg,
    referenceMinor,
    vendorBuybackMinor: buybackMinor,
    cycleMs: gun.cycle_ms,
    damagePerVolley: gun.burst_rounds * gun.round_damage,
    loadRounds: gun.magazine_rounds,
    roleSummary: `${gun.burst_rounds}x${gun.round_damage} dmg / ${gun.cycle_ms / 1000}s (${gun.magazine_rounds} rds${speed}, ${(gun.range_m / 1000).toFixed(1)} km): ${use}`,
  };
});

/**
 * What this port pays for a batch of parts now, into the bids that it can still pay. A bid that is
 * filled or unfunded stays on the board and buys nothing. The list bid stands in only for a part with
 * no bid on the board that has been read.
 */
function portPartSale(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
  partId: string,
  listBidMinor: number,
  outputQty: number,
): { buybackUnitMinor: number; sellableQty: number; bidHere: boolean; batchBuybackMinor: number } {
  const posted = (trade?.bids ?? [])
    .filter((b) => b.unitPriceMinor > 0 && normalizeGoodSlug(b.goodId) === normalizeGoodSlug(partId))
    .map((b) => b.unitPriceMinor);
  const levels =
    posted.length > 0 ? localBidLevels(trade, partId) : [{ unitMinor: listBidMinor, qty: PART_BUYBACK_CAP }];
  const { filledQty, totalMinor } = priceFromBook(levels, outputQty);
  return {
    buybackUnitMinor: levels[0]?.unitMinor ?? Math.max(...posted),
    sellableQty: filledQty,
    bidHere: posted.length > 0,
    batchBuybackMinor: totalMinor,
  };
}

export interface WeaponMountCraftRow {
  recipeId: string;
  partId: string;
  label: string;
  workUnits: number;
  outputQty: number;
  massKg: number;
  bomCostMinor: number;
  buybackUnitMinor: number;
  /** Units of the batch that the port buys now. */
  sellableQty: number;
  batchBuybackMinor: number;
  /** The buyback over the inputs, before the works fee. */
  batchOverInputsMinor: number;
  overInputsPerWuMinor: number;
  cycleMs: number;
  damagePerVolley: number;
  loadRounds: number;
  roleSummary: string;
  quoteCommand: string;
}

export interface GroundWeaponMountCraftPlan {
  beamArmorMultiplierPct: number;
  beamInternalMultiplierPct: number;
  laserHeatPerShot: number;
  laserHeatCeiling: number;
  topPerWuRecipeId: string;
  topPerWuMinor: number;
  topBatchRecipeId: string;
  topBatchMinor: number;
  rows: WeaponMountCraftRow[];
  statusLabel: string;
  advisoryNote: string;
  quoteTopMarginCommand: string;
  quoteLaserMountCommand: string;
  checkBayCommand: string;
}

export function buildGroundWeaponMountCraftAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): GroundWeaponMountCraftPlan {
  const rows: WeaponMountCraftRow[] = WAVE_QD_WEAPON_MOUNTS.map((m) => {
    const bomCostMinor =
      costOfNeed(trade, "structural_alloys", m.alloysQty) +
      costOfNeed(trade, "industrial_parts", m.partsQty) +
      costOfNeed(trade, "instrument_boards", m.boardsQty);
    const sale = portPartSale(trade, m.partId, m.vendorBuybackMinor, m.outputQty);
    const { buybackUnitMinor, sellableQty, batchBuybackMinor } = sale;
    const batchOverInputsMinor = batchBuybackMinor - bomCostMinor;
    const overInputsPerWuMinor = Math.round(batchOverInputsMinor / m.workUnits);
    return {
      recipeId: m.recipeId,
      partId: m.partId,
      label: m.label,
      workUnits: m.workUnits,
      outputQty: m.outputQty,
      massKg: m.massKg,
      bomCostMinor,
      buybackUnitMinor,
      sellableQty,
      batchBuybackMinor,
      batchOverInputsMinor,
      overInputsPerWuMinor,
      cycleMs: m.cycleMs,
      damagePerVolley: m.damagePerVolley,
      loadRounds: m.loadRounds,
      roleSummary: m.roleSummary,
      quoteCommand: `+works/quote ${m.recipeId}`,
    };
  });

  const bestWu = rows.reduce((a, b) => (b.overInputsPerWuMinor > a.overInputsPerWuMinor ? b : a), rows[0]!);
  const bestNet = rows.reduce((a, b) => (b.batchOverInputsMinor > a.batchOverInputsMinor ? b : a), rows[0]!);

  return {
    beamArmorMultiplierPct: CONSTANTS.beam_armor_permille / 10,
    beamInternalMultiplierPct: 100,
    laserHeatPerShot: WEAPONS.laser_mk1.heat_per_shot,
    laserHeatCeiling: 60,
    topPerWuRecipeId: bestWu.recipeId,
    topPerWuMinor: bestWu.overInputsPerWuMinor,
    topBatchRecipeId: bestNet.recipeId,
    topBatchMinor: bestNet.batchOverInputsMinor,
    rows,
    statusLabel: `Top Works Yield: ${bestWu.recipeId} (${formatMinorCreditsCompact(bestWu.overInputsPerWuMinor)}/WU ${BEFORE_WORKS_FEE})`,
    advisoryNote: `Best Works yield: ${bestWu.label} (${formatMinorCreditsCompact(bestWu.bomCostMinor)} BOM -> ${formatMinorCreditsCompact(bestWu.batchBuybackMinor)} buyback: ${formatMinorCreditsCompact(bestWu.batchOverInputsMinor)} / ${formatMinorCreditsCompact(bestWu.overInputsPerWuMinor)}/WU ${BEFORE_WORKS_FEE}; a port buys up to ${PART_BUYBACK_CAP}, refills 1 per IC day). Highest batch: ${bestNet.label} (${formatMinorCreditsCompact(bestNet.batchOverInputsMinor)} ${BEFORE_WORKS_FEE}). Beam refit rule: Mk1 laser deals ${CONSTANTS.beam_armor_permille / 10}% dmg to armor (${(WEAPONS.laser_mk1.round_damage * CONSTANTS.beam_armor_permille) / 1000}) vs 100% (${WEAPONS.laser_mk1.round_damage}) to internals (${WEAPONS.laser_mk1.heat_per_shot} heat/60 cap) — pair with 105 mm cannon for armor.`,
    quoteTopMarginCommand: `+works/quote ${bestWu.recipeId}`,
    quoteLaserMountCommand: "+works/quote mount_laser",
    checkBayCommand: "+bay ship",
  };
}

// ── Wave QE: Interplanetary Transit Corridor Matrix & Multi-Hop Provisions Planner + Two-Stage Entanglement Relay Chain & Coverage Planner ──

interface InterplanetaryCorridorDef {
  routeId: string;
  label: string;
  fromPort: string;
  toPort: string;
  baseSeconds: number;
  hazard: number;
  interdiction: number;
  note: string;
}

/** The long passages of the lane. */
const WAVE_QE_CORRIDOR_MATRIX: readonly InterplanetaryCorridorDef[] = (
  [
    ["ceres_stickney_direct", "Ceres <-> Stickney (Direct)", "Clean core freight corridor (zero Kirkwood duty or interdiction)."],
    ["ceres_stickney", "Ceres <-> Stickney (Via Kirkwood)", `Slower than Direct; passes Kirkwood Depot (hazard ${ROUTES.ceres_stickney.hazard}, interdiction ${ROUTES.ceres_stickney.interdiction}). +ship/plan names any duty.`],
    ["ceres_aitken", "Ceres -> Luna (Aitken)", "To the Luna foundry (boards, relay fabrication & deep process mill bids)."],
    ["aitken_voltaire", "Luna (Aitken) -> Deimos (Voltaire)", "Inner link to Deimos anchorage, a short hop from Stickney."],
    ["voltaire_stickney", "Deimos (Voltaire) -> Stickney", "Martian moon local orbital hop."],
    ["stickney_isidis", "Stickney <-> Mars (Isidis)", "Mars orbital/surface shuttle leg."],
    ["ceres_rheasilvia", "Ceres <-> Vesta (Rheasilvia)", "One way — deep Vesta run, NOT a 1h Ceres local surface hop."],
    ["aitken_ligeia", "Luna (Aitken) <-> Titan (Ligeia)", "Outer haul: two crew need more than a Dray's locker holds."],
    ["ligeia_voltaire", "Titan (Ligeia) -> Deimos (Voltaire)", "Outer return, quicker than by Luna/Aitken."],
  ] as const
).map(([routeId, label, use]) => {
  const { from, to, hazard, interdiction } = ROUTES[routeId];
  const secs = routeSecs(routeId);
  const time = secs < 3600 ? (secs < 60 ? `${secs}s` : `${Math.round(secs / 60)}m`) : `${daysOf(routeId)}d`;
  return { routeId, label, fromPort: from, toPort: to, baseSeconds: secs, hazard, interdiction, note: `${time} IC. ${use}` };
});

export interface InterplanetaryCorridorRow {
  routeId: string;
  label: string;
  fromPort: string;
  toPort: string;
  baseSeconds: number;
  transitDaysTenths: number;
  soloProvisionsNeededDays: number;
  twoCrewProvisionsNeededDays: number;
  hazard: number;
  interdiction: number;
  soloStoresCleared: boolean;
  twoCrewExceedsDrayLocker: boolean;
  note: string;
}

export interface InterplanetaryCorridorMatrixPlan {
  localPortId: string;
  storesCrewDays: number;
  drayLockerMaxCrewDays: number;
  localCeresSurfaceHopSeconds: number;
  vestaTransitDaysTenths: number;
  titanReturnSavingsDaysTenths: number;
  soloClearedCount: number;
  rows: InterplanetaryCorridorRow[];
  status: "stores_deep_ready" | "stores_core_ready" | "stores_low";
  statusLabel: string;
  advisoryNote: string;
  checkChartCommand: string;
  planCoreLegCommand: string;
  checkShipCommand: string;
}

export function buildInterplanetaryCorridorMatrixPlanner(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): InterplanetaryCorridorMatrixPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const storesCrewDays = Math.max(0, Math.round(trade?.stowage?.provisionsCrewDays ?? 0));
  const drayLockerMaxCrewDays = lockerCrewDays("dray");

  const rows: InterplanetaryCorridorRow[] = WAVE_QE_CORRIDOR_MATRIX.map((c) => {
    const transitDaysTenths = Math.round((c.baseSeconds * 10) / 86_400);
    const soloDays = Math.max(1, storesDays(c.baseSeconds));
    const twoCrewDays = soloDays * 2;
    return {
      routeId: c.routeId,
      label: c.label,
      fromPort: c.fromPort,
      toPort: c.toPort,
      baseSeconds: c.baseSeconds,
      transitDaysTenths,
      soloProvisionsNeededDays: soloDays,
      twoCrewProvisionsNeededDays: twoCrewDays,
      hazard: c.hazard,
      interdiction: c.interdiction,
      soloStoresCleared: storesCrewDays >= soloDays,
      twoCrewExceedsDrayLocker: twoCrewDays > drayLockerMaxCrewDays,
      note: c.note,
    };
  });

  const soloClearedCount = rows.filter((r) => r.soloStoresCleared).length;
  const titanReturnSavingsDaysTenths = Math.round(
    ((routeSecs("ligeia_aitken") - routeSecs("ligeia_voltaire")) * 10) / 86_400,
  );
  const vestaTransitDaysTenths = Math.round((routeSecs("ceres_rheasilvia") * 10) / 86_400);

  let status: InterplanetaryCorridorMatrixPlan["status"] = "stores_low";
  let statusLabel = `Low Stores (${storesCrewDays}d) · Stock Before Deep Legs`;
  const titanDays = storesDays(routeSecs("aitken_ligeia"));
  if (storesCrewDays >= titanDays) {
    status = "stores_deep_ready";
    statusLabel = `Outer-System Ready (${storesCrewDays}d · ${soloClearedCount}/${rows.length} Legs)`;
  } else if (storesCrewDays >= storesDays(routeSecs("ceres_aitken"))) {
    status = "stores_core_ready";
    statusLabel = `Inner Belt Ready (${storesCrewDays}d · ${soloClearedCount}/${rows.length} Legs)`;
  }

  return {
    localPortId,
    storesCrewDays,
    drayLockerMaxCrewDays,
    localCeresSurfaceHopSeconds: routeSecs("ceres_ahuna"),
    vestaTransitDaysTenths,
    titanReturnSavingsDaysTenths,
    soloClearedCount,
    rows,
    status,
    statusLabel,
    advisoryNote: `Stores: ${storesCrewDays}d / ${drayLockerMaxCrewDays}d locker (${soloClearedCount}/${rows.length} solo legs cleared). Ceres local sites are ${(routeSecs("ceres_ahuna") / 3600).toFixed(1)}h, but Vesta/Rheasilvia is ${(vestaTransitDaysTenths / 10).toFixed(1)}d one-way! Returning from Titan via Deimos/Voltaire (${daysOf("ligeia_voltaire")}d) saves ${(titanReturnSavingsDaysTenths / 10).toFixed(1)}d vs Luna/Aitken (${daysOf("ligeia_aitken")}d); Titan solo needs ${titanDays}d (2 crew = ${titanDays * 2}d > ${drayLockerMaxCrewDays}d Dray cap).`,
    checkChartCommand: "+chart",
    planCoreLegCommand: planTo(trade, "stickney", "ceres"),
    checkShipCommand: "+ship",
  };
}

const TRUNKS = Object.entries(RELAYS.trunks).map(([id, trunk]) => ({ id, ...trunk }));
const TRUNK_COUNT = TRUNKS.length;
const TRUNK_UNITS_PER_SEC = TRUNKS[0]!.units_per_ic_sec;
/** The ends of the fixed trunks, each with the rooms that it covers. */
const RELAY_NODES = Object.entries(RELAYS.nodes).map(([id, node]) => ({
  id,
  label: node.label.replace("relay endpoint", "Relay Endpoint"),
  rooms: Object.values(node.rooms).reduce((sum, rooms) => sum + rooms, 0),
  trunks: TRUNKS.filter((trunk) => trunk.ends.includes(id)),
}));

export interface RelayNetworkNodeRow {
  nodeId: string;
  label: string;
  coveredRoomCount: number;
  trunkCapacityUnitsPerSec: number;
  trunkBytesPerSec: number;
}

export interface TwoStageRelayChainPlan {
  localPortId: string;
  atLunaFoundry: boolean;
  stage1BlankWorkUnits: number;
  stage1BlankBomMinor: number;
  stage1StowageRestriction: string;
  stage2PairWorkUnits: number;
  stage2AdditionalBomMinor: number;
  totalChainWorkUnits: number;
  totalChainDaysTenths: number;
  totalChainBomMinor: number;
  retailStandardDayMinor: number;
  retailPriorityDayMinor: number;
  retailSovereignDayMinor: number;
  trunkCount: number;
  titanHasPublicRelay: boolean;
  nodes: RelayNetworkNodeRow[];
  status: "luna_foundry_ready" | "remote_port_advisory";
  statusLabel: string;
  advisoryNote: string;
  checkRelayPairCommand: string;
  checkRelayStockCommand: string;
  checkRelayFleetCommand: string;
}

export function buildTwoStageRelayChainPlanner(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): TwoStageRelayChainPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);
  const atLunaFoundry = localPortId === "luna";

  const { blankInputMinor: stage1BlankBomMinor, pairInputMinor: totalChainBomMinor } = relayInputCosts(trade);
  const stage2AdditionalBomMinor = totalChainBomMinor - stage1BlankBomMinor;
  const totalChainWorkUnits = RELAY_CHAIN_WORK_UNITS;
  const totalChainDays = (totalChainWorkUnits / FACILITY_WORK_UNITS_PER_DAY).toFixed(1);

  const retailStandardDayMinor = RELAYS.standard_daily_minor;
  const retailPriorityDayMinor = RELAYS.priority_daily_minor;
  const retailSovereignDayMinor = RELAYS.sovereign_daily_minor;

  const nodes: RelayNetworkNodeRow[] = RELAY_NODES.map((node) => ({
    nodeId: node.id,
    label: node.id === "malapert" ? "Malapert / Aitken Hub" : node.id === "phobos" ? "Phobos / Voltaire Endpoint" : node.label,
    coveredRoomCount: node.rooms,
    trunkCapacityUnitsPerSec: TRUNK_UNITS_PER_SEC,
    trunkBytesPerSec: TRUNK_UNITS_PER_SEC * RELAYS.bytes_per_unit,
  }));

  return {
    localPortId,
    atLunaFoundry,
    stage1BlankWorkUnits: RECIPES.relay_blank.work_units,
    stage1BlankBomMinor,
    stage1StowageRestriction: `${GOODS.relay_blank.stowage} (${GOODS.relay_blank.mass_kg.toLocaleString("en-US")} kg / ${GOODS.relay_blank.volume_l.toLocaleString("en-US")} L) — no ship hold carries relay blanks; fabricate both stages at Luna Foundry.`,
    stage2PairWorkUnits: RECIPES.private_pair.work_units,
    stage2AdditionalBomMinor,
    totalChainWorkUnits,
    totalChainDaysTenths: Math.round((totalChainWorkUnits * 10) / FACILITY_WORK_UNITS_PER_DAY),
    totalChainBomMinor,
    retailStandardDayMinor,
    retailPriorityDayMinor,
    retailSovereignDayMinor,
    trunkCount: TRUNK_COUNT,
    titanHasPublicRelay: PORTS.titan.fixed_relay,
    nodes,
    status: atLunaFoundry ? "luna_foundry_ready" : "remote_port_advisory",
    statusLabel: atLunaFoundry
      ? `Luna Foundry On-Site · ${formatMinorCreditsCompact(totalChainBomMinor)} ${BEFORE_WORKS_FEE} / ${totalChainDays}d`
      : `Luna Only · ${formatMinorCreditsCompact(totalChainBomMinor)} ${BEFORE_WORKS_FEE}`,
    advisoryNote: `Full 2-stage private relay pair at Luna Foundry (relay.entanglement): Stage 1 relay_blank (${BLANK_ALLOYS} alloys + ${BLANK_BOARDS} board, ${RECIPES.relay_blank.work_units} WU, stow.kit — non-haulable in ship holds!) + Stage 2 private_pair (+${PAIR_BOARDS} boards, ${RECIPES.private_pair.work_units} WU) = ${formatMinorCreditsCompact(totalChainBomMinor)} ${BEFORE_WORKS_FEE} over ${totalChainWorkUnits} WU (${totalChainDays}d IC). Public service costs ${formatWholeCredits(retailPriorityDayMinor)}/d (Priority) or ${formatWholeCredits(retailSovereignDayMinor)}/d (Sovereign). Malapert Exchange runs ${TRUNK_COUNT} trunks (${(TRUNK_UNITS_PER_SEC * RELAYS.bytes_per_unit).toLocaleString("en-US")} B/s) across ${nodes.length} nodes; Titan has NO public relay.`,
    checkRelayPairCommand: "+relaypair",
    checkRelayStockCommand: RELAY_STOCK_READ_COMMAND,
    checkRelayFleetCommand: "+relayfleet",
  };
}

// ── Wave QF: Power Plant Works Production & Refit Economics Advisor ──

interface PowerPlantWorksDef {
  recipeId: string;
  partId: string;
  label: string;
  alloysQty: number;
  partsQty: number;
  carbonOreQty: number;
  workUnits: number;
  outputQty: number;
  massKg: number;
  referenceMinor: number;
  vendorBuybackMinor: number;
  fittedHullsSummary: string;
}

const WAVE_QF_POWER_PLANTS: readonly PowerPlantWorksDef[] = (
  [
    ["plant_light", "Light Power Plant", "Prospector, Tender, Wrecker, Scout & Drone"],
    ["plant_vehicle", "Vehicle Power Plant", "Line Tanks, Escort, Heavy Tank & Tycho Crawler"],
    ["plant_walker", "Walker Power Plant", "Mk1 & Mk2 Biped Walkers"],
    ["plant_hauler", "Hauler Power Plant", "Dray, Dray-P & Tycho Lifter"],
  ] as const
).map(([recipeId, label, hulls]) => {
  const { partId, massKg, referenceMinor, buybackMinor, outputQty, workUnits } = partMade(recipeId);
  return {
    recipeId,
    partId,
    label: outputQty > 1 ? `${label} (${outputQty}x Batch)` : label,
    alloysQty: inputQty(recipeId, "structural_alloys"),
    partsQty: inputQty(recipeId, "industrial_parts"),
    carbonOreQty: inputQty(recipeId, "carbon_ore"),
    workUnits,
    outputQty,
    massKg,
    referenceMinor,
    vendorBuybackMinor: buybackMinor,
    fittedHullsSummary: `${hulls} (${massKg.toLocaleString("en-US")} kg; ${outputQty > 1 ? `${outputQty}x batch per ${workUnits} WU` : `${(workUnits / FACILITY_WORK_UNITS_PER_DAY).toFixed(1)}d Works`}).`,
  };
});

export interface PowerPlantWorksRow {
  recipeId: string;
  partId: string;
  label: string;
  workUnits: number;
  outputQty: number;
  massKg: number;
  bomCostMinor: number;
  buybackUnitMinor: number;
  /** Units of the batch that the port buys now. */
  sellableQty: number;
  batchBuybackMinor: number;
  /** The buyback over the inputs, before the works fee. */
  batchOverInputsMinor: number;
  overInputsPerWuMinor: number;
  fittedHullsSummary: string;
  quoteCommand: string;
}

export interface PowerPlantWorksEconomicsPlan {
  nonBuildablePlantCount: number;
  topPerWuRecipeId: string;
  topPerWuMinor: number;
  rows: PowerPlantWorksRow[];
  statusLabel: string;
  advisoryNote: string;
  quoteTopPlantCommand: string;
  quoteVehiclePlantCommand: string;
  checkBayCommand: string;
}

export function buildPowerPlantWorksAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): PowerPlantWorksEconomicsPlan {
  const rows: PowerPlantWorksRow[] = WAVE_QF_POWER_PLANTS.map((p) => {
    const bomCostMinor =
      costOfNeed(trade, "structural_alloys", p.alloysQty) +
      costOfNeed(trade, "industrial_parts", p.partsQty) +
      costOfNeed(trade, "carbon_ore", p.carbonOreQty);
    const sale = portPartSale(trade, p.partId, p.vendorBuybackMinor, p.outputQty);
    const { buybackUnitMinor, sellableQty, batchBuybackMinor } = sale;
    const batchOverInputsMinor = batchBuybackMinor - bomCostMinor;
    const overInputsPerWuMinor = Math.round(batchOverInputsMinor / p.workUnits);
    return {
      recipeId: p.recipeId,
      partId: p.partId,
      label: p.label,
      workUnits: p.workUnits,
      outputQty: p.outputQty,
      massKg: p.massKg,
      bomCostMinor,
      buybackUnitMinor,
      sellableQty,
      batchBuybackMinor,
      batchOverInputsMinor,
      overInputsPerWuMinor,
      fittedHullsSummary: p.fittedHullsSummary,
      quoteCommand: `+works/quote ${p.recipeId}`,
    };
  });

  const bestWu = rows.reduce((a, b) => (b.overInputsPerWuMinor > a.overInputsPerWuMinor ? b : a), rows[0]!);
  const haulerRow = rows.find((r) => r.recipeId === "plant_hauler")!;

  return {
    nonBuildablePlantCount: 2, // capital_mk1 (60t), station_mk1 (8t)
    topPerWuRecipeId: bestWu.recipeId,
    topPerWuMinor: bestWu.overInputsPerWuMinor,
    rows,
    statusLabel: `Top Plant: ${bestWu.recipeId} (${formatMinorCreditsCompact(bestWu.overInputsPerWuMinor)}/WU ${BEFORE_WORKS_FEE})`,
    advisoryNote: `Top Works plant: ${bestWu.label} (${formatMinorCreditsCompact(bestWu.bomCostMinor)} BOM -> ${formatMinorCreditsCompact(bestWu.batchBuybackMinor)} buyback = ${formatMinorCreditsCompact(bestWu.batchOverInputsMinor)} / ${formatMinorCreditsCompact(bestWu.overInputsPerWuMinor)}/WU ${BEFORE_WORKS_FEE}; a port buys up to ${PART_BUYBACK_CAP}, refills 1 per IC day). Hauler plant (${haulerRow.massKg / 1_000}t, ${haulerRow.workUnits / FACILITY_WORK_UNITS_PER_DAY}d) comes to only ${formatMinorCreditsCompact(haulerRow.overInputsPerWuMinor)}/WU ${BEFORE_WORKS_FEE} — build for refit only. Capital (60t) & Station (8t) plants are non-buildable.`,
    quoteTopPlantCommand: `+works/quote ${bestWu.recipeId}`,
    quoteVehiclePlantCommand: "+works/quote plant_vehicle",
    checkBayCommand: "+bay ship",
  };
}

// ── Wave QG: Space Ordnance Works Production & Reload Cost Estimator + Corridor Passenger Fare Negotiation & Follow-Up Directory ──

interface SpaceOrdnanceWorksDef {
  recipeId: string;
  goodSlug: string;
  label: string;
  workUnits: number;
  outputQty: number;
  unitMassKg: number;
  unitVolumeL: number;
  referenceMinor: number;
  drayReloadUnits: number;
  corvetteReloadUnits: number;
  halcyonReloadUnits: number;
  tacticalRole: string;
}

const WAVE_QG_SPACE_ORDNANCE: readonly SpaceOrdnanceWorksDef[] = (
  [
    ["pd_box", "Point-Defense Rotary Boxes", "Batch", `${GOODS.pd_box.rounds_per_unit} linked rotary rds/box`, "pd_boxes"],
    ["spinal_round", "Spinal Gun Rounds", "Batch", `${SPACE_MOUNTS.spinal.round_damage}-dmg slug that point defense does not stop`, "spinal_rounds"],
    ["torpedo", "Guided Space Torpedoes", "Salvo", `${SPACE_MOUNTS.tubes.warhead_damage}-dmg guided strike torpedo`, "torpedoes"],
  ] as const
).map(([recipeId, label, batch, use, magazine]) => {
  const { output_qty, work_units } = RECIPES[recipeId];
  const good = GOODS[recipeId];
  const reload = (fit: keyof typeof SPACE_FITS): number =>
    magazine === "pd_boxes" ? pdBoxes(fit) : SPACE_FITS[fit][magazine];
  return {
    recipeId,
    goodSlug: recipeId,
    label: `${label} (${output_qty}x ${batch})`,
    workUnits: work_units,
    outputQty: output_qty,
    unitMassKg: good.mass_kg,
    unitVolumeL: good.volume_l,
    referenceMinor: good.reference_minor,
    drayReloadUnits: reload("dray"),
    corvetteReloadUnits: reload("corvette"),
    halcyonReloadUnits: reload("halcyon"),
    tacticalRole: `${use} (${good.mass_kg} kg). Batch makes ${output_qty}; Dray carries ${reload("dray")}, Corvette ${reload("corvette")}, Halcyon ${reload("halcyon")}.`,
  };
});

export interface SpaceOrdnanceWorksRow {
  recipeId: string;
  goodSlug: string;
  label: string;
  workUnits: number;
  outputQty: number;
  batchBomMinor: number;
  /** One unit's share of the inputs, before the works fee. */
  craftedUnitMinor: number;
  referenceUnitMinor: number;
  batchRefValueMinor: number;
  drayReloadUnits: number;
  corvetteReloadUnits: number;
  halcyonReloadUnits: number;
  tacticalRole: string;
  quoteCommand: string;
}

export interface SpaceOrdnanceWorksPlan {
  alloysAskMinor: number;
  carbonOreAskMinor: number;
  volatilesAskMinor: number;
  sharedBatchBomMinor: number;
  drayFullPdVendorMinor: number;
  drayFullPdCraftedMinor: number;
  corvetteFullReloadVendorMinor: number;
  corvetteFullReloadCraftedMinor: number;
  rows: SpaceOrdnanceWorksRow[];
  status: "works_ordnance_ready";
  statusLabel: string;
  advisoryNote: string;
  quotePdBoxCommand: string;
  quoteTorpedoCommand: string;
  checkBayCommand: string;
}

export function buildSpaceOrdnanceWorksEstimator(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SpaceOrdnanceWorksPlan {
  const alloysAskMinor = costOfNeed(trade, "structural_alloys", 1);
  const carbonOreAskMinor = costOfNeed(trade, "carbon_ore", 1);
  const volatilesAskMinor = costOfNeed(trade, "volatiles", 1);
  // The three recipes take the same goods.
  const sharedBatchBomMinor = batchInputCost(trade, "pd_box");

  const rows: SpaceOrdnanceWorksRow[] = WAVE_QG_SPACE_ORDNANCE.map((o) => {
    const batchRefValueMinor = o.referenceMinor * o.outputQty;
    const craftedUnitMinor = Math.round(sharedBatchBomMinor / o.outputQty);
    return {
      recipeId: o.recipeId,
      goodSlug: o.goodSlug,
      label: o.label,
      workUnits: o.workUnits,
      outputQty: o.outputQty,
      batchBomMinor: sharedBatchBomMinor,
      craftedUnitMinor,
      referenceUnitMinor: o.referenceMinor,
      batchRefValueMinor,
      drayReloadUnits: o.drayReloadUnits,
      corvetteReloadUnits: o.corvetteReloadUnits,
      halcyonReloadUnits: o.halcyonReloadUnits,
      tacticalRole: o.tacticalRole,
      quoteCommand: `+works/quote ${o.recipeId}`,
    };
  });

  const pdRow = rows[0]!;
  const spinalRow = rows[1]!;
  const torpRow = rows[2]!;
  const drayFullPdVendorMinor = pdRow.drayReloadUnits * pdRow.referenceUnitMinor;
  const drayFullPdCraftedMinor = Math.round((pdRow.drayReloadUnits * sharedBatchBomMinor) / pdRow.outputQty);
  const corvetteFullReloadVendorMinor =
    pdRow.corvetteReloadUnits * pdRow.referenceUnitMinor +
    spinalRow.corvetteReloadUnits * spinalRow.referenceUnitMinor +
    torpRow.corvetteReloadUnits * torpRow.referenceUnitMinor;
  const corvetteFullReloadCraftedMinor =
    Math.round((pdRow.corvetteReloadUnits * sharedBatchBomMinor) / pdRow.outputQty) +
    Math.round((spinalRow.corvetteReloadUnits * sharedBatchBomMinor) / spinalRow.outputQty) +
    Math.round((torpRow.corvetteReloadUnits * sharedBatchBomMinor) / torpRow.outputQty);

  return {
    alloysAskMinor,
    carbonOreAskMinor,
    volatilesAskMinor,
    sharedBatchBomMinor,
    drayFullPdVendorMinor,
    drayFullPdCraftedMinor,
    corvetteFullReloadVendorMinor,
    corvetteFullReloadCraftedMinor,
    rows,
    status: "works_ordnance_ready",
    statusLabel: `Batch Inputs ${formatMinorCreditsCompact(sharedBatchBomMinor)}, ${BEFORE_WORKS_FEE}`,
    advisoryNote: `All 3 space ordnance batches share a ${formatMinorCreditsCompact(sharedBatchBomMinor)} BOM (1 alloy + 1 carbon_ore + 1 volatile) ${BEFORE_WORKS_FEE}: pd_box makes ${pdRow.outputQty} boxes (${formatMinorCreditsCompact(pdRow.batchRefValueMinor)} ref, ${Math.floor(pdRow.outputQty / pdRow.drayReloadUnits)} full Dray reloads), spinal_round makes ${spinalRow.outputQty} (${formatMinorCreditsCompact(spinalRow.batchRefValueMinor)} ref), torpedo makes ${torpRow.outputQty} (${formatMinorCreditsCompact(torpRow.batchRefValueMinor)} ref). Dray full PD rearm: ${formatMinorCreditsCompact(drayFullPdVendorMinor)} vendor vs ${formatMinorCreditsCompact(drayFullPdCraftedMinor)} of inputs. The quote has the fee.`,
    quotePdBoxCommand: "+works/quote pd_box",
    quoteTorpedoCommand: "+works/quote torpedo",
    checkBayCommand: "+bay ship",
  };
}

export interface CorridorPassengerOpportunityRow {
  passengerId: string;
  name: string;
  originPortId: "ceres" | "stickney";
  destinationPortId: "ceres" | "stickney";
  loungeLocation: string;
  openingFareMinor: number;
  maxFareMinor: number;
  provisionsCostMinor: number;
  openingNetMarginMinor: number;
  maxNetMarginMinor: number;
  followUpQuestTitle: string;
  followUpSummary: string;
  isAtCurrentPort: boolean;
}

export interface CorridorPassengerDirectoryPlan {
  localPortId: string;
  directTransitDays: number;
  roundTripOpeningNetMinor: number;
  roundTripMaxNetMinor: number;
  localTraveler: CorridorPassengerOpportunityRow | null;
  travelers: CorridorPassengerOpportunityRow[];
  status: "local_traveler_available" | "remote_corridor_advisory";
  statusLabel: string;
  advisoryNote: string;
  checkPassageCommand: string;
  checkQuestCommand: string;
  planPassageLegCommand: string;
}

export function buildCorridorPassengerDirectoryAdvisor(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): CorridorPassengerDirectoryPlan {
  const localPortId = normalizeSpreadPortKey(trade?.venueId, trade?.portName);

  const [nadia, leila] = TRAVELERS;
  const directTransitDays = storesDays(quickestSecs(nadia!.from, nadia!.to)!);
  const provCostMinor = costOfNeed(trade, "provisions", directTransitDays);
  const opportunity = (
    traveler: (typeof TRAVELERS)[number],
    words: Pick<CorridorPassengerOpportunityRow, "loungeLocation" | "followUpQuestTitle" | "followUpSummary">,
  ): CorridorPassengerOpportunityRow => ({
    passengerId: traveler.id,
    name: traveler.name,
    originPortId: traveler.from as "ceres" | "stickney",
    destinationPortId: traveler.to as "ceres" | "stickney",
    openingFareMinor: traveler.opening_fare_minor,
    maxFareMinor: traveler.max_fare_minor,
    provisionsCostMinor: provCostMinor,
    openingNetMarginMinor: traveler.opening_fare_minor - provCostMinor,
    maxNetMarginMinor: traveler.max_fare_minor - provCostMinor,
    isAtCurrentPort: localPortId === traveler.from,
    ...words,
  });
  const travelers: CorridorPassengerOpportunityRow[] = [
    opportunity(nadia!, {
      loungeLocation: "Ceres · Slack Line",
      followUpQuestTitle: "See her safely there (Ma)",
      followUpSummary: "Accept Ma's optional favor at Slack Line BEFORE delivering Nadia to Stickney for a one-time relationship bonus.",
    }),
    opportunity(leila!, {
      loungeLocation: "Stickney · Shift Board",
      followUpQuestTitle: "A second reading -> Trade or Survey branch",
      followUpSummary: "Post-arrival at Ceres, inspect Exchange Hall sample tap, then choose either fittings trade OR surface scan/sounding.",
    }),
  ];

  const localTraveler = travelers.find((t) => t.isAtCurrentPort) ?? null;
  const roundTripOpeningNetMinor = travelers.reduce((sum, t) => sum + t.openingNetMarginMinor, 0);
  const roundTripMaxNetMinor = travelers.reduce((sum, t) => sum + t.maxNetMarginMinor, 0);
  const planPassageLegCommand = planTo(trade, "stickney", "ceres");

  return {
    localPortId,
    directTransitDays,
    roundTripOpeningNetMinor,
    roundTripMaxNetMinor,
    localTraveler,
    travelers,
    status: localTraveler ? "local_traveler_available" : "remote_corridor_advisory",
    statusLabel: localTraveler
      ? `${localTraveler.name} Here · ${formatMinorCreditsCompact(localTraveler.openingFareMinor)}–${formatMinorCreditsCompact(localTraveler.maxFareMinor)}`
      : `2 Persistent Travelers · +${formatMinorCreditsCompact(roundTripMaxNetMinor)} RT Max`,
    advisoryNote: localTraveler
      ? `${localTraveler.name} (${localTraveler.loungeLocation} -> ${localTraveler.destinationPortId}): ${formatWholeCredits(localTraveler.openingFareMinor)} opening / ${formatWholeCredits(localTraveler.maxFareMinor)} max funded (${formatMinorCreditsCompact(localTraveler.openingNetMarginMinor)}–${formatMinorCreditsCompact(localTraveler.maxNetMarginMinor)} net after ${formatMinorCreditsCompact(provCostMinor)} ${directTransitDays}d provisions). Follow-up: ${localTraveler.followUpQuestTitle}. Persistent traveler — negotiate & board before departure.`
      : `Two persistent corridor travelers: Nadia Okafor-Sato (Ceres Slack Line -> Stickney, Ma's favor) & Leila Mensah-Kovács (Stickney Shift Board -> Ceres, Exchange sample tap + Trade/Survey branch). Both fund ${nadia!.opening_fare_minor / 100}–${formatWholeCredits(nadia!.max_fare_minor)} (${formatMinorCreditsCompact(roundTripOpeningNetMinor)}–${formatMinorCreditsCompact(roundTripMaxNetMinor)} RT net after provisions).`,
    checkPassageCommand: "+passage",
    checkQuestCommand: "+quest",
    planPassageLegCommand,
  };
}

// ── Wave QH: Dray-P Vehicle Bay Fit & Surface Sortie Pairing Planner ──

export interface DrayPBayPairingRow {
  id: string;
  label: string;
  massTonnes: number;
  volumeM3: number;
  massMarginTonnes: number;
  volumeMarginM3: number;
  fitsBay: boolean;
  maxTowTonnes: number;
  roleSummary: string;
}

export interface DrayPBayPairingPlan {
  hullClass: string;
  isDrayP: boolean;
  drayHoldTonnes: number;
  drayHoldM3: number;
  drayPHoldTonnes: number;
  drayPHoldVolumeL: number;
  baySlotLimit: number;
  bayMassLimitTonnes: number;
  bayVolumeLimitM3: number;
  railPayloadCeilingKg: number;
  drayPRailHeadroomKg: number;
  validPairingCount: number;
  pairings: DrayPBayPairingRow[];
  status: "bay_equipped" | "hauler_refit_needed";
  statusLabel: string;
  advisoryNote: string;
  checkTvCommand: string;
  checkShipCommand: string;
  checkCoopCommand: string;
}

export function buildDrayPBayPairingPlanner(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): DrayPBayPairingPlan {
  const hullClass = shipUnitKey(trade) || "dray";
  const isDrayP = hullClass === "dray_p";
  const bayMassLimitTonnes = tonnes(DRAY_P_BAY.mass_kg);
  const bayVolumeLimitM3 = DRAY_P_BAY.volume_l / 1000;

  const rig = UNITS.tv_prospector;
  const richYield = TOOLS.drill.yield_t.rich;
  const rawPairs = (
    [
      ["2x_prospector", "2x Prospector", "tv_prospector", "tv_prospector", `Max mining throughput (${tonnes(2 * rig.hopper_kg)}t combined hopper; ${2 * richYield}t/${RIG_DRILL_CYCLE_IC_MINS}m on Rich pockets); unarmed.`],
      ["prospector_tender", "Prospector + Tender", "tv_prospector", "tv_tender", `Sustained field mining with ${tonnes(UNITS.tv_tender.stores_kg)}t/${UNITS.tv_tender.stores_l / 1000}m3 mobile spares/ammo stores & ${tonnes(UNITS.tv_tender.tow_kg)}t recovery.`],
      ["prospector_escort", "Prospector + Escort", "tv_prospector", "tv_escort", "Armed 105mm/Class II escort security beside 1 core-drill prospector for raided sites."],
      ["2x_escort", "2x Escort", "tv_escort", "tv_escort", "Twin 105mm line-tank security fireteam for contested ground landings."],
      ["prospector_wrecker", "Prospector + Wrecker", "tv_prospector", "tv_wrecker", `Mining + ${tonnes(UNITS.tv_wrecker.tow_kg)}t heavy tow capable of recovering ${LINE_TANK_T}t raider line tanks.`],
      ["escort_wrecker", "Escort + Wrecker", "tv_escort", "tv_wrecker", "Armed combat salvage & line-tank recovery team."],
      ["2x_wrecker", "2x Wrecker", "tv_wrecker", "tv_wrecker", "Two heavy tows."],
    ] as const
  ).map(([id, label, first, second, roleSummary]) => ({
    id,
    label,
    massTonnes: tonnes(UNITS[first].dry_mass_kg + UNITS[second].dry_mass_kg),
    volumeM3: (UNITS[first].bay_volume_l + UNITS[second].bay_volume_l) / 1000,
    maxTowTonnes: tonnes(Math.max(UNITS[first].tow_kg, UNITS[second].tow_kg)),
    roleSummary,
  }));

  const pairings: DrayPBayPairingRow[] = rawPairs.map((p) => {
    const massMarginTonnes = bayMassLimitTonnes - p.massTonnes;
    const volumeMarginM3 = bayVolumeLimitM3 - p.volumeM3;
    return {
      ...p,
      massMarginTonnes,
      volumeMarginM3,
      fitsBay: massMarginTonnes >= 0 && volumeMarginM3 >= 0,
    };
  });

  const validPairingCount = pairings.filter((p) => p.fitsBay).length;
  const { dray, dray_p: drayP } = UNITS;
  // What the ceiling leaves with everything full: the hold, the tank, the locker, the berths, and two Prospectors in the bay.
  const railHeadroomKg =
    drayP.payload_ceiling_kg -
    (drayP.cargo_kg + drayP.propellant_kg + drayP.provisions_kg + drayP.berths * drayP.occupant_kg + 2 * rig.dry_mass_kg);
  const bay = `${DRAY_P_BAY.slots} slots, ${bayMassLimitTonnes}t / ${bayVolumeLimitM3}m3`;
  const hold = `${tonnes(drayP.cargo_kg)}t / ${drayP.cargo_l / 1000}m3`;
  const heaviest = pairings.filter((p) => p.fitsBay).reduce((a, b) => (b.massTonnes > a.massTonnes ? b : a));
  const tooBig = pairings
    .filter((p) => !p.fitsBay)
    .map((p) => `${p.label} (${p.massTonnes}t / ${p.volumeM3}m3) exceeds the bay.`)
    .join(" ");

  return {
    hullClass,
    isDrayP,
    drayHoldTonnes: tonnes(dray.cargo_kg),
    drayHoldM3: dray.cargo_l / 1000,
    drayPHoldTonnes: tonnes(drayP.cargo_kg),
    drayPHoldVolumeL: drayP.cargo_l,
    baySlotLimit: DRAY_P_BAY.slots,
    bayMassLimitTonnes,
    bayVolumeLimitM3,
    railPayloadCeilingKg: drayP.payload_ceiling_kg,
    drayPRailHeadroomKg: railHeadroomKg,
    validPairingCount,
    pairings,
    status: isDrayP ? "bay_equipped" : "hauler_refit_needed",
    statusLabel: isDrayP
      ? `Dray-P Bay Active · ${validPairingCount}/${pairings.length} Pairings Fit`
      : `Standard Dray · Refit Prospector (-${tonnes(dray.cargo_kg - drayP.cargo_kg)}t Hold)`,
    advisoryNote: isDrayP
      ? `Dray-P stern bay (${bay}; ${hold} hold with stow.ore, ${railHeadroomKg.toLocaleString("en-US")} kg rail headroom) fits ${validPairingCount} two-rig teams up to ${heaviest.label} (${heaviest.massTonnes}t / ${heaviest.volumeM3}m3 for ${heaviest.maxTowTonnes}t line-tank salvage). ${tooBig}`
      : `Standard Dray carries ${tonnes(dray.cargo_kg)}t / ${dray.cargo_l / 1000}m3 bulk (no vehicle bay). +coop/refit prospector converts to Dray-P (${hold} + stow.ore) with a stern bay (${bay}) fitting ${validPairingCount} two-rig pairings up to ${heaviest.label} (${heaviest.massTonnes}t / ${heaviest.volumeM3}m3).`,
    checkTvCommand: "+tv",
    checkShipCommand: "+ship",
    checkCoopCommand: "+coop",
  };
}

// ── Wave QJ: Outer-System Grand Arbitrage & Concord Relief Planner + Five-Port Bunkering, Provisions & Emergency Scarcity Atlas ──

export interface OuterSystemArbitrageLegRow {
  id: string;
  label: string;
  originPortId: string;
  destPortId: string;
  transitDaysTenths: number;
  loadMixSummary: string;
  grossMarginMinor: number;
  pureSingleGoodBestMinor: number;
  mixBonusMinor: number;
  marginPerIcDayMinor: number;
  buyerOrgSummary: string;
}

export interface OuterSystemArbitragePlan {
  localPortId: string;
  atLunaReliefOffice: boolean;
  concordReliefHullName: string;
  concordReliefUnit: string;
  concordReliefPrefix: string;
  concordReliefStakeMinor: number;
  concordReliefBuyoutMinor: number;
  concordReliefSharePermille: number;
  concordReliefDormancyRealDays: number;
  topSingleTripMarginMinor: number;
  topVelocityPerIcDayMinor: number;
  legs: OuterSystemArbitrageLegRow[];
  status: "luna_relief_and_outbound" | "titan_backhaul_ready" | "regional_arbitrage_ready";
  statusLabel: string;
  advisoryNote: string;
  checkMarketCommand: string;
  planTopRunCommand: string;
  checkDepthBoardsCommand: string;
}

/** A full Dray's hold of two goods, from the posted ask of one port to the posted bid of the other. */
function outerLeg(
  id: string,
  name: string,
  from: PortId,
  to: PortId,
  mix: readonly (readonly [GoodId, number])[],
): OuterSystemArbitrageLegRow {
  const secs = quickestSecs(from, to)!;
  const unitMargin = (good: GoodId): number => postedBid(to, good)!.price_minor - PORTS[from].asks[good]!;
  const { cargo_kg, cargo_l } = UNITS.dray;
  const alone = ([good]: readonly [GoodId, number]): number =>
    unitMargin(good) * Math.min(Math.floor(tonnes(cargo_kg)), Math.floor(cargo_l / GOODS[good].volume_l));
  const load = mix.reduce((sum, [, qty]) => sum + qty, 0);
  const loadM3 = mix.reduce((sum, [good, qty]) => sum + qty * GOODS[good].volume_l, 0) / 1000;
  const grossMarginMinor = mix.reduce((sum, [good, qty]) => sum + qty * unitMargin(good), 0);
  const pureSingleGoodBestMinor = Math.max(...mix.map(alone));
  const bids = mix.map(([good]) => postedBid(to, good)!);
  return {
    id,
    label: `${name} (${(secs / 86_400).toFixed(1)}d)`,
    originPortId: from,
    destPortId: to,
    transitDaysTenths: Math.round((secs * 10) / 86_400),
    loadMixSummary: `${mix.map(([good, qty]) => `${qty}t ${good} (+${formatWholeCredits(unitMargin(good))})`).join(" + ")} = ${load}t / ${loadM3}m3`,
    grossMarginMinor,
    pureSingleGoodBestMinor,
    mixBonusMinor: grossMarginMinor - pureSingleGoodBestMinor,
    marginPerIcDayMinor: Math.round((grossMarginMinor * 86_400) / secs),
    buyerOrgSummary: `${bids[0]!.buyer} (${bids.map((bid) => `${bid.good} @ ${formatWholeCredits(bid.price_minor)}, ${bid.cap.toLocaleString("en-US")} cap / ${bid.per_ic_day}/d`).join("; ")})`,
  };
}

const OUTWARD_MIX = [["instrument_boards", 40], ["structural_alloys", 60]] as const;
const TITAN_MIX = [["volatiles", 75], ["carbon_feedstock", 25]] as const;
const OUTER_LEGS: OuterSystemArbitrageLegRow[] = [
  outerLeg("luna_deimos_mixed", "Luna -> Deimos Optimal Mix", "luna", "deimos", OUTWARD_MIX),
  outerLeg("luna_titan_mixed", "Luna -> Titan Optimal Mix", "luna", "titan", OUTWARD_MIX),
  outerLeg("titan_deimos_mixed", "Titan -> Deimos Backhaul Mix", "titan", "deimos", TITAN_MIX),
  outerLeg("titan_luna_mixed", "Titan -> Luna Direct Backhaul Mix", "titan", "luna", TITAN_MIX),
];

export function buildOuterSystemArbitragePlanner(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): OuterSystemArbitragePlan {
  const localPortId = normalizeCorridorHubId(trade?.venueId || trade?.portName || "ceres") || "ceres";
  const atLunaReliefOffice = localPortId === "luna";

  const legs = OUTER_LEGS;
  const [lunaDeimos, lunaTitan, titanDeimos, titanLuna] = legs as [OuterSystemArbitrageLegRow, OuterSystemArbitrageLegRow, OuterSystemArbitrageLegRow, OuterSystemArbitrageLegRow];
  const topSingleTripMarginMinor = Math.max(...legs.map((leg) => leg.grossMarginMinor));
  const topVelocityPerIcDayMinor = Math.max(...legs.map((leg) => leg.marginPerIcDayMinor));
  const status: OuterSystemArbitragePlan["status"] = atLunaReliefOffice
    ? "luna_relief_and_outbound"
    : localPortId === "titan"
      ? "titan_backhaul_ready"
      : "regional_arbitrage_ready";
  const planTopRunCommand = planTo(trade, "deimos", "isidis", "stickney");
  const margin = (leg: OuterSystemArbitrageLegRow): string => formatWholeCredits(leg.grossMarginMinor);
  const perDay = (leg: OuterSystemArbitrageLegRow): string => formatWholeCredits(Math.round(leg.marginPerIcDayMinor / 100) * 100);
  const days = (leg: OuterSystemArbitrageLegRow): string => (leg.transitDaysTenths / 10).toFixed(1);
  const relief = `Concord Relief at Luna's berth gallery charters the Halcyon ${RELIEF.hull_names[0]} (${formatWholeCredits(RELIEF.stake_minor)} stake/buyout, ${RELIEF.share_permille / 10}% lay, ${RELIEF.dormancy_real_days}d dormancy).`;

  return {
    localPortId,
    atLunaReliefOffice,
    concordReliefHullName: RELIEF.hull_names[0]!,
    concordReliefUnit: RELIEF.unit,
    concordReliefPrefix: RELIEF.registry_prefix,
    concordReliefStakeMinor: RELIEF.stake_minor,
    concordReliefBuyoutMinor: RELIEF.buyout_minor,
    concordReliefSharePermille: RELIEF.share_permille,
    concordReliefDormancyRealDays: RELIEF.dormancy_real_days,
    topSingleTripMarginMinor,
    topVelocityPerIcDayMinor,
    legs,
    status,
    statusLabel: atLunaReliefOffice
      ? `At Luna · +${margin(lunaTitan)} Titan / +${margin(lunaDeimos)} Deimos (${days(lunaDeimos)}d)`
      : localPortId === "titan"
        ? `At Titan · +${margin(titanDeimos)} Deimos Backhaul`
        : "Outer Arb · 40t Boards + 60t Alloys = 100% Hold",
    advisoryNote: atLunaReliefOffice
      ? `At Aitken Highport (Luna): mix ${lunaDeimos.loadMixSummary} — yields +${margin(lunaDeimos)} in ${days(lunaDeimos)}d to Deimos (${perDay(lunaDeimos)}/IC-day) or +${margin(lunaTitan)} to Titan. ${relief}`
      : localPortId === "titan"
        ? `At Ligeia Terminal (Titan): load ${titanDeimos.loadMixSummary} — nets +${margin(titanDeimos)} to Deimos in ${days(titanDeimos)}d (Luna: +${margin(titanLuna)} in ${days(titanLuna)}d). Bunker propellant here at ${formatWholeCredits(PORTS.titan.asks.propellant!)}/t!`
        : `Outer-system density-mix arbitrage: Luna -> Deimos pays +${margin(lunaDeimos)} in ${days(lunaDeimos)}d (${perDay(lunaDeimos)}/IC-day); Luna -> Titan pays +${margin(lunaTitan)} (+${formatWholeCredits(lunaTitan.mixBonusMinor)} over the better good alone); Titan -> Deimos nets +${margin(titanDeimos)} in ${days(titanDeimos)}d. ${relief}`,
    checkMarketCommand: "+market",
    planTopRunCommand,
    checkDepthBoardsCommand: "+market/depth tacsim:instrument_boards",
  };
}

export interface PortBunkeringAtlasRow {
  portId: string;
  label: string;
  propellantAskMinor: number | null;
  provisionsAskMinor: number | null;
  emergencyOrg: string | null;
  emergencyRatioPermille: number;
  emergencyGoodsSummary: string;
  scarcityKPermille: number;
  scarcityCapPermille: number;
  impoundReleaseFeeMinor: number;
  isCurrentPort: boolean;
}

export interface FivePortPriceAtlasPlan {
  localPortId: string;
  cheapestPropellantPortId: string;
  cheapestPropellantAskMinor: number;
  costliestProvisionsPortId: string;
  costliestProvisionsAskMinor: number;
  locker120dFillSavingsVsTitanMinor: number;
  tank40tBunkerSavingsAtTitanMinor: number;
  uniformImpoundReleaseFeeMinor: number;
  ports: PortBunkeringAtlasRow[];
  status: "titan_provisions_premium" | "cheap_bunker_port" | "inner_standard_port";
  statusLabel: string;
  advisoryNote: string;
  checkMarketVendorsCommand: string;
  checkPropellantDepthCommand: string;
  checkProvisionsDepthCommand: string;
}

/** A port's name with the world that it is at, where the name does not say it. */
const portWithBody = (portId: PortId): string => {
  const { name, body } = PORTS[portId];
  const world = `${body.charAt(0).toUpperCase()}${body.slice(1)}`;
  return name.startsWith(world) ? name : `${name} (${world})`;
};

export function buildFivePortPriceAtlas(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): FivePortPriceAtlasPlan {
  const localPortId = normalizeCorridorHubId(trade?.venueId || trade?.portName || "ceres") || "ceres";
  const releaseFeeMinor = PORT_RELEASE_FEE_MINOR;
  const ports: PortBunkeringAtlasRow[] = MARKET_PORT_IDS.map((portId) => {
    const { asks, premium, emergency, release_fee_minor } = PORTS[portId];
    const intake = postedBid(portId, "propellant");
    return {
      portId,
      label: portWithBody(portId),
      propellantAskMinor: asks.propellant ?? null,
      provisionsAskMinor: asks.provisions ?? null,
      emergencyOrg: emergency?.org ?? null,
      emergencyRatioPermille: emergency?.ratio_permille ?? 0,
      emergencyGoodsSummary: emergency
        ? `${emergency.goods.join(", ")}${emergency.goods.length === 1 ? " ONLY" : ""} (${emergency.intake}u)`
        : intake
          ? `none (propellant intake bid ${formatWholeCredits(intake.price_minor)} only)`
          : "none",
      scarcityKPermille: premium?.k_permille ?? 0,
      scarcityCapPermille: premium?.cap_permille ?? 0,
      impoundReleaseFeeMinor: release_fee_minor ?? 0,
      isCurrentPort: localPortId === portId,
    };
  });

  const fuel = (portId: PortId): number => PORTS[portId].asks.propellant ?? 0;
  const stores = (portId: PortId): number => PORTS[portId].asks.provisions ?? 0;
  const cheapestFuel = bestPostedAsk("propellant")!;
  const costliestStores = MARKET_PORT_IDS.reduce((a, b) => (stores(b) > stores(a) ? b : a));
  const lockerDays = lockerCrewDays("dray");
  const locker120dFillSavingsVsTitanMinor = lockerDays * (stores(costliestStores) - stores("luna"));
  const tank40tBunkerSavingsAtTitanMinor = 40 * (fuel("luna") - cheapestFuel.minor);
  const status: FivePortPriceAtlasPlan["status"] =
    localPortId === "titan"
      ? "titan_provisions_premium"
      : localPortId === "ceres"
        ? "cheap_bunker_port"
        : "inner_standard_port";

  return {
    localPortId,
    cheapestPropellantPortId: cheapestFuel.port,
    cheapestPropellantAskMinor: cheapestFuel.minor,
    costliestProvisionsPortId: costliestStores,
    costliestProvisionsAskMinor: stores(costliestStores),
    locker120dFillSavingsVsTitanMinor,
    tank40tBunkerSavingsAtTitanMinor,
    uniformImpoundReleaseFeeMinor: releaseFeeMinor,
    ports,
    status,
    statusLabel:
      localPortId === "titan"
        ? `Titan: ${formatWholeCredits(fuel("titan"))} Fuel (Cheapest) · ${formatWholeCredits(stores("titan"))} Stores (2x!)`
        : localPortId === "ceres"
          ? `Ceres: ${formatWholeCredits(fuel("ceres"))} Fuel (-${Math.round(100 - (fuel("ceres") * 100) / fuel("luna"))}% vs Mars/Luna) · ${formatWholeCredits(stores("ceres"))} Stores`
          : `Inner Port: ${formatWholeCredits(fuel("luna"))} Fuel · ${formatWholeCredits(stores("luna"))} Stores (Top Up Before Titan)`,
    advisoryNote: `Posted bunkering atlas: propellant is ${formatWholeCredits(fuel("titan"))}/t at Titan, ${formatWholeCredits(fuel("ceres"))}/t at Ceres, and ${formatWholeCredits(fuel("luna"))}/t at Stickney/Luna/Deimos (40t fill saves ${formatWholeCredits(tank40tBunkerSavingsAtTitanMinor)} at Titan or ${formatWholeCredits(40 * (fuel("luna") - fuel("ceres")))} at Ceres); Isidis has no fuel/stores asks. Provisions are ${formatWholeCredits(stores("luna"))}/d everywhere EXCEPT Titan at ${formatWholeCredits(stores("titan"))}/d (fill the ${lockerDays}d locker before departing Luna to save ${formatWholeCredits(locker120dFillSavingsVsTitanMinor)}). Scarcity premium scales up to +${REACH_PREMIUM_CAP_PERMILLE / 10}% (k=${REACH_PREMIUM_K_PERMILLE}‰); emergency buyback pays ${EMERGENCY_REACH_RATIO_PERMILLE / 1000}x (Titan: provisions only); impound release is ${formatWholeCredits(releaseFeeMinor)} everywhere.`,
    checkMarketVendorsCommand: "+market/vendors",
    checkPropellantDepthCommand: "+market/depth tacsim:propellant",
    checkProvisionsDepthCommand: "+market/depth tacsim:provisions",
  };
}

// ── Wave QL: Slack Line Persistent Crew Directory ──

export interface SlackLineCrewOfferRow {
  npcId: string;
  name: string;
  loungeRoom: string;
  missionScope: "subordinate_operator" | "detachment_commander";
  duties: string[];
  canMine: boolean;
  canRecover: boolean;
  canEscortCombat: boolean;
  upfrontWageMinor: number;
  roleSummary: string;
}

export interface SlackLineCrewDirectoryPlan {
  localPortId: string;
  atCeresSlackLinePort: boolean;
  crewCount: number;
  miningCapableCount: number;
  commanderCapableCount: number;
  combatEscortCount: number;
  crew: SlackLineCrewOfferRow[];
  status: "at_slack_line_port" | "remote_hiring_advisory";
  statusLabel: string;
  advisoryNote: string;
  checkSortieCrewCommand: string;
  checkTvCommand: string;
}

export function buildSlackLineCrewDirectory(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SlackLineCrewDirectoryPlan {
  const localPortId = normalizeCorridorHubId(trade?.venueId || trade?.portName || "ceres") || "ceres";
  const atCeres = localPortId === "ceres";

  const crew: SlackLineCrewOfferRow[] = CREW.map((person) => {
    const canMine = person.duties.includes("mining");
    return {
      npcId: `npc.${person.id}`,
      name: person.name,
      loungeRoom: person.room.replace("room.", ""),
      missionScope: person.scope as SlackLineCrewOfferRow["missionScope"],
      duties: person.duties,
      canMine,
      canRecover: person.duties.includes("recovery"),
      canEscortCombat: person.duties.includes("combat"),
      upfrontWageMinor: 0,
      roleSummary: !canMine
        ? "Armed escort gunner (combat ONLY — no mining); holds fire until ordered, replies WILCO/NEGATIVE."
        : person.scope === "detachment_commander"
          ? "Detachment commander for multi-rig mining & recovery operations; coordinates unit permissions."
          : "Subordinate rig operator for mining & recovery sorties (Prospector / Tender / Wrecker).",
    };
  });

  return {
    localPortId,
    atCeresSlackLinePort: atCeres,
    crewCount: crew.length,
    miningCapableCount: crew.filter((c) => c.canMine).length,
    commanderCapableCount: crew.filter((c) => c.missionScope === "detachment_commander").length,
    combatEscortCount: crew.filter((c) => c.canEscortCombat).length,
    crew,
    status: atCeres ? "at_slack_line_port" : "remote_hiring_advisory",
    statusLabel: atCeres
      ? "At Ceres · 3 Slack Line Crew (0cr Upfront)"
      : "Ceres Slack Line · 2 Mining/Rec + 1 Combat Escort",
    advisoryNote: atCeres
      ? "Walk to the Slack Line (c10) and run +sortie/crew to hire persistent crew at 0cr upfront wage: Ilya Mendes (mining/recovery operator), Sana Okonkwo (mining/recovery detachment commander), and Rook Adeyemi (combat escort gunner ONLY — refuses mining). Board hired crew with +sortie/board before launch."
      : "Three persistent crew await at Ceres Freeport Slack Line (c10, 0cr upfront wage): Ilya Mendes (mining/recovery operator), Sana Okonkwo (mining/recovery detachment commander), and Rook Adeyemi (combat escort gunner for tv_escort). Persistent contracts survive reboots.",
    checkSortieCrewCommand: "+sortie/crew",
    checkTvCommand: "+tv",
  };
}

// ── Wave QO: Space Combat Mount & Point-Defense Screen Calculator ──

export interface SpaceCombatFitScreenRow {
  fitId: string;
  label: string;
  decoys: number;
  torpedoMag: number;
  spinalMag: number;
  spinalMuzzleKms: number;
  rotaryCount: number;
  rotaryTotalMag: number;
  defaultDefenseLasers: number;
  stopsLoneTorpedoSalvoDefault: boolean;
  screenVerdict: string;
}

export interface SpaceCombatMountAndScreenPlan {
  activeHullClass: string;
  torpedoSalvoSize: number;
  torpedoWarheadDamage: number;
  torpedoIntegrity: number;
  torpedoReloadMs: number;
  laserDefenseRangeKm: number;
  laserDefenseCycleMs: number;
  laserFalloffHalfKm: number;
  rotaryEnvelopeMeters: number;
  rotaryBurstDamage: number;
  spinalDamage: number;
  spinalStandardMuzzleKms: number;
  spinalRaiderMuzzleKms: number;
  fits: SpaceCombatFitScreenRow[];
  status: "hauler_screen_leaks" | "warship_screen_sealed";
  statusLabel: string;
  advisoryNote: string;
  checkShipCommand: string;
  quotePdBoxCommand: string;
  quoteTorpedoCommand: string;
}

export function buildSpaceCombatMountAndScreenPlanner(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SpaceCombatMountAndScreenPlan {
  const activeHullClass = shipUnitKey(trade) || "dray";
  const isWarship = activeHullClass === "corvette" || activeHullClass === "halcyon";

  const { tubes, laser, laser_short, rotary, spinal, spinal_slow } = SPACE_MOUNTS;
  const muzzle = (mps: number): string => `${mps / 1000} km/s`;
  const fits: SpaceCombatFitScreenRow[] = (
    [
      ["dray", "Dray Bulk Hauler", false, `Leaks 1 of 2 torpedoes unless at least 1 laser flips to defense (${DEFENSE_LASER}).`],
      ["dray_p", "Dray-P Prospector", false, "Same hauler screen as Dray — flip 1 laser to defense when under torpedo fire."],
      ["corvette", "Customs Corvette", true, `Warship screen (1 defense laser + 2 rotaries stops lone salvo); ${laser_short.base_damage}-dmg short laser + ${muzzle(spinal.muzzle_mps)} spinal.`],
      ["corvette_interdictor", "Interdictor Picket", true, `Warship screen (1 defense laser + 2 rotaries); dual ${laser.max_range_m / 1000}km turret lasers + ${muzzle(spinal.muzzle_mps)} spinal.`],
      ["raider_heavy", "Belt Raider", true, `Warship screen, but slow ${muzzle(spinal_slow.muzzle_mps)} spinal gives a longer burn-dodge window.`],
      ["halcyon", "Halcyon Cruiser", true, `${SPACE_FITS.halcyon.pd_mounts} rotaries alone stop a lone salvo while both lasers stay in offense; ${SPACE_FITS.halcyon.torpedoes} torps / ${SPACE_FITS.halcyon.spinal_rounds} spinal.`],
    ] as const
  ).map(([fitId, label, stopsLoneTorpedoSalvoDefault, screenVerdict]) => {
    const fit = SPACE_FITS[fitId];
    return {
      fitId,
      label,
      decoys: fit.decoys,
      torpedoMag: fit.torpedoes,
      spinalMag: fit.spinal_rounds,
      spinalMuzzleKms: fit.spinal_mps / 1000,
      rotaryCount: fit.pd_mounts,
      rotaryTotalMag: fit.pd_rounds,
      defaultDefenseLasers: fit.defending_lasers,
      stopsLoneTorpedoSalvoDefault,
      screenVerdict,
    };
  });

  return {
    activeHullClass,
    torpedoSalvoSize: tubes.salvo,
    torpedoWarheadDamage: tubes.warhead_damage,
    torpedoIntegrity: 100,
    torpedoReloadMs: tubes.reload_ms,
    laserDefenseRangeKm: laser.defence_range_m / 1000,
    laserDefenseCycleMs: laser.modes.defence.cycle_ms,
    laserFalloffHalfKm: laser.falloff_half_m / 1000,
    rotaryEnvelopeMeters: rotary.envelope_m,
    rotaryBurstDamage: rotary.damage_per_burst,
    spinalDamage: spinal.round_damage,
    spinalStandardMuzzleKms: spinal.muzzle_mps / 1000,
    spinalRaiderMuzzleKms: spinal_slow.muzzle_mps / 1000,
    fits,
    status: isWarship ? "warship_screen_sealed" : "hauler_screen_leaks",
    statusLabel: isWarship
      ? "Warship Screen Sealed · Stops Lone 2-Torp Salvo"
      : "Hauler Screen Leaks 1/2 Torps · Flip 1 Laser to Defense",
    advisoryNote: isWarship
      ? `Warship PD screen (1 defense laser, ${DEFENSE_LASER}, + 2 rotaries, or Halcyon's ${SPACE_FITS.halcyon.pd_mounts} rotaries) stops a lone ${tubes.salvo}-torpedo salvo (${tubes.warhead_damage} dmg each). Spinal rounds (${spinal.round_damage} dmg, ${muzzle(spinal.muzzle_mps)} standard vs ${muzzle(spinal_slow.muzzle_mps)} raider) bypass PD & lasers completely — dodge with lateral dV burns!`
      : `Hauler defense warning: Dray/Dray-P start with both lasers in offense — ${SPACE_FITS.dray.pd_mounts} rotaries alone (${rotary.envelope_m / 1000}km envelope, ${rotary.damage_per_burst} dmg/${rotary.cycle_ms / 1000}s) stop only 1 of ${tubes.salvo} torpedoes in a salvo (${tubes.warhead_damage} dmg each). Flip 1 laser to defense (${DEFENSE_LASER}) to seal your screen! Spinal slugs (${spinal.round_damage} dmg) bypass PD — dodge by burning.`,
    checkShipCommand: "+ship",
    quotePdBoxCommand: "+works/quote pd_box",
    quoteTorpedoCommand: "+works/quote torpedo",
  };
}

// ── Wave QS: Six-Port Institutional Liquidity & Buyer Solvency Atlas + Six-Port Signatory & Desk NPC Directory ──

export interface PortLiquidityAtlasRow {
  portId: string;
  label: string;
  orgCount: number;
  totalCapitalMajor: number;
  leadBuyerOrgId: string;
  leadBuyerCapitalMajor: number;
  liquidityWarning: string | null;
  isCurrentPort: boolean;
}

export interface PortOrgLiquidityPlan {
  localPortId: string;
  totalOrgCount: number;
  totalSystemCapitalMajor: number;
  ceresLiquiditySharePct: number;
  deepestSingleBuyerOrgId: string;
  deepestSingleBuyerCapitalMajor: number;
  ports: PortLiquidityAtlasRow[];
  status: "shallow_buyer_warning" | "deep_liquidity_port";
  statusLabel: string;
  advisoryNote: string;
  checkMarketCommand: string;
  checkVendorsCommand: string;
  checkChartCommand: string;
}

export function buildPortOrgLiquidityAtlas(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): PortOrgLiquidityPlan {
  const localPortId = normalizeCorridorHubId(trade?.venueId || trade?.portName || "ceres") || "ceres";

  const capital = (portId: PortId, org: string): string =>
    `${(PORTS[portId].orgs.find((row) => row.id === org)?.capital_major ?? 0) / 1000}k`;
  const warnings: Partial<Record<PortId, string>> = {
    luna: `Crisium Instruments holds ${capital("luna", "crisium_instruments")} cash — check funding before selling bulk strategic_ore.`,
    stickney: `Stickney Yards starts at ${capital("stickney", "stickney_yards")} and Republic Customs at ${capital("stickney", "republic_customs")} — split large hardware/propellant sales.`,
    isidis: `Isidis Tank Farm holds ${capital("isidis", "isidis_tank_farm")} for propellant bids only (no retail market).`,
  };
  const ports: PortLiquidityAtlasRow[] = MARKET_PORT_IDS.map((portId) => {
    const { orgs, bids } = PORTS[portId];
    const buyers = orgs.filter((org) => bids.some((bid) => bid.org === org.id));
    const lead = buyers.reduce((a, b) => (b.capital_major > a.capital_major ? b : a));
    return {
      portId,
      label: portWithBody(portId),
      orgCount: orgs.length,
      totalCapitalMajor: orgs.reduce((sum, org) => sum + org.capital_major, 0),
      leadBuyerOrgId: lead.id,
      leadBuyerCapitalMajor: lead.capital_major,
      liquidityWarning: warnings[portId] ?? null,
      isCurrentPort: localPortId === portId,
    };
  }).sort((a, b) => b.totalCapitalMajor - a.totalCapitalMajor);

  const totalOrgCount = ports.reduce((s, p) => s + p.orgCount, 0);
  const totalSystemCapitalMajor = ports.reduce((s, p) => s + p.totalCapitalMajor, 0);
  const sharePct = (row: PortLiquidityAtlasRow): number => Math.round((row.totalCapitalMajor * 100) / totalSystemCapitalMajor);
  const millions = (major: number): string => `${(major / 1_000_000).toFixed(2)}M`;
  const [first, second] = ports as [PortLiquidityAtlasRow, PortLiquidityAtlasRow];
  const deepest = ports.reduce((a, b) => (b.leadBuyerCapitalMajor > a.leadBuyerCapitalMajor ? b : a));
  const isShallow = localPortId === "stickney" || localPortId === "isidis";

  return {
    localPortId,
    totalOrgCount,
    totalSystemCapitalMajor,
    ceresLiquiditySharePct: sharePct(ports.find((p) => p.portId === "ceres")!),
    deepestSingleBuyerOrgId: deepest.leadBuyerOrgId,
    deepestSingleBuyerCapitalMajor: deepest.leadBuyerCapitalMajor,
    ports,
    status: isShallow ? "shallow_buyer_warning" : "deep_liquidity_port",
    statusLabel: isShallow
      ? "Shallow Port Cash · Split Large Sales"
      : `${totalOrgCount} Orgs · ${millions(totalSystemCapitalMajor)} System Liquidity (${first.label} ${sharePct(first)}% / ${second.label} ${sharePct(second)}%)`,
    advisoryNote: isShallow
      ? `Liquidity caution at Stickney/Isidis: Kasei holds ${capital("stickney", "kasei")} for metals/volatiles. ${warnings.stickney} Split large buyback sales or sell heavy parts at Ceres.`
      : `${totalOrgCount} chartered orgs hold ${millions(totalSystemCapitalMajor)} cr starting market liquidity: ${ports.map((p) => `${p.label} ${millions(p.totalCapitalMajor)} (${p.leadBuyerOrgId} ${millions(p.leadBuyerCapitalMajor)})`).join(", ")}.`,
    checkMarketCommand: "+market",
    checkVendorsCommand: "+market/vendors",
    checkChartCommand: "+chart",
  };
}

export interface PortCastDeskRow {
  portId: string;
  label: string;
  npcCount: number;
  exchangeContacts: string;
  receivingContacts: string;
  supplyAndDockContacts: string;
  loungeAndRegistryContacts: string;
  isCurrentPort: boolean;
}

export interface SixPortCastDirectoryPlan {
  localPortId: string;
  totalNamedNpcs: number;
  currentPortEntry: PortCastDeskRow;
  ports: PortCastDeskRow[];
  status: "cast_directory_ready";
  statusLabel: string;
  advisoryNote: string;
  checkVendorsCommand: string;
  checkQuestCommand: string;
  checkPassageCommand: string;
}

export function buildSixPortCastDirectory(
  trade: TradeAnalyzerSnapshotLike | null | undefined,
): SixPortCastDirectoryPlan {
  const localPortId = normalizeCorridorHubId(trade?.venueId || trade?.portName || "ceres") || "ceres";

  const ports: PortCastDeskRow[] = [
    {
      portId: "ceres",
      label: "Ceres Freeport",
      npcCount: 13,
      exchangeContacts: "Rosalind Qureshi-Mbeki (Occator), Margit Søndergaard-Achebe (Exchange)",
      receivingContacts: "Nkem Halvorsen (Clearing), Corin Mbatha (Tycho)",
      supplyAndDockContacts: "Dov Akintola (Chandlery)",
      loungeAndRegistryContacts: "Ilse Oduya-Brandt & Matthias Kalu (Registry), Yusra \"Ma\" Petrossian (Slack Line)",
      isCurrentPort: localPortId === "ceres",
    },
    {
      portId: "stickney",
      label: "Stickney Yards (Phobos)",
      npcCount: 9,
      exchangeContacts: "Wren Castillo-Haugen (Service / Yards)",
      receivingContacts: "Jonas Achterberg-Nkemelu (Kasei Receiving)",
      supplyAndDockContacts: "Hanne Okonkwo-Steyn (Commissary), Pavla Adeyinka-Rusk (Harbormaster), Teodora Ilunga-Brandt (Customs)",
      loungeAndRegistryContacts: "Dmitri \"Mitya\" Abubakar-Lange (Shift Board)",
      isCurrentPort: localPortId === "stickney",
    },
    {
      portId: "luna",
      label: "Aitken Highport (Luna)",
      npcCount: 13,
      exchangeContacts: "Lorcan Mwangi-Eriksen (Cabeus), Anneliese Okafor-Thistlewood (Crisium)",
      receivingContacts: "Thandiwe Albrecht-Sato (Habitat Receiving), Mireille Devereux-Anand (Clearing)",
      supplyAndDockContacts: "Imogen Batista-Okeke (Chandlery), Aurelio Kowalczyk-Amadi (Dockmaster)",
      loungeAndRegistryContacts: "Maren Ferro-Wainwright & Kwabena Holt-Iversen (Registry), Ngozi Rasmussen-Oto (Cold Trap)",
      isCurrentPort: localPortId === "luna",
    },
    {
      portId: "deimos",
      label: "Voltaire Anchorage (Deimos)",
      npcCount: 9,
      exchangeContacts: "Emeka Strand-Villanueva (Syrtis Bonded Exchange)",
      receivingContacts: "Caspian Abiodun-Fleck (Strategic Reserve Receiving)",
      supplyAndDockContacts: "Aurek Szabo-Mensah (Harbormaster), Femi Rautio-Grant (Customs)",
      loungeAndRegistryContacts: "Marisol Kettunen-Ade & Wilhelmina Tsai-Barros (Long Straw Lounge)",
      isCurrentPort: localPortId === "deimos",
    },
    {
      portId: "titan",
      label: "Ligeia Terminal (Titan)",
      npcCount: 8,
      exchangeContacts: "Ysolde Marangoni-Teague (Titan Concession Exchange)",
      receivingContacts: "Saoirse Tupou-Lindahl (Selk Townships Receiving)",
      supplyAndDockContacts: "Barnabas Oyelowo-Krauss (Commissary), Kenji Abara-Vos (Dockmaster)",
      loungeAndRegistryContacts: "Noor Adichie-Brun (Arrivals), Ottoline Quayle-Ibekwe (Ninety-Four Lounge)",
      isCurrentPort: localPortId === "titan",
    },
    {
      portId: "isidis",
      label: "Isidis Concession (Mars)",
      npcCount: 2,
      exchangeContacts: "Beatrix Oyelaran (Concession Factor)",
      receivingContacts: "Ilse Achterberg-Mensah (Occator Tank Farm)",
      supplyAndDockContacts: "Factor landing field only (no commissary)",
      loungeAndRegistryContacts: "Concession outpost (2 resident officials)",
      isCurrentPort: localPortId === "isidis",
    },
  ];

  const totalNamedNpcs = ports.reduce((s, p) => s + p.npcCount, 0); // 54
  const currentPortEntry = ports.find((p) => p.isCurrentPort) ?? ports[0]!;

  return {
    localPortId,
    totalNamedNpcs,
    currentPortEntry,
    ports,
    status: "cast_directory_ready",
    statusLabel: `${currentPortEntry.label} (${currentPortEntry.npcCount} NPCs) · ${totalNamedNpcs} System-Wide`,
    advisoryNote: `${currentPortEntry.label} key desks (${currentPortEntry.npcCount} of ${totalNamedNpcs} named port staff): Exchange — ${currentPortEntry.exchangeContacts}; Receiving — ${currentPortEntry.receivingContacts}; Supply/Dock — ${currentPortEntry.supplyAndDockContacts}; Lounge/Registry — ${currentPortEntry.loungeAndRegistryContacts}.`,
    checkVendorsCommand: "+market/vendors",
    checkQuestCommand: "+quest",
    checkPassageCommand: "+passage",
  };
}

// ── Wave QU: Outer Solar System Bodies & Frontier Belt Gravity Atlas ──

export interface OuterSystemBodyRow {
  readonly id: string;
  readonly label: string;
  readonly outerKind: "asteroid_cluster" | "moon" | "planet";
  readonly parentBody: string;
  readonly surfaceMg: number;
  readonly radiusKm: number;
  readonly orbitAu: number;
  readonly periodDays: number;
  readonly zone: string;
  readonly oreFamilies: string;
  readonly drayLandable: boolean;
  readonly corvetteLandable: boolean;
}

export interface OuterSystemBodiesAtlasPlan {
  readonly hullClass: string;
  readonly totalBodyCount: number;
  readonly clusterCount: number;
  readonly outerMoonCount: number;
  readonly iceGiantCount: number;
  readonly drayLandableCount: number;
  readonly corvetteLandableCount: number;
  readonly currentHullLandableCount: number;
  readonly bodies: readonly OuterSystemBodyRow[];
  readonly status: "outer_moons_landable" | "clusters_only_ceiling";
  readonly statusLabel: string;
  readonly advisoryNote: string;
  readonly checkChartCommand: string;
  readonly checkShipCommand: string;
  readonly checkSurveyCommand: string;
}

export function buildOuterSystemBodiesAtlas(
  trade?: TradeAnalyzerSnapshotLike | null,
): OuterSystemBodiesAtlasPlan {
  const hullClass = shipUnitKey(trade) || "dray";
  const isCorvette = hullClass.includes("corvette") || hullClass.includes("raider");

  const bodies: readonly OuterSystemBodyRow[] = (
    [
      ["ceres_halo", "Ceres Halo"],
      ["kirkwood_gap_3_1", "Kirkwood Gap 3:1"],
      ["pallas_inclined_belt", "Pallas Inclined Belt"],
      ["saturn_b_ring_edge", "Saturn B-Ring Edge"],
      ["triton", "Triton (Neptune)"],
      ["callisto", "Callisto (Jupiter)"],
      ["europa", "Europa (Jupiter)"],
      ["ganymede", "Ganymede (Jupiter)"],
      ["io", "Io (Jupiter)"],
      ["uranus", "Uranus"],
      ["neptune", "Neptune"],
    ] as const
  ).map(([id, label]) => {
    const body = BODIES[id];
    const surfaceMg = body.surface_mg ?? 0;
    const lands = (hull: UnitId): boolean =>
      UNITS[hull].landing_accel_mg * MAX_DEPART_THROTTLE_PERMILLE >= surfaceMg * LANDING_TWR_MIN_PERMILLE;
    return {
      id,
      label,
      outerKind: body.outer_kind as OuterSystemBodyRow["outerKind"],
      parentBody: body.parent ?? "sun",
      surfaceMg,
      radiusKm: body.radius_km ?? 0,
      orbitAu: Math.round(body.orbit_au * 10_000) / 10_000,
      periodDays: body.period_days,
      zone: body.zone ?? "outer",
      oreFamilies: body.ore_goods?.join(", ") ?? "none",
      drayLandable: lands("dray"),
      corvetteLandable: lands("corvette"),
    };
  });
  const mg = (id: BodyId): string => `${(BODIES[id].surface_mg ?? 0).toLocaleString("en-US")} mg`;
  const corvetteMg = UNITS.corvette.landing_accel_mg;
  const drayMg = UNITS.dray.landing_accel_mg;

  const clusterCount = bodies.filter((b) => b.outerKind === "asteroid_cluster").length;
  const outerMoonCount = bodies.filter((b) => b.outerKind === "moon").length;
  const iceGiantCount = bodies.filter((b) => b.outerKind === "planet").length;
  const drayLandableCount = bodies.filter((b) => b.drayLandable).length;
  const corvetteLandableCount = bodies.filter((b) => b.corvetteLandable).length;
  const currentHullLandableCount = isCorvette ? corvetteLandableCount : drayLandableCount;

  return {
    hullClass,
    totalBodyCount: bodies.length,
    clusterCount,
    outerMoonCount,
    iceGiantCount,
    drayLandableCount,
    corvetteLandableCount,
    currentHullLandableCount,
    bodies,
    status: isCorvette ? "outer_moons_landable" : "clusters_only_ceiling",
    statusLabel: isCorvette
      ? `Corvette ${corvetteMg} mg · ${corvetteLandableCount}/${bodies.length} Outer Bodies Landable`
      : `Hauler ${drayMg} mg Ceiling · ${drayLandableCount}/${bodies.length} Landable (Micro-g Clusters Only)`,
    advisoryNote: isCorvette
      ? `Corvette ${corvetteMg} mg landing thrust clears all ${clusterCount} belt/ring clusters (${mg("ceres_halo")}) plus all ${outerMoonCount} outer moons: Triton (${mg("triton")}), Callisto (${mg("callisto")}), Europa (${mg("europa")}), Ganymede (${mg("ganymede")}), and Io (${mg("io")}). Only Uranus (${mg("uranus")}) and Neptune (${mg("neptune")}) remain orbital-only.`
      : `Dray/Halcyon ${drayMg} mg ceiling lands on all ${clusterCount} micro-g clusters (${mg("ceres_halo")}): ${bodies.filter((b) => b.outerKind === "asteroid_cluster").map((b) => `${b.label} (${b.zone}: ${b.oreFamilies})`).join(", ")}. Outer moons (${mg("triton")} and up) require Corvette ${corvetteMg} mg thrusters.`,
    checkChartCommand: "+chart",
    checkShipCommand: "+ship",
    checkSurveyCommand: "+survey",
  };
}

// ── Wave QV: Ship Interior Compartments & Stowage Layout Atlas ──

export interface ShipInteriorLayoutRow {
  readonly hullId: string;
  readonly label: string;
  readonly dryMassT: number;
  readonly berths: number;
  readonly walkableRoomCount: number;
  readonly hasVehicleBay: boolean;
  readonly hasRelayRoom: boolean;
  readonly cargoMassT: number;
  readonly cargoVolumeM3: number;
  readonly propellantMassT: number;
  readonly provisionsCrewDays: number;
  readonly layoutNote: string;
}

export interface ShipInteriorAndStowagePlan {
  readonly activeHullClass: string;
  readonly spacecraftCount: number;
  readonly drayToDrayPCargoTradeoffT: number;
  readonly drayToDrayPCargoTradeoffM3: number;
  readonly halcyonCrewDays: number;
  readonly halcyonBerths: number;
  readonly activeEntry: ShipInteriorLayoutRow;
  readonly hulls: readonly ShipInteriorLayoutRow[];
  readonly status: "bay_equipped_hull" | "bulk_only_hull";
  readonly statusLabel: string;
  readonly advisoryNote: string;
  readonly checkShipCommand: string;
  readonly checkBayCommand: string;
  readonly checkPassageCommand: string;
}

export function buildShipInteriorAndStowageAtlas(
  trade?: TradeAnalyzerSnapshotLike | null,
): ShipInteriorAndStowagePlan {
  const activeHullClass = shipUnitKey(trade) || "dray";

  const hulls: readonly ShipInteriorLayoutRow[] = (
    [
      ["dray", "Dray Bulk Hauler", "Airlock, passage, bridge, crew, hold and engineering, and the stowage."],
      ["dray_p", "Dray-P Prospecting Hauler", "Adds a vehicle bay for two rigs, for a smaller hold."],
      ["corvette", "Corvette Patrol Cutter", `Lands on ${UNITS.corvette.landing_accel_mg} mg of thrust.`],
      ["halcyon", "Halcyon Relief Cruiser", "Has a relay room and a vehicle bay."],
      ["raider_heavy", "Belt Raider (Corvette Hull)", "A raider in a corvette's hull, with no vehicle bay."],
      ["tycho_lifter", "Tycho Heavy Lifter", `Heavy recovery lifter with a ${LIFTER_BAY} crawler bay.`],
    ] as const
  ).map(([hullId, label, words]) => {
    const unit = UNITS[hullId];
    const row = {
      hullId,
      label,
      dryMassT: tonnes(unit.dry_mass_kg),
      berths: unit.berths,
      walkableRoomCount: unit.walkable_rooms,
      hasVehicleBay: unit.bay !== null,
      hasRelayRoom: hullId === "halcyon",
      cargoMassT: tonnes(unit.cargo_kg),
      cargoVolumeM3: unit.cargo_l / 1000,
      propellantMassT: tonnes(unit.propellant_kg),
      provisionsCrewDays: lockerCrewDays(hullId),
    };
    const figures = `${row.walkableRoomCount} walkable rooms, ${row.berths} berths, ${row.cargoMassT} t / ${row.cargoVolumeM3} m3 hold, ${row.propellantMassT.toLocaleString("en-US")} t tank, ${row.provisionsCrewDays.toLocaleString("en-US")} crew-days of stores`;
    return { ...row, layoutNote: `${words} ${figures}.` };
  });

  const activeEntry =
    hulls.find((h) => activeHullClass === h.hullId) ??
    hulls.find((h) => activeHullClass.includes(h.hullId)) ??
    hulls[0]!;

  return {
    activeHullClass,
    spacecraftCount: hulls.length,
    drayToDrayPCargoTradeoffT: tonnes(UNITS.dray.cargo_kg - UNITS.dray_p.cargo_kg),
    drayToDrayPCargoTradeoffM3: (UNITS.dray.cargo_l - UNITS.dray_p.cargo_l) / 1000,
    halcyonCrewDays: lockerCrewDays("halcyon"),
    halcyonBerths: UNITS.halcyon.berths,
    activeEntry,
    hulls,
    status: activeEntry.hasVehicleBay ? "bay_equipped_hull" : "bulk_only_hull",
    statusLabel: `${activeEntry.label} · ${activeEntry.cargoMassT}t / ${activeEntry.cargoVolumeM3}m3 · ${activeEntry.berths} Berths`,
    advisoryNote: `${activeEntry.label}: ${activeEntry.layoutNote} A Dray-P trades ${tonnes(UNITS.dray.cargo_kg - UNITS.dray_p.cargo_kg)} t / ${(UNITS.dray.cargo_l - UNITS.dray_p.cargo_l) / 1000} m3 of hold for its bay.`,
    checkShipCommand: "+ship",
    checkBayCommand: "+bay ship",
    checkPassageCommand: "+passage",
  };
}

// ── Wave QW: Bay Workshop Labor Tariff Schedule ──

export interface WorkshopLaborOperationRow {
  readonly id: string;
  readonly label: string;
  readonly baseCostMinor: number;
  readonly baseCostCr: number;
  readonly durationIcSeconds: number;
  readonly durationIcHours: number;
  readonly note: string;
}

export interface WorkshopLaborTariffPlan {
  readonly localPortId: string;
  readonly localMultiplierPermille: number;
  readonly baseHourlyRateCr: number;
  readonly minMultiplierPermille: number;
  readonly maxMultiplierPermille: number;
  readonly bayRefitFeeCeilingCr: number;
  readonly localRefitCostCr: number;
  readonly operations: readonly WorkshopLaborOperationRow[];
  readonly status: "base_rate_workshop" | "premium_rate_workshop" | "no_workshop";
  readonly statusLabel: string;
  readonly advisoryNote: string;
  readonly checkBayCommand: string;
  readonly quoteBayCommand: string;
  readonly checkMarketCommand: string;
}

export function buildWorkshopLaborTariffSchedule(
  trade?: TradeAnalyzerSnapshotLike | null,
): WorkshopLaborTariffPlan {
  const localPortId = normalizeCorridorHubId(trade?.venueId || trade?.portName);
  const localMultiplierPermille = workshopMultiplierAt(localPortId);
  const hasWorkshop = localMultiplierPermille > 0;
  const refitCr = WORKSHOP_TARIFF_REPLACE_COMP_MINOR / 100;
  const localRefitCostCr = Math.round((refitCr * localMultiplierPermille) / 1000);

  const operation = (id: string, label: string, baseCostMinor: number, secs: number, note: string): WorkshopLaborOperationRow => ({
    id,
    label,
    baseCostMinor,
    baseCostCr: baseCostMinor / 100,
    durationIcSeconds: secs,
    durationIcHours: secs / 3600,
    note,
  });
  const operations: readonly WorkshopLaborOperationRow[] = [
    operation("structural_point", "Structural Repair (per pt)", WORKSHOP_TARIFF_STRUCTURAL_PT_MINOR, WORKSHOP_TARIFF_STRUCTURAL_PT_IC_SECS, `${3600 / WORKSHOP_TARIFF_STRUCTURAL_PT_IC_SECS} structural points per IC hour, plus the metal of the design.`),
    operation("component_repair", "Component Repair", WORKSHOP_TARIFF_REPAIR_COMP_MINOR, WORKSHOP_TARIFF_REPAIR_COMP_IC_SECS, `${tariffHours(WORKSHOP_TARIFF_REPAIR_COMP_IC_SECS)} of bay labor.`),
    operation("component_replace", "Component Replace / Bay Refit", WORKSHOP_TARIFF_REPLACE_COMP_MINOR, WORKSHOP_TARIFF_REPLACE_COMP_IC_SECS, `${tariffHours(WORKSHOP_TARIFF_REPLACE_COMP_IC_SECS)}; at the highest rate a port may ask it stays under ${formatWholeCredits(CONSTANTS.bay_max_fee_minor)}.`),
    operation("reconstruct_section", "Section Shell Rebuild", WORKSHOP_TARIFF_RECONSTRUCT_MINOR, WORKSHOP_TARIFF_RECONSTRUCT_IC_SECS, `${tariffHours(WORKSHOP_TARIFF_RECONSTRUCT_IC_SECS)} to rebuild a destroyed section shell before restoring points.`),
    operation("rearm_round", "Ammunition Load / Rearm", WORKSHOP_TARIFF_AMMO_ROUND_MINOR, WORKSHOP_TARIFF_REARM_IC_SECS, `For each round; a component takes ${tariffHours(WORKSHOP_TARIFF_REARM_IC_SECS)}.`),
  ];

  const isBaseRate = localMultiplierPermille <= 1000;
  return {
    localPortId,
    localMultiplierPermille,
    baseHourlyRateCr: TARIFF_HOUR_CR,
    minMultiplierPermille: WORKSHOP_TARIFF_MIN_MULT_PERMILLE,
    maxMultiplierPermille: WORKSHOP_TARIFF_MAX_MULT_PERMILLE,
    bayRefitFeeCeilingCr: CONSTANTS.bay_max_fee_minor / 100,
    localRefitCostCr,
    operations,
    status: !hasWorkshop ? "no_workshop" : isBaseRate ? "base_rate_workshop" : "premium_rate_workshop",
    statusLabel: !hasWorkshop
      ? localPortId ? "No Workshop Here" : NO_PORT_HERE
      : isBaseRate
        ? `Stickney ${rateAt("stickney")} Base Labor (${refitCr} cr Refit / ${WORKSHOP_TARIFF_RECONSTRUCT_MINOR / 100} cr Rebuild)`
        : `Port ${(localMultiplierPermille / 1000).toFixed(1)}x Labor (${localRefitCostCr} cr Refit vs ${(refitCr * workshopMultiplierAt("stickney")) / 1000} cr Stickney)`,
    advisoryNote: !hasWorkshop
      ? NO_WORKSHOP_HERE
      : `Workshop tariff basis is ${TARIFF_HOUR_CR} cr/IC-hr bay labor (${WORKSHOP_TARIFF_MIN_MULT_PERMILLE / 1000}x-${WORKSHOP_TARIFF_MAX_MULT_PERMILLE / 1000}x operator range, ${formatWholeCredits(CONSTANTS.bay_max_fee_minor)} refit fee cap): ${operations.map((op) => `${op.label} ${op.baseCostCr} cr`).join(", ")}. Stickney works at ${rateAt("stickney")} and Ceres at ${rateAt("ceres")}.`,
    checkBayCommand: "+bay ship",
    quoteBayCommand: "+bay/quote ship",
    checkMarketCommand: "+market",
  };
}

// ── Wave QX: Malapert Relay Trunk Network Coverage Atlas ──

export interface RelayTrunkNodeRow {
  readonly nodeId: string;
  readonly label: string;
  readonly coveredRoomCount: number;
  readonly trunkPairId: string | null;
  readonly capacityUnitsPerSec: number;
  readonly coverageNote: string;
}

export interface RelayTrunkCoveragePlan {
  readonly localPortId: string;
  readonly fixedTrunkPairCount: number;
  readonly fixedNodeCount: number;
  readonly totalCoveredRooms: number;
  readonly trunkUnitsPerIcSec: number;
  readonly trunkBytesPerIcSec: number;
  readonly blankWorkUnits: number;
  readonly privatePairWorkUnits: number;
  readonly isLocalPortCovered: boolean;
  readonly nodes: readonly RelayTrunkNodeRow[];
  readonly status: "covered_by_fixed_trunk" | "dark_port_private_relay_needed" | "no_port";
  readonly statusLabel: string;
  readonly advisoryNote: string;
  readonly checkRelayPairCommand: string;
  readonly checkRelayFleetCommand: string;
  readonly checkChartCommand: string;
}

export function buildRelayTrunkCoverageAtlas(
  trade?: TradeAnalyzerSnapshotLike | null,
): RelayTrunkCoveragePlan {
  const localPortId = normalizeCorridorHubId(trade?.venueId || trade?.portName);
  const isLocalPortCovered = portRef(localPortId)?.fixed_relay ?? false;

  const words: Readonly<Record<string, string>> = {
    phobos: "Covers both Stickney Yards and Voltaire Anchorage on Deimos, and the Phobos Exchange.",
    malapert: "Central lunar hub of the fixed trunks; covers Aitken Highport and Malapert Exchange.",
    ceres: "Covers the concourse and authority rooms of Ceres Freeport.",
    kirkwood: "Covers Kirkwood Depot counter and relay rooms for mid-belt transit messages.",
    mercury: "Covers Mercury Relay counter and relay rooms.",
  };
  const nodes: readonly RelayTrunkNodeRow[] = RELAY_NODES.map((node) => ({
    nodeId: node.id,
    label: node.trunks.length > 1 ? `${node.label} (Hub)` : node.label,
    coveredRoomCount: node.rooms,
    trunkPairId: node.trunks.length > 1 ? null : (node.trunks[0]?.id ?? null),
    capacityUnitsPerSec: node.trunks.reduce((sum, trunk) => sum + trunk.units_per_ic_sec, 0),
    coverageNote: words[node.id] ?? "",
  })).sort((a, b) => b.coveredRoomCount - a.coveredRoomCount);
  const totalCoveredRooms = nodes.reduce((s, n) => s + n.coveredRoomCount, 0);
  const bytesPerSec = TRUNK_UNITS_PER_SEC * RELAYS.bytes_per_unit;
  const speed = `${TRUNK_UNITS_PER_SEC} u/s = ${bytesPerSec.toLocaleString("en-US")} B/s`;
  const { relay_blank: blank, private_pair: pair } = RECIPES;
  return {
    localPortId,
    fixedTrunkPairCount: TRUNK_COUNT,
    fixedNodeCount: nodes.length,
    totalCoveredRooms,
    trunkUnitsPerIcSec: TRUNK_UNITS_PER_SEC,
    trunkBytesPerIcSec: bytesPerSec,
    blankWorkUnits: blank.work_units,
    privatePairWorkUnits: pair.work_units,
    isLocalPortCovered,
    nodes,
    status: isLocalPortCovered ? "covered_by_fixed_trunk" : localPortId ? "dark_port_private_relay_needed" : "no_port",
    statusLabel: isLocalPortCovered
      ? `Fixed Malapert Trunk Live · ${TRUNK_COUNT} Pairs / ${totalCoveredRooms} Rooms (${speed})`
      : !localPortId ? NO_PORT_HERE : "Dark Port (Zero Fixed Trunk) · Private Entangled Pair Required",
    advisoryNote: isLocalPortCovered
      ? `Malapert Exchange runs ${TRUNK_COUNT} hub-and-spoke trunk pairs from Luna (${TRUNKS.map((trunk) => trunk.id).join(", ")}) at ${speed} across ${totalCoveredRooms} rooms — note Phobos covers both Stickney and Deimos. Titan, Isidis and the mining sites are dark and need a private relay pair (${blank.work_units} WU blank + ${pair.work_units} WU pair).`
      : `Ligeia Terminal (Titan), Isidis Concession (Mars) and the mining sites have no fixed Malapert trunk coverage. Manufacture a private entangled pair at Luna (relay_blank ${blank.work_units} WU: ${BLANK_ALLOYS} alloys + ${BLANK_BOARDS} board; private_pair ${pair.work_units} WU: 1 blank + ${PAIR_BOARDS} boards) for instant outer-system links.`,
    checkRelayPairCommand: "+relaypair",
    checkRelayFleetCommand: "+relayfleet",
    checkChartCommand: "+chart",
  };
}

// ── Wave QZ: 6-DOF Space RCS & Ordnance Magazine Budget Atlas ──

export interface SpaceRcsFitRow {
  readonly fitId: string;
  readonly label: string;
  readonly decoys: number;
  readonly transMmpsPerFrame: number;
  readonly closureMmpsPerFrame: number;
  readonly attitudeMdegPerFrame: number;
  readonly rollMdegPerFrame: number;
  readonly kgPerPulseBatch: number;
  readonly torpedoMag: number;
  readonly spinalMag: number;
  readonly pdRoundsTotal: number;
  readonly fitNote: string;
}

export interface SpaceRcsAndMagazinePlan {
  readonly activeHullClass: string;
  readonly spaceFitCount: number;
  readonly mostAgileFitId: string;
  readonly halcyonSpinalMag: number;
  readonly halcyonTorpedoMag: number;
  readonly halcyonPdRoundsTotal: number;
  readonly drayPTransAdvantageMmps: number;
  readonly activeEntry: SpaceRcsFitRow;
  readonly fits: readonly SpaceRcsFitRow[];
  readonly status: "warship_ordnance_fit" | "hauler_defense_fit";
  readonly statusLabel: string;
  readonly advisoryNote: string;
  readonly checkShipCommand: string;
  readonly checkBayCommand: string;
  readonly checkMarketCommand: string;
}

export function buildSpaceRcsAndMagazineAtlas(
  trade?: TradeAnalyzerSnapshotLike | null,
): SpaceRcsAndMagazinePlan {
  const activeHullClass = shipUnitKey(trade) || "dray";

  const fits: readonly SpaceRcsFitRow[] = (
    [
      ["dray", "Dray Bulk Hauler"],
      ["dray_p", "Dray-P Prospector"],
      ["corvette", "Republic Customs Corvette"],
      ["corvette_interdictor", "Interdictor Picket"],
      ["raider_heavy", "Belt Raider"],
      ["halcyon", "Halcyon Cruiser"],
    ] as const
  ).map(([fitId, label]) => {
    const fit = SPACE_FITS[fitId];
    const guns = fit.spinal_rounds > 0 ? `, ${fit.torpedoes} torps, ${fit.spinal_rounds} spinal (${fit.spinal_mps / 1000} km/s)` : "";
    return {
      fitId,
      label,
      decoys: fit.decoys,
      transMmpsPerFrame: fit.trans_mmps,
      closureMmpsPerFrame: fit.closure_mmps,
      attitudeMdegPerFrame: fit.attitude_mdeg,
      rollMdegPerFrame: fit.roll_mdeg,
      kgPerPulseBatch: fit.kg_per_pulse,
      torpedoMag: fit.torpedoes,
      spinalMag: fit.spinal_rounds,
      pdRoundsTotal: fit.pd_rounds,
      fitNote: `${fit.trans_mmps} mm/s trans, ${fit.attitude_mdeg} mdeg/s att, ${fit.kg_per_pulse} kg/pulse; ${fit.decoys} decoys, ${fit.pd_rounds.toLocaleString("en-US")} PD rds${guns}.`,
    };
  });

  const activeEntry =
    fits.find((f) => activeHullClass === f.fitId) ??
    fits.find((f) => activeHullClass.includes(f.fitId)) ??
    fits[0]!;
  const isWarship = activeEntry.spinalMag > 0;
  const agile = fits.reduce((a, b) => (b.transMmpsPerFrame > a.transMmpsPerFrame ? b : a));

  return {
    activeHullClass,
    spaceFitCount: fits.length,
    mostAgileFitId: agile.fitId,
    halcyonSpinalMag: SPACE_FITS.halcyon.spinal_rounds,
    halcyonTorpedoMag: SPACE_FITS.halcyon.torpedoes,
    halcyonPdRoundsTotal: SPACE_FITS.halcyon.pd_rounds,
    drayPTransAdvantageMmps: SPACE_FITS.dray_p.trans_mmps - SPACE_FITS.dray.trans_mmps,
    activeEntry,
    fits,
    status: isWarship ? "warship_ordnance_fit" : "hauler_defense_fit",
    statusLabel: `${activeEntry.label} · ${activeEntry.transMmpsPerFrame} mm/s RCS · ${activeEntry.decoys} Decoys / ${activeEntry.pdRoundsTotal} PD`,
    advisoryNote: `${activeEntry.label}: ${activeEntry.fitNote} Fleet comparison: ${agile.label} leads agility (${agile.transMmpsPerFrame} mm/s trans, ${agile.attitudeMdegPerFrame} mdeg/s att).`,
    checkShipCommand: "+ship",
    checkBayCommand: "+bay ship",
    checkMarketCommand: "+market",
  };
}
