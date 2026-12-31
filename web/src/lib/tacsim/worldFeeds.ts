// What the World window, the Squad window and the contact ledger show of the feeds (doc 53 unit
// CL.40), as `docs/interface/08-panel-feeds.md` describes them. The server decides what is true and
// what a player may do, and this file only puts it into the words of the windows. A field that is not
// there reads as "unknown", never as zero or "no". What another player wrote is shown and never read.

import { fmtDuration } from "../render";
import { gateButton, type FeedParams, type GateButton } from "../stores/portFeeds.svelte";

export { CONTACTS_FEED } from "../stores/unit.svelte";

export const NETWORK_FEED = "port.network";
export const OPERATIONS_FEED = "port.operations";
export const FINANCE_FEED = "port.finance";
export const SCENES_FEED = "scenes";
export const INTEL_FEED = "intel";

/** A sender finds the answer to an order among the finished ones. */
export const EVERY_ENVELOPE: FeedParams = { include_terminal_envelopes: true };
/** A request that staff have answered and closed is still there to read. */
export const EVERY_TICKET: FeedParams = { include_closed_tickets: true };

export type Row = Record<string, unknown>;

export const UNKNOWN = "unknown";

export function asRow(value: unknown): Row {
  return typeof value === "object" && value !== null && !Array.isArray(value) ? (value as Row) : {};
}

/** The rows of a list. Null when the field is null or not there: that is no empty list. */
export function listOf(list: unknown): Row[] | null {
  const rows = Array.isArray(list) ? list : asRow(list)["rows"];
  return Array.isArray(rows) ? rows.map(asRow) : null;
}

const rowsOf = (list: unknown): Row[] => listOf(list) ?? [];

/** The names in a plain array. */
const names = (list: unknown): string[] => (Array.isArray(list) ? list.map((name) => said(name)) : []);

/** What to say under a list that the server cut, and "" for a whole one. */
export function cutLine(list: unknown): string {
  const cut = leftOut(list);
  if (cut > 0) return `${cut} more not shown.`;
  return asRow(list)["truncated"] === true ? "There are more, which are not shown." : "";
}

/** What stands for the rows of a list without any: `empty`, or that the server did not say what is in it. */
export const emptyLine = (list: unknown, empty: string): string =>
  listOf(list) === null ? "What is in this list is unknown." : empty;

/** How many rows the server cut from a list. */
function leftOut(list: unknown): number {
  const { total, truncated } = asRow(list);
  return truncated === true && typeof total === "number" ? Math.max(0, total - rowsOf(list).length) : 0;
}

/** A value in words: `none` for null and for an empty text, and "unknown" for a field that is not there. */
export function said(value: unknown, none = ""): string {
  if (value === null || value === "") return none;
  return typeof value === "string" || typeof value === "number" ? String(value) : UNKNOWN;
}

export const numberIn = (value: unknown): number | null => (typeof value === "number" ? value : null);

/** `in_progress` as "In progress". */
function capital(word: string): string {
  return word.charAt(0).toUpperCase() + word.slice(1).replaceAll("_", " ");
}

/** How long ago `at` was. Both are seconds on one clock. */
function since(now: unknown, at: unknown): string {
  return typeof now === "number" && typeof at === "number" ? fmtDuration(now - at) : UNKNOWN;
}

/** The same by the IC clock, which runs faster than the player's own. */
function icAge(now: unknown, at: unknown): string {
  const age = since(now, at);
  return age === UNKNOWN ? age : `${age} (IC)`;
}

// ---- Factions -----------------------------------------------------------------------------------

export interface Standing {
  band: string;
  tone: "allied" | "warm" | "neutral" | "cold" | "hostile";
  /** From -100 to 100, or null when it is unknown. */
  score: number | null;
  /** Where the score stands between the two. */
  percent: number;
}

const BAND_TONES: Record<string, Standing["tone"]> = {
  hostile: "hostile",
  unfriendly: "cold",
  neutral: "neutral",
  friendly: "warm",
  trusted: "allied",
};

function standingOf(value: unknown): Standing | null {
  // A faction that keeps itself hidden tells nobody where they stand with it.
  if (value === null) return null;
  const standing = asRow(value);
  const band = said(standing["band"]);
  const score = numberIn(standing["score"]);
  return {
    band,
    tone: BAND_TONES[band] ?? "neutral",
    score,
    percent: Math.round((Math.max(-100, Math.min(100, score ?? 0)) + 100) / 2),
  };
}

