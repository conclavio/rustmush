// What the exchange and the history tab of the trade window show of `port.finance` (doc 53 unit
// CL.31), and the simulator's last matches from `port.trade` (CL.52), as
// `docs/interface/08-panel-feeds.md` describes them. The server decides what is true and what a player
// may do, and this file only puts it into the words of the window. A field that is not there reads as
// "unknown", never as zero or "no".

import { fmtDuration } from "../render";
import { gateButton, type FeedParams, type GateButton, type SectionView } from "../stores/portFeeds.svelte";
import { act, line, type BayGroup } from "./bayDesk";
import { icRate } from "./icRate.svelte";
import { formatMinorCredits, type MarketBulletinSnapshot } from "./trade";
import { asRow, cutLine, emptyLine, isCut, listOf, namedGate, numberIn, payOf, said, UNKNOWN, type Row } from "./worldFeeds";

/** What the desks of the trade window read of `port.trade`. The balance is in the header of every answer. */
export const TRADE_DESK = ["balance", "listings", "market_bulletins", "ship", "locker"] as const;

/** A good of the history tab. The server reads the code. */
export const ofGood = (good: string): FeedParams => ({ good });

/** An amount, `none` for null, and "unknown" for a field that is not there. */
function amountText(minor: unknown, none: string): string {
  if (minor === null) return none;
  return typeof minor === "number" ? formatMinorCredits(minor) : UNKNOWN;
}

// ---- Past prices --------------------------------------------------------------------------------

export interface PriceWeek {
  when: string;
  askText: string;
  bidText: string;
  /** In whole credits, or null when no price was posted or none is known. */
  askMajor: number | null;
  bidMajor: number | null;
}

/** The weeks of one good at the port, and what its houses post now. */
export interface PriceHistory {
  goodId: string;
  /** The market whose houses these are. */
  venueId: string;
  goodLabel: string;
  rowsNewestFirst: PriceWeek[];
  askSparkline: string;
  bidSparkline: string;
  /** What a house asks and bids now. Null while none has that side on the board, whatever the last week says. */
  latestAskMinor: number | null;
  latestBidMinor: number | null;
  latestAsk: string;
  latestBid: string;
  askRange: string;
  bidRange: string;
  askAvgMajor: number | null;
  bidAvgMajor: number | null;
  askVsAvgPct: number | null;
  bidVsAvgPct: number | null;
  signalKind: "buy" | "sell" | "fair" | "none";
  signalLabel: string | null;
}

const SPARK_BLOCKS = ["▁", "▂", "▃", "▄", "▅", "▆", "▇", "█"] as const;

export function buildSparkline(valuesOldestFirst: readonly (number | null)[]): string {
  const nums = valuesOldestFirst.filter((v): v is number => v !== null);
  if (nums.length === 0) return "—";
  const min = Math.min(...nums);
  const span = Math.max(...nums) - min;
  return valuesOldestFirst
    .map((v) => {
      if (v === null) return "·";
      if (span <= 0.0001) return SPARK_BLOCKS[4];
      return SPARK_BLOCKS[Math.max(0, Math.min(7, Math.round(((v - min) / span) * 7)))];
    })
    .join("");
}

/** The words of `+market/history` for a week. */
function weekWords(now: unknown, start: unknown, period: unknown): string {
  if (typeof now !== "number" || typeof start !== "number" || typeof period !== "number" || period <= 0) {
    return UNKNOWN;
  }
  const ago = Math.floor(now / period) - Math.floor(start / period);
  return ago <= 0 ? "this IC week" : ago === 1 ? "last IC week" : `${ago} IC weeks ago`;
}