export interface FactionCard {
  name: string;
  /** The reader's title in it, "" for somebody who is no member, and "Member: unknown". */
  title: string;
  /** Only staff are told. */
  isHidden: boolean;
  standing: Standing | null;
}

/** The list of factions, with the reader's titles from `my_memberships`. */
export function factionCards(factions: unknown, memberships: unknown): FactionCard[] {
  const mine = rowsOf(memberships);
  return rowsOf(factions).map((faction) => ({
    name: said(faction["name"]),
    title:
      faction["is_member"] === undefined
        ? `Member: ${UNKNOWN}`
        : faction["is_member"] === true
          ? said(membershipIn(mine, faction["name"])?.["title"] ?? "", "Member")
          : "",
    isHidden: faction["is_hidden"] === true,
    standing: standingOf(faction["standing"]),
  }));
}

const membershipIn = (mine: Row[], faction: unknown): Row | undefined =>
  mine.find((membership) => membership["faction_name"] === faction);

export interface Receipt {
  delta: number | null;
  reason: string;
  cause: string;
  voided: boolean;
}

export interface Dossier {
  standing: Standing | null;
  /**
   * What `+faction` says of it, but for the accounts of its organization, which the feed does not tie to
   * it, and the end of a long charter. The first line is its name.
   */
  lines: string[];
  /** The reader's own place in it, and "" for somebody who is no member. It stands below what the faction holds. */
  membership: string;
  /** Why the reader stands as they do. Null when the server did not say. */
  receipts: Receipt[] | null;
}

/** The faction that the request named, or null when there is none of that name for this reader. */
export function dossier(factions: unknown, memberships: unknown): Dossier | null {
  const faction = rowsOf(factions)[0];
  if (!faction) return null;
  const aliases = names(faction["aliases"]);
  const lines = [`${said(faction["name"])}${aliases.length > 0 ? `  (also known as ${aliases.join(", ")})` : ""}`];
  const charter = said(faction["charter"]);
  if (faction["charter"] === undefined) lines.push(`Charter: ${UNKNOWN}`);
  else if (charter) lines.push(faction["charter_truncated"] === true ? `${charter}…` : charter);
  for (const edge of rowsOf(faction["edges"])) {
    lines.push(`${capital(said(edge["kind"]))} ${said(edge["to_faction_name"])}.`);
  }
  // Null is for somebody who may not know them.
  lines.push(...memberLines(faction["members"]));
  if (faction["voices"] === undefined) lines.push(`Voice of the faction: ${UNKNOWN}`);
  for (const voice of names(faction["voices"])) lines.push(`Voice of the faction: ${voice}`);
  if (faction["resources"] === undefined) lines.push(`Resource: ${UNKNOWN}`);
  for (const pool of rowsOf(faction["resources"])) {
    lines.push(`Resource: ${said(pool["kind"])} = ${said(pool["amount"])}`);
  }
  const receipts = listOf(asRow(faction["standing"])["receipts"]);
  return {
    standing: standingOf(faction["standing"]),
    lines,
    membership: membershipLine(membershipIn(rowsOf(memberships), faction["name"])),
    receipts:
      receipts?.map((receipt) => ({
        delta: numberIn(receipt["delta"]),
        reason: said(receipt["reason"]),
        cause: said(receipt["cause"]),
        voided: receipt["is_voided"] === true,
      })) ?? null,
  };
}

function membershipLine(mine: Row | undefined): string {
  if (!mine) return "";
  const title = said(mine["title"]);
  const covert = mine["visibility"] === "covert" ? "  (covert — only you and staff know)" : "";
  return `Your membership: level ${said(mine["level"])}${title ? `, ${title}` : ""}${covert}`;
}

function memberLines(members: unknown): string[] {
  const rows = listOf(members);
  if (members === null || rows?.length === 0) return [];
  if (rows === null) return [`Known members: ${UNKNOWN}`];
  const lines = rows.map((member) => {
    const title = said(member["title"]);
    // Only officers and staff read a level.
    const level = numberIn(member["level"]);
    return `  ${said(member["name"])}${title ? `, ${title}` : ""}${level === null ? "" : ` [level ${level}]`}`;
  });
  const cut = leftOut(members);
  return [`Known members (${rows.length + cut}):`, ...lines, ...(cut > 0 ? [`  ${cut} more not shown.`] : [])];
}