/** One side of the series: its spark line, its band, its average, and how far today's price is from that. */
function sideOf(oldestFirst: readonly (number | null)[], latestMinor: number | null) {
  const known = oldestFirst.filter((v): v is number => v !== null);
  const avg = known.length > 0 ? known.reduce((sum, v) => sum + v, 0) / known.length : null;
  return {
    weeks: known.length,
    spark: buildSparkline(oldestFirst),
    range: known.length > 0 ? `${Math.min(...known).toFixed(2)} – ${Math.max(...known).toFixed(2)}` : "—",
    avg,
    vsAvg: avg !== null && avg > 0.0001 && latestMinor !== null ? ((latestMinor / 100 - avg) / avg) * 100 : null,
  };
}

/** The row of `good` in `market_history`, or null when no price of it is kept here. */
export function priceHistory(section: unknown, frame: Row, good: string): PriceHistory | null {
  const series = listOf(section)?.find((row) => row["good"] === good);
  if (!series) return null;
  const weeks: PriceWeek[] = (listOf(series["periods"]) ?? []).map((week) => ({
    when: weekWords(frame["now_ic"], week["start_ic"], frame["history_period_ic_secs"]),
    askText: amountText(week["ask_minor"], "none"),
    bidText: amountText(week["bid_minor"], "none"),
    askMajor: major(week["ask_minor"]),
    bidMajor: major(week["bid_minor"]),
  }));
  const latestAskMinor = numberIn(series["latest_ask_minor"]);
  const latestBidMinor = numberIn(series["latest_bid_minor"]);
  const ask = sideOf(weeks.map((week) => week.askMajor), latestAskMinor);
  const bid = sideOf(weeks.map((week) => week.bidMajor), latestBidMinor);

  const buys = ask.weeks >= 2 && ask.vsAvg !== null && ask.vsAvg <= -5;
  const sells = bid.weeks >= 2 && bid.vsAvg !== null && bid.vsAvg >= 5;
  let signalKind: PriceHistory["signalKind"] = "none";
  let signalLabel: string | null = null;
  if (buys && (!sells || Math.abs(ask.vsAvg!) >= Math.abs(bid.vsAvg!))) {
    signalKind = "buy";
    signalLabel = `Buy Signal (${Math.round(ask.vsAvg!)}% vs ${ask.weeks}w avg)`;
  } else if (sells) {
    signalKind = "sell";
    signalLabel = `Sell Signal (+${Math.round(bid.vsAvg!)}% vs ${bid.weeks}w avg)`;
  } else if ((ask.weeks >= 2 && ask.vsAvg !== null) || (bid.weeks >= 2 && bid.vsAvg !== null)) {
    signalKind = "fair";
    signalLabel = `Near ${Math.max(ask.weeks, bid.weeks)}w Avg`;
  }

  return {
    goodId: good,
    venueId: said(series["venue"]),
    goodLabel: said(series["good_label"], good),
    rowsNewestFirst: weeks.reverse(),
    askSparkline: ask.spark,
    bidSparkline: bid.spark,
    latestAskMinor,
    latestBidMinor,
    latestAsk: amountText(series["latest_ask_minor"], "none"),
    latestBid: amountText(series["latest_bid_minor"], "none"),
    askRange: ask.range,
    bidRange: bid.range,
    askAvgMajor: ask.avg,
    bidAvgMajor: bid.avg,
    askVsAvgPct: ask.vsAvg,
    bidVsAvgPct: bid.vsAvg,
    signalKind,
    signalLabel,
  };
}

function major(minor: unknown): number | null {
  return typeof minor === "number" ? minor / 100 : null;
}

// ---- The order book -----------------------------------------------------------------------------

export interface DepthLevel {
  priceText: string;
  priceMinor: number;
  /** Null when the server did not say. */
  quantity: number | null;
  /** What can be had at this price or below, or null for a lot that is sold only whole. */
  cumulativeQty: number | null;
  sharePct: number;
}

export interface DepthBook {
  goodCode: string;
  venue: string;
  /** Another port's book is only its row of the daily bulletin (Q-53-10). It has no record of sales. */
  fromBulletin: boolean;
  lastTradeText: string;
  bandLoText: string;
  bandHiText: string;
  windowDays: string;
  volumeText: string;
  /** What can be bought in any amount, and 0 while some of it is unknown. */
  totalDepthQty: number;
  weightedAvgMinor: number;
  /** The best price first, and then the lots that are sold whole. */
  levels: DepthLevel[];
  /** What to say when the server cut the list, or "". */
  cut: string;
}

function withShares(levels: DepthLevel[]): DepthLevel[] {
  const most = Math.max(1, ...levels.map((level) => level.quantity ?? 0));
  return levels.map((level) => ({ ...level, sharePct: Math.max(8, Math.round(((level.quantity ?? 0) * 100) / most)) }));
}

/** The board here of `good` in `order_depth`, or null when the server did not say what is on it. */
export function depthBook(section: unknown, frame: Row, good: string): DepthBook | null {
  const rows = listOf(section);
  if (rows === null) return null;
  const windowSecs = numberIn(asRow(section)["window_utc_secs"]);
  // A good that nobody offers, and that was not sold within the window, has no row.
  const told = rows.find((book) => book["good"] === good);
  if (told === undefined && isCut(section)) return null;
  const row = told ?? {
    last_trade_minor: null,
    traded_minor: 0,
    band_low_minor: null,
    band_high_minor: null,
    asks: [],
    whole_lots: [],
  };
  const asks = listOf(row["asks"]);
  const lots = listOf(row["whole_lots"]);
  if (asks === null || lots === null) return null;
  const level = (offer: Row, cumulativeQty: number | null): DepthLevel => ({
    priceText: said(offer["price_text"]),
    priceMinor: numberIn(offer["unit_price_minor"]) ?? 0,
    quantity: numberIn(offer["qty"]),
    cumulativeQty,
    sharePct: 0,
  });
  const open = asks.map((ask) => level(ask, numberIn(ask["cumulative_qty"])));
  const isCounted = open.every((ask) => ask.quantity !== null);
  const total = isCounted ? open.reduce((sum, ask) => sum + ask.quantity!, 0) : 0;
  return {
    goodCode: good,
    venue: said(frame["venue"], "no market"),
    fromBulletin: false,
    lastTradeText: amountText(row["last_trade_minor"], "—"),
    bandLoText: amountText(row["band_low_minor"], "—"),
    bandHiText: amountText(row["band_high_minor"], "—"),
    windowDays: windowSecs === null ? UNKNOWN : String(Math.round(windowSecs / 86_400)),
    volumeText: amountText(row["traded_minor"], "—"),
    totalDepthQty: total,
    weightedAvgMinor:
      total > 0 ? Math.round(open.reduce((sum, ask) => sum + ask.priceMinor * ask.quantity!, 0) / total) : 0,
    levels: withShares([...open, ...lots.map((lot) => level(lot, null))]),
    cut: [cutLine(row["asks"]), cutLine(row["whole_lots"])].filter(Boolean).join(" "),
  };
}

/** The best ask of `good` at another port, from the daily bulletin. Null while no bulletin is read. */
export function bulletinBook(
  bulletins: MarketBulletinSnapshot | null | undefined,
  good: string,
  venue: string,
): DepthBook | null {
  if (!bulletins) return null;
  const quote = bulletins.byGood[good]?.find((at) => at.venue === venue);
  const ask = quote && quote.bestAskMinor !== null && quote.askQty > 0 ? quote : null;
  return {
    goodCode: good,
    venue,
    fromBulletin: true,
    lastTradeText: "",
    bandLoText: "",
    bandHiText: "",
    windowDays: "",
    volumeText: "",
    totalDepthQty: ask?.askQty ?? 0,
    weightedAvgMinor: ask?.bestAskMinor ?? 0,
    levels: ask
      ? [
          {
            priceText: ask.bestAskText ?? formatMinorCredits(ask.bestAskMinor!),
            priceMinor: ask.bestAskMinor!,
            quantity: ask.askQty,
            cumulativeQty: ask.askQty,
            sharePct: 100,
          },
        ]
      : [],
    cut: "",
  };
}