/** What the faction holds, from the regions. */
export function holdingLines(faction: string, regions: unknown): string[] {
  const holds = rowsOf(regions).flatMap((region) =>
    rowsOf(region["control"])
      .filter((hold) => hold["faction_name"] === faction)
      .map((hold) => `Holds ${said(region["name"])} (${said(hold["kind"])}).`),
  );
  return isCut(regions) ? [...holds, "The game did not send every region, so it can hold more."] : holds;
}

export const isCut = (list: unknown): boolean => asRow(list)["truncated"] === true;

/** The faction's stances and those toward it, each pair of equal ones once. */
export function stanceLines(faction: string, stances: unknown): string[] {
  const rows = rowsOf(stances);
  const named = (side: unknown): boolean => {
    const { kind, name } = asRow(side);
    return kind === "faction" && name === faction;
  };
  const sameSide = (a: unknown, b: unknown): boolean =>
    asRow(a)["kind"] === asRow(b)["kind"] && asRow(a)["name"] === asRow(b)["name"];
  const lines = rows.flatMap((stance) => {
    const mine = named(stance["from"]);
    if (!mine && !named(stance["to"])) return [];
    const mutual = rows.some(
      (other) =>
        other["stance"] === stance["stance"] &&
        sameSide(other["from"], stance["to"]) &&
        sameSide(other["to"], stance["from"]),
    );
    if (!mine && mutual) return [];
    const word = said(stance["stance"]);
    const suffix = mutual ? " (mutual)" : stance["stance"] === "allied" ? " (unreciprocated)" : "";
    return mine
      ? [`Stance toward ${said(asRow(stance["to"])["name"])}: ${word}${suffix}.`]
      : [`${said(asRow(stance["from"])["name"])} stands ${word} toward it${suffix}.`];
  });
  return isCut(stances) ? [...lines, "The game did not send every stance, so there can be more."] : lines;
}

// ---- Territory ----------------------------------------------------------------------------------

export interface Hold {
  holder: string;
  kind: string;
  since: string;
  /** Null when the server did not say. */
  contestedBy: string[] | null;
}

export interface RegionCard {
  name: string;
  /** Null when the server did not say who holds it. */
  holds: Hold[] | null;
  contested: boolean;
  /** Where it stands on the map, and "" for a region that is on none. */
  footprint: string;
}

export function regionCards(regions: unknown): RegionCard[] {
  return rowsOf(regions).map((region) => {
    const holds =
      listOf(region["control"])?.map((hold) => ({
        holder: said(hold["faction_name"]),
        kind: said(hold["kind"]),
        since: said(hold["since_date_text"]),
        contestedBy: listOf(hold["contested_by"])?.map((rival) => said(rival["faction_name"])) ?? null,
      })) ?? null;
    return {
      name: said(region["name"]),
      holds,
      contested: holds?.some((hold) => (hold.contestedBy?.length ?? 0) > 0) ?? false,
      footprint: footprintLine(region["footprint"]),
    };
  });
}

function footprintLine(footprint: unknown): string {
  if (footprint === null) return "";
  if (footprint === undefined) return `Map: ${UNKNOWN}`;
  const at = asRow(footprint);
  const meters = (key: string): string => {
    const value = numberIn(at[key]);
    return value === null ? UNKNOWN : String(Math.round(value));
  };
  return (
    `${said(at["kind"])} ${said(at["name"])}, ${meters("width_m")} m × ${meters("height_m")} m ` +
    `at (${meters("x_m")}, ${meters("y_m")})`
  );
}

// ---- Relays, orders and reports -----------------------------------------------------------------

/** The prices of the Exchange, as the `+relay` board has them. */
export function tariffLine(relays: unknown): string {
  const { tariff } = asRow(relays);
  if (tariff === undefined) return `Retail tariff: ${UNKNOWN}`;
  if (tariff === null) return "No paid service composed; operator grants only, no payment charged.";
  const price = asRow(tariff);
  const closed =
    price["is_on_sale"] === false
      ? "Exchange charter capitalization pending; paid purchases unavailable. "
      : price["is_on_sale"] === true
        ? ""
        : `Paid purchases: ${UNKNOWN}. `;
  return (
    `${closed}Retail tariff: Standard ${said(price["standard_text"])} / Priority ${said(price["priority_text"])} ` +
    `per ${said(price["unit_bytes"])}-byte unit per recipient copy. New traffic defaults to free Deferred.`
  );
}