// ---- The reader's own listings and orders -------------------------------------------------------

export interface MyListing {
  listingId: string;
  side: "ask" | "bid";
  /** The code of the good, or null for a hull or a facility, which has no book. */
  goodId: string | null;
  itemName: string;
  /** Null when the server did not say. */
  quantity: number | null;
  unitPriceMinor: number | null;
  unitPriceText: string;
  /** The word of the market, as `port.trade` has it in `venue`. */
  venue: string;
  portName: string;
  /** Whom it is offered to, or "" when it is for everybody. */
  privateTo: string;
  /** The organization that sells, or "" for the reader's own. */
  orgLabel: string;
  /** How long it stands, or why it does not. */
  standing: string;
  expiresUtc: number | null;
  withdraw: GateButton;
  withdrawCommand: string;
}

/** How long until `at`. */
function until(now: unknown, at: unknown): string {
  return typeof now === "number" && typeof at === "number" ? fmtDuration(at - now) : UNKNOWN;
}

/** The reader's listings and bids at every port, or null when the server did not say which there are. */
export function myListings(section: unknown, frame: Row): MyListing[] | null {
  return (
    listOf(section)?.map((row) => {
      const id = said(row["id"]);
      const open = row["is_open"];
      return {
        listingId: id,
        side: row["side"] === "bid" ? "bid" : "ask",
        goodId: row["object_id"] ? null : said(row["good"]),
        itemName: said(row["object_name"], said(row["good_label"])),
        quantity: numberIn(row["quantity"]),
        unitPriceMinor: numberIn(row["unit_price_minor"]),
        unitPriceText: said(row["price_text"]),
        venue: said(row["venue"]),
        portName: said(row["port_name"], said(row["venue"])),
        privateTo: row["private_to"] === null ? "" : said(asRow(row["private_to"])["name"], "somebody"),
        orgLabel:
          row["is_personal"] === true ? "" : row["is_personal"] === false ? said(row["organization_name"]) : UNKNOWN,
        standing:
          open === false
            ? "run out or sold"
            : open === true
              ? `open for ${until(frame["now_utc"], row["expires_utc"])}`
              : UNKNOWN,
        expiresUtc: open === true ? numberIn(row["expires_utc"]) : null,
        withdraw: namedGate(row, "can_withdraw"),
        withdrawCommand: `+market/withdraw ${id}`,
      };
    }) ?? null
  );
}

/** "1/32 listings": how many places the reader has filled. */
export function listingPlaces(section: unknown): string {
  const { open_listing_count: open, max_listings: most } = asRow(section);
  return `${said(open)}/${said(most)} listings`;
}

export interface MyOrder {
  quoteId: string;
  summary: string;
  /** Whether its price can still be taken up. The command names it by its number. */
  isOpen: boolean;
  isSettled: boolean;
  stateText: string;
  expiresUtc: number | null;
  /** Null when the server did not say. */
  totalMinor: number | null;
  totalText: string;
  acceptCommand: string;
}

/** What the reader buys, the orders that are not settled first. Null when the server did not say. */
export function myOrders(section: unknown, frame: Row): MyOrder[] | null {
  return (
    listOf(section)?.map((row) => {
      const id = said(row["id"]);
      const state = row["state"];
      return {
        quoteId: id,
        summary:
          `${said(row["quantity"])} × ${said(row["price_text"])} = ${said(row["total_text"])} ` +
          `· ${said(row["good_label"])} @ ${said(row["port_name"], said(row["venue"]))}`,
        isOpen: state === "open" && typeof row["id"] === "number",
        isSettled: state === "settled",
        stateText:
          state === "open"
            ? `open for ${until(frame["now_utc"], row["expires_utc"])}`
            : state === "paid"
              ? `paid — contract #${said(row["contract_id"])}, the goods are not in yet`
              : said(state),
        expiresUtc: state === "open" ? numberIn(row["expires_utc"]) : null,
        totalMinor: numberIn(row["total_minor"]),
        totalText: said(row["total_text"]),
        acceptCommand: `+market/accept #${id}`,
      };
    }) ?? null
  );
}