/** The organization that the reader sends for, and why nothing goes out when they may not. "" for nobody. */
export function speaksForLine(relays: unknown): string {
  const { representation } = asRow(relays);
  if (representation === null) return "";
  if (representation === undefined) return `You speak for: ${UNKNOWN}`;
  const chosen = asRow(representation);
  const line = `You speak for ${said(chosen["organization_name"], "an organization")}.`;
  return chosen["valid"] === false ? `${line} ${said(chosen["blocked_text"], UNKNOWN)}` : line;
}

export interface RelayCard {
  /** The link and its schedule. */
  title: string;
  /** That the reader cannot send over it, and why the service is less than full. */
  notes: string[];
  service: string;
  serviceClass: string;
  state: string;
}

export const relayPairs = (relays: unknown): unknown => asRow(relays)["pairs"];

export function relayCards(relays: unknown): RelayCard[] {
  return rowsOf(relayPairs(relays)).map((pair) => ({
    title: `${said(pair["pair"])}: ${scheduleLine(pair["schedule"])}`,
    notes: [
      pair["can_use"] === true
        ? ""
        : pair["can_use"] === false
          ? "You cannot send over this link."
          : `Whether you can send over this link: ${UNKNOWN}`,
      typeof pair["service_text"] === "string" ? pair["service_text"] : "",
    ].filter((note) => note !== ""),
    service: capital(said(pair["service"], "unavailable")),
    serviceClass: said(pair["service_class"], "unavailable"),
    state: capital(said(pair["state"])),
  }));
}

function scheduleLine(value: unknown): string {
  const schedule = asRow(value);
  const of = (key: string): string => said(schedule[key]);
  const start = numberIn(schedule["window_start_ic_secs"]);
  const length = numberIn(schedule["window_duration_ic_secs"]);
  const end = start === null || length === null ? UNKNOWN : String(start + length);
  const open = schedule["window_open"];
  const now = open === true ? "open" : open === false ? "closed" : UNKNOWN;
  return (
    `schedule v${of("revision")}; Standard admission ${of("standard_delay_ic_secs")} IC seconds once per operator; ` +
    `Deferred admission ${of("deferred_min_ic_secs")}, window ${of("window_start_ic_secs")}..${end} / ` +
    `${of("window_period_ic_secs")}, now ${now}; aging ${of("aging_ic_secs")}; maximum ${of("max_bytes")} bytes; ` +
    `rate ${of("rate")} units/IC second; burst ${of("burst")} units.`
  );
}

export interface EnvelopeCard {
  id: string;
  /** The reader is under this order. */
  standing: boolean;
  title: string;
  state: string;
  from: string;
  /** Who gets what the reader sent. Only staff are told, and "" is for everybody else. */
  to: string;
  /** By the IC clock. */
  age: string;
  /** The words of an order, or the contact that a report hands over. */
  words: string;
  /** Null for what nobody can acknowledge from here: what the reader sent, and what is answered. */
  acknowledge: GateButton | null;
}

/** Orders and reports. `frame` is the whole answer, for its clock. */
export function envelopeCards(envelopes: unknown, frame: Row): EnvelopeCard[] {
  return rowsOf(envelopes).map((envelope) => {
    const standing = envelope["standing"] === true;
    const incoming = envelope["direction"] === "incoming";
    const id = said(envelope["id"]);
    const way = standing ? "Standing Order" : incoming ? "In" : envelope["direction"] === "outgoing" ? "Out" : UNKNOWN;
    return {
      id,
      standing,
      title: `${way} #${id} · Rev ${said(envelope["revision"])}`,
      state: capital(said(envelope["state"])),
      from: said(envelope["issuer_name"], "an unidentified sender"),
      to: incoming || envelope["recipient_name"] === undefined ? "" : said(envelope["recipient_name"]),
      age: icAge(frame["now_ic"], envelope["issued_ic"]),
      words:
        envelope["kind"] === "report"
          ? `Reports contact ${said(envelope["contact"]).slice(0, 12)}`
          : `"${said(envelope["player_text"])}"`,
      acknowledge: incoming && envelope["state"] === "delivered" ? gateButton(envelope, "can_acknowledge") : null,
    };
  });
}

/** The numbers of the reader's own orders with these words. */
export const sentOrders = (words: string, envelopes: unknown): string[] =>
  rowsOf(envelopes)
    .filter((envelope) => envelope["direction"] === "outgoing" && envelope["player_text"] === words)
    .map((envelope) => said(envelope["id"]));

// ---- Receipts of private sales, and notes ---------------------------------------------------------

export interface SaleCard {
  id: string;
  title: string;
  /** Where it was, and how long ago by the IC clock. */
  detail: string;
  isReported: boolean;
  report: GateButton;
  /** What a report does, in the words of `+law/report` without its `go`. */
  names: string;
}

/** The receipts of the reader's private sales. `frame` is the whole answer, for its clock. */
export function saleCards(receipts: unknown, frame: Row): SaleCard[] {
  return rowsOf(receipts).map((receipt) => {
    const id = said(receipt["quote_id"]);
    const role = receipt["role"];
    const did = role === "buyer" ? "Bought" : role === "seller" ? "Sold" : capital(UNKNOWN);
    const other = said(asRow(receipt["counterparty"])["name"]);
    const handsOver = receipt["hands_over_goods"];
    const report = gateButton(receipt, "can_report");
    return {
      id,
      title: `Sale #${id} — ${did} ${said(receipt["quantity"])} ${said(receipt["good"]).replaceAll("_", " ")}`,
      detail: `At ${said(receipt["port_name"], said(receipt["venue"]))} · Age ${icAge(frame["now_ic"], receipt["at_ic"])}`,
      isReported: receipt["is_reported"] === true,
      // Nobody gives up what they were not told of (Q-53-7).
      report:
        report.disabled || (typeof handsOver === "boolean" && other !== UNKNOWN)
          ? report
          : { ...report, disabled: true, reason: "The server did not say what the report does." },
      names: `reports ${other} for sale #${id}.${handsOver === true ? " You hand over the goods you bought." : ""}`,
    };
  });
}

export interface NoteCard {
  /** A note has no number. This is its key. */
  category: string;
  approval: "Approved" | "Unapproved" | "Approval unknown";
  /** All of it. Staff can have written it. */
  text: string;
  edit: GateButton;
  erase: GateButton;
}

export function noteCards(notes: unknown): NoteCard[] {
  return rowsOf(notes).map((note) => {
    const approved = note["is_approved"];
    const edit = gateButton(note, "can_edit");
    return {
      category: said(note["category"]),
      approval: approved === true ? "Approved" : approved === false ? "Unapproved" : "Approval unknown",
      text: said(note["text"]),
      // A new text takes the place of the old one, so nobody writes over what they cannot read.
      edit:
        edit.disabled || typeof note["text"] === "string"
          ? edit
          : { ...edit, disabled: true, reason: "The server did not say what is in it." },
      erase: gateButton(note, "can_delete"),
    };
  });
}

/** The note that reads `category=text`, as a list of one or none. */
export const savedNote = (words: string, notes: unknown): string[] =>
  noteCards(notes)
    .filter(({ category, text }) => `${category}=${text}` === words)
    .map(({ category }) => category);

// ---- Tickets and fines --------------------------------------------------------------------------

export interface TicketCard {
  id: string;
  title: string;
  queue: string;
  status: string;
  opener: string;
  assignee: string;
  /** The server takes no comment on it. False when its status is not there: then the server says it. */
  isClosed: boolean;
}

function ticketCard(ticket: Row): TicketCard {
  return {
    id: said(ticket["id"]),
    title: said(ticket["title"]),
    queue: said(ticket["queue"]),
    status: capital(said(ticket["status"])),
    opener: said(ticket["opener_name"]),
    assignee: said(ticket["assignee_name"], "(none)"),
    isClosed: ticket["status"] === "resolved" || ticket["status"] === "denied",
  };
}

export const ticketCards = (tickets: unknown): TicketCard[] => rowsOf(tickets).map(ticketCard);

export interface TicketComment {
  /** Its place in the whole thread, from 1. */
  index: number;
  author: string;
  age: string;
  text: string;
}

export interface TicketThread extends TicketCard {
  timing: string;
  tags: string;
  /** From the first to the newest. Null when the server did not send them. */
  comments: TicketComment[] | null;
  /** How many between the first and the rest are not in it. */
  leftOut: number;
}