/**
 * What the reader sold into a bid and whose goods are still to be handed over. Who buys is not in the feed. The twins are
 * `exchange_desk.rs` of the terminal and Unity's `TacSimMarketBooks`. Null when the server did not say.
 */
export function mySales(section: unknown): BayGroup | null {
  const lines = listOf(section)?.map((row) => {
    const id = said(row["id"]);
    const text = `#${id}: ${said(row["quantity"])} × ${said(row["good_label"])} for ${said(row["total_text"])} at ${said(row["port_name"], said(row["venue"]))}`;
    const command = said(row["ask_again_command"]);
    // The command is on the list of the acts, since it pays for a quote. So this one asks again too.
    const names = `Ask again for the hand-over of sale #${id}. It pays nothing`;
    return line(text, false, act("Ask Again", names, command, gateButton(command === UNKNOWN ? {} : row, "can_ask_again")));
  });
  return lines ? { title: "Sales that wait for their goods", lines } : null;
}

/** The seconds until the next of these runs out, or null when none will. */
export function nextExpiry(rows: readonly { expiresUtc: number | null }[], frame: Row): number | null {
  const now = numberIn(frame["now_utc"]);
  return soonest(rows.flatMap(({ expiresUtc }) => (now === null || expiresUtc === null ? [] : [expiresUtc - now])));
}

export function soonest(left: readonly number[]): number | null {
  const next = Math.min(...left.filter((secs) => secs > 0));
  return Number.isFinite(next) ? next : null;
}

// ---- Debts and the credit line ------------------------------------------------------------------

export interface DebtCard {
  id: string;
  amountText: string;
  /** Null when the server did not say. */
  amountMinor: number | null;
  creditor: string;
  state: "due" | "delinquent" | "unknown";
  payCommand: string;
  pay: GateButton;
}

/** What `+debts` lists: the debts that the reader pays by hand. Null when the server did not say. */
export function debtCards(obligations: unknown): DebtCard[] | null {
  return (
    listOf(obligations)
      ?.filter((debt) => debt["role"] === "debtor" && debt["in_debts"] !== false)
      .map((debt) => {
        const id = said(debt["id"]);
        const { amount, pay } = payOf(debt);
        const status = debt["status"];
        return {
          id,
          amountText: amount,
          amountMinor: numberIn(debt["amount_minor"]),
          creditor: debt["counterparty"] === null ? "not named" : said(asRow(debt["counterparty"])["name"]),
          state: status === undefined ? "unknown" : status === "delinquent" ? "delinquent" : "due",
          payCommand: `+debts/pay ${id}`,
          pay,
        };
      }) ?? null
  );
}

/** The server takes what is due every half minute, so the answer is new one minute after the date. */
const CHARGE_TAKEN_SECS = 60;

/** The real seconds until the next charge of these has been taken or missed, or null when none will be. */
export function nextCharge(obligations: unknown, frame: Row): number | null {
  return soonest(
    (listOf(obligations) ?? []).flatMap((debt) => {
      const due = asRow(debt["due"]);
      const at = numberIn(due["at"]);
      const [now, rate] = due["clock"] === "ic" ? [frame["now_ic"], icRate()] : [frame["now_utc"], 1];
      const known = due["clock"] === "ic" || due["clock"] === "utc";
      return known && at !== null && typeof now === "number" ? [(at - now) / rate + CHARGE_TAKEN_SECS] : [];
    }),
  );
}