/** The ticket that the request named, or null when the reader has none of that number. */
export function ticketThread(tickets: unknown, frame: Row): TicketThread | null {
  const ticket = rowsOf(tickets)[0];
  if (!ticket) return null;
  const now = frame["now_utc"];
  const comments = listOf(ticket["comments"]);
  const cut = leftOut(ticket["comments"]);
  // The first comes first, because it is what was asked, and then the newest.
  const inOrder = comments && [...comments.slice(0, 1), ...comments.slice(1).reverse()];
  return {
    ...ticketCard(ticket),
    timing: `Opened: ${since(now, ticket["opened_utc"])} ago   Updated: ${since(now, ticket["updated_utc"])} ago`,
    tags: names(ticket["tags"]).join(", "),
    comments:
      inOrder?.map((comment, at) => ({
        index: at === 0 ? 1 : at + 1 + cut,
        author: said(comment["who_name"]),
        age: `${since(now, comment["at_utc"])} ago`,
        text: said(comment["text"]),
      })) ?? null,
    leftOut: cut,
  };
}

/** The record names the fines of an organization too, for those who fly its ships. */
export const OWED_BY_AN_ORGANIZATION = "What an organization owes is in the treasury.";

/** Under a list of debts that the server cut. */
export const MORE_DEBTS = "The game did not send every debt, so there can be more.";

/**
 * The causes of a debt that has a button in the record: an inspection's fine, what port security levies, what
 * the release of a captive costs, and a charge. A port's fine from before it had its own word is a charge too, as a duty is.
 */
const FINE_KINDS = new Map<unknown, string>([
  ["fine", "Fine"],
  ["port_fine", "Port fine"],
  ["release_fee", "Release fee"],
  ["charge", "Charge"],
]);

export interface FineCard {
  id: string;
  /** What it is, by {@link FINE_KINDS}. */
  kind: string;
  amount: string;
  pay: GateButton;
}

/** What stands under the fines of a list of debts, or "": that there are none, or that the server cut the list. */
export function finesNote(obligations: unknown): string {
  if (listOf(obligations) === null || isCut(obligations)) {
    return emptyLine(obligations, MORE_DEBTS);
  }
  return fineCards(obligations).length === 0 ? "You owe no fine and no charge." : "";
}

/**
 * The fines and the charges among the reader's own debts. A charge that repeats is taken from the account by
 * itself, so nobody pays it here. What an organization owes is in the treasury.
 */
export function fineCards(obligations: unknown): FineCard[] {
  return rowsOf(obligations)
    .filter(
      (debt) =>
        debt["role"] === "debtor" &&
        debt["is_personal"] !== false &&
        debt["repeats"] !== true &&
        FINE_KINDS.has(debt["cause"]),
    )
    .map((debt) => ({
      id: said(debt["id"]),
      kind: FINE_KINDS.get(debt["cause"])!,
      ...payOf(debt),
    }));
}

/** The gate of a row that its command names by number. Without the number nobody can send it, so the gate is unknown. */
export const namedGate = (row: Row, gate: Parameters<typeof gateButton>[1]): GateButton =>
  gateButton(typeof row["id"] === "number" ? row : {}, gate);

/** What a debt comes to, and its button. Nobody pays what they were not told (Q-53-7). */
export function payOf(debt: Row): { amount: string; pay: GateButton } {
  const amount = said(debt["amount_text"]);
  const pay = namedGate(debt, "can_pay");
  const unsaid = { ...pay, disabled: true, reason: pay.reason ?? "The server did not say how much it is." };
  return { amount, pay: amount === UNKNOWN ? unsaid : pay };
}

// ---- The scene ----------------------------------------------------------------------------------

export interface SceneCard {
  title: string;
  status: string;
  paused: boolean;
  turn: string;
  /** Why it is paused, what is asked of the one whose turn it is, and who watches. */
  notes: string[];
  participants: { name: string; isCurrentTurn: boolean }[];
  /** How many gave which answer, and for the facilitator who did. */
  consent: string[];
}

/** The last frame of a scene goes to everybody who was in it, and then there is none to act in. */
export const sceneIsOver = (scene: unknown): boolean => asRow(scene)["status"] === "closed";

/**
 * Whether `character` can leave it. Staff get the scene of their room too, and nobody leaves one that they
 * are not in. The facilitator ends it.
 */
export function canLeaveScene(scene: unknown, character: string | null): boolean {
  const { participants, observers, facilitator } = asRow(scene);
  if (character !== null && asRow(facilitator)["id"] === character) return false;
  if (participants === undefined) return true;
  return [...rowsOf(participants), ...rowsOf(observers)].some((who) => who["id"] === character);
}

/**
 * What somebody reads who is in no scene. `glance` is the scene that the room shows to everybody who
 * looks, and `last` is the reader's own that is over.
 */
export function noSceneLine(glance: unknown, last: unknown): string {
  const id = asRow(glance)["id"];
  return id === undefined || id === asRow(last)["id"]
    ? "You are not in a scene. Start Timestop freezes the room into a turn order."
    : "You are not in the scene of this room. The room showed it when you last looked, and it can be over by now.";
}

export function sceneCard(scene: unknown): SceneCard {
  const frame = asRow(scene);
  const current = asRow(frame["current_actor"]);
  const participants = rowsOf(frame["participants"]).map((who) => ({
    name: said(who["name"]),
    isCurrentTurn: who["id"] !== undefined && who["id"] === current["id"],
  }));
  const status = said(frame["status"]);
  const round = `Round ${said(frame["round"])}`;
  const notes: string[] = [];
  if (frame["pause_reason"] === "server_restart") {
    notes.push("(paused by a server restart — the facilitator must +timestop/resume)");
  } else if (frame["pause_reason"] === "facilitator") {
    notes.push("(paused by the facilitator)");
  } else if (status === "paused") {
    notes.push(`(why it is paused: ${UNKNOWN})`);
  }
  const nudge = numberIn(frame["nudge_after_s"]);
  if (nudge !== null) {
    notes.push(`Nudge: the current actor is asked to pass or hold after ${Math.floor(nudge / 60)} min on their turn.`);
  }
  const watching = rowsOf(frame["observers"]).map((who) => said(who["name"]));
  if (watching.length > 0) notes.push(`Observers: ${watching.join(", ")}`);
  return {
    title: `${said(frame["title"], "Active Scene")} (#${said(frame["id"])})`,
    status: capital(status),
    paused: status === "paused",
    turn:
      participants.length === 0 && frame["current_actor"] === null
        ? `${round} — no participants.`
        : // Somebody who is dark to the reader is not named.
          `${round} — it is ${frame["current_actor"] === null ? "Someone" : said(current["name"])}'s turn.`,
    notes,
    participants,
    consent: consentLines(frame["consent"], frame["votes"]),
  };
}

function consentLines(consent: unknown, votes: unknown): string[] {
  if (consent === undefined) return [UNKNOWN];
  const given = rowsOf(votes);
  return Object.entries(asRow(consent)).flatMap(([about, counts]) => {
    const tally = Object.entries(asRow(counts)).map(([choice, count]) => `${said(count)} ${choice}`);
    const by = given
      .filter((vote) => vote["about"] === about)
      .map((vote) => {
        const who = vote["who"] === null ? "Someone" : said(asRow(vote["who"])["name"]);
        return `  ${who} — ${said(vote["choice"])} (round ${said(vote["round"])})`;
      });
    return [`${about}: ${tally.join(", ")}`, ...by];
  });
}

// ---- Intel and contacts -------------------------------------------------------------------------

export interface IntelCard {
  subject: string;
  kind: string;
  ago: string;
  /** The faction whose members share it, and "" for the reader's own. */
  pool: string;
  detail: string;
  room: string;
  provenance: string;
}

/** The intel log, newest first. The feed sends no clock, so the age is by the player's own. */
export function intelCards(intel: unknown, nowUtc: number, subject = ""): IntelCard[] {
  const wanted = subject.trim().toLowerCase();
  return rowsOf(asRow(intel)["records"])
    .map((record) => ({
      subject: said(record["subject"]),
      kind: said(record["kind"]),
      ago: since(nowUtc, record["ts"]),
      pool: said(record["for"]),
      detail: said(record["detail"]),
      room: said(record["room"]),
      provenance: said(record["provenance"]),
    }))
    .filter((card) => card.subject.toLowerCase().includes(wanted));
}

export interface ContactCard {
  id: string;
  state: string;
  held: boolean;
  /** Its generation and revision, its age, its band and who reports it. */
  detail: string;
}

export function contactCards(contacts: unknown): ContactCard[] {
  return rowsOf(contacts).map((contact) => ({
    id: said(contact["id"]),
    state: said(contact["state"]),
    held: contact["state"] === "held",
    detail:
      `gen ${said(contact["gen"])} rev ${said(contact["rev"])} · ${said(contact["age"])} · ` +
      `band ${said(contact["band"])} · ${said(contact["source"])}`,
  }));
}