/** Whether the server sent every debt, so that an empty list means that nothing is owed. */
export const isEveryDebt = (obligations: unknown): boolean => listOf(obligations) !== null && !isCut(obligations);

export interface CreditLine {
  available: string;
  posted: string;
  held: string;
}

export function creditLine(credit: unknown): CreditLine {
  const account = asRow(credit);
  return {
    available: said(account["available_text"]),
    posted: said(account["posted_text"]),
    held: said(account["held_text"]),
  };
}

/** Reads a section that is there, and nothing while there is none. */
export function readSection<T>(view: SectionView, read: (section: unknown, frame: Row) => T | null): T | null {
  return view.state === "data" ? read(view.data, view.frame) : null;
}

// ---- The last matches of the simulator ----------------------------------------------------------

export interface SimHistoryRow {
  /** What `SIM HISTORY` tells of it, in one line. */
  line: string;
  /** Null for a run in a ship's own simulator, which keeps no replay. */
  replay: GateButton | null;
  replayCommand: string;
}

export interface SimHistory {
  title: string;
  /** The newest first, or null when the server did not say which there are. */
  rows: SimHistoryRow[] | null;
  /** What stands in place of the rows. */
  none: string;
}

/**
 * The last matches of the simulator center, or the last runs in the bay of the ship. The twins are Unity's
 * `TacSimSimHistory` and `matches.rs` of the terminal, and all three say the same.
 */
export function simHistory(section: unknown): SimHistory {
  const { matches, runs } = asRow(section);
  const inShip = matches === null && runs !== null;
  const rows = inShip ? listOf(runs)?.map(runRow) : listOf(matches)?.map(matchRow);
  const empty = inShip ? "No completed runs logged yet." : "The center has no finished match on record.";
  return {
    title: inShip ? "Last runs" : "Last matches",
    rows: rows ?? null,
    none: emptyLine(inShip ? runs : matches, empty),
  };
}

function matchRow(match: Row): SimHistoryRow {
  const id = said(match["match_id"]);
  const mode = match["mode"];
  const flew = match["you_flew"];
  const parts = [
    `#${id}`,
    // A skirmish has no tag, and neither has a match whose record does not say.
    `${said(match["outcome_text"])}${mode === null || mode === "skirmish" ? "" : ` [${mode === undefined ? "mode unknown" : said(mode)}]`}`,
    matchTime(match["arena_ms"]),
    `${said(match["red_count"])} v ${said(match["blue_count"])}`,
    typeof match["ended_utc"] === "number" ? utcMinute(match["ended_utc"]) : UNKNOWN,
  ];
  if (flew !== false) parts.push(flew === true ? "you flew" : `you flew: ${UNKNOWN}`);
  // Without its number there is nothing to ask for.
  const gate = typeof match["match_id"] === "number" ? match : {};
  return { line: parts.join(" · "), replay: gateButton(gate, "can_replay"), replayCommand: `sim replay ${id}` };
}

function runRow(run: Row): SimHistoryRow {
  const score = run["score"];
  const points = score === null ? "not scored" : `${said(score)} pts`;
  return {
    line: `${said(run["label"])} — ${said(run["outcome"])} · ${matchTime(run["elapsed_ms"])} · ${points}`,
    replay: null,
    replayCommand: "",
  };
}

/** `4 m 32 s`, as the server says it. */
function matchTime(ms: unknown): string {
  if (typeof ms !== "number") return UNKNOWN;
  const secs = Math.floor(Math.max(0, ms) / 1_000);
  const [hours, minutes] = [Math.floor(secs / 3_600), Math.floor((secs % 3_600) / 60)];
  return `${hours > 0 ? `${hours} h ` : ""}${secs >= 60 ? `${minutes} m ` : ""}${secs % 60} s`;
}

/** `2026-09-24 14:02 UTC` */
const utcMinute = (utc: number): string => `${new Date(utc * 1_000).toISOString().slice(0, 16).replace("T", " ")} UTC`;
