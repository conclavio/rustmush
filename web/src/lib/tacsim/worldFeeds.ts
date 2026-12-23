// What the World window, the Squad window and the contact ledger show of the feeds (doc 53 unit
// CL.40a), as `docs/interface/08-panel-feeds.md` describes them. The server decides what is true and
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

type Row = Record<string, unknown>;

export const UNKNOWN = "unknown";

function asRow(value: unknown): Row {
  return typeof value === "object" && value !== null && !Array.isArray(value) ? (value as Row) : {};
}

/** The rows of a list. Null when the field is null or not there: that is no empty list. */
function listOf(list: unknown): Row[] | null {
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

/** How many rows the server cut from a list. */
function leftOut(list: unknown): number {
  const { total, truncated } = asRow(list);
  return truncated === true && typeof total === "number" ? Math.max(0, total - rowsOf(list).length) : 0;
}

/** A value in words: `none` for null and for an empty text, and "unknown" for a field that is not there. */
function said(value: unknown, none = ""): string {
  if (value === null || value === "") return none;
  return typeof value === "string" || typeof value === "number" ? String(value) : UNKNOWN;
}

const numberIn = (value: unknown): number | null => (typeof value === "number" ? value : null);

/** `in_progress` as "In progress". */
function capital(word: string): string {
  return word.charAt(0).toUpperCase() + word.slice(1).replaceAll("_", " ");
}

/** How long ago `at` was. Both are seconds on one clock. */
function since(now: unknown, at: unknown): string {
  return typeof now === "number" && typeof at === "number" ? fmtDuration(now - at) : UNKNOWN;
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
  /** The reader's title in it, and "" for somebody who is no member. */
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
    title: faction["is_member"] === true ? said(membershipIn(mine, faction["name"])?.["title"] ?? "", "Member") : "",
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
  if (charter) lines.push(faction["charter_truncated"] === true ? `${charter}…` : charter);
  for (const edge of rowsOf(faction["edges"])) {
    lines.push(`${capital(said(edge["kind"]))} ${said(edge["to_faction_name"])}.`);
  }
  lines.push(...memberLines(faction["members"]));
  // Null is for somebody who may not know them.
  if (faction["voices"] === undefined) lines.push(`Voice of the faction: ${UNKNOWN}`);
  for (const voice of names(faction["voices"])) lines.push(`Voice of the faction: ${voice}`);
  if (faction["resources"] === undefined) lines.push(`Resource: ${UNKNOWN}`);
  for (const pool of rowsOf(faction["resources"])) {
    lines.push(`Resource: ${said(pool["kind"])} = ${said(pool["amount"])}`);
  }
  const mine = membershipIn(rowsOf(memberships), faction["name"]);
  if (mine) {
    const title = said(mine["title"]);
    const covert = mine["visibility"] === "covert" ? "  (covert — only you and staff know)" : "";
    lines.push(`Your membership: level ${said(mine["level"])}${title ? `, ${title}` : ""}${covert}`);
  }
  const receipts = listOf(asRow(faction["standing"])["receipts"]);
  return {
    standing: standingOf(faction["standing"]),
    lines,
    receipts:
      receipts?.map((receipt) => ({
        delta: numberIn(receipt["delta"]),
        reason: said(receipt["reason"]),
        cause: said(receipt["cause"]),
        voided: receipt["is_voided"] === true,
      })) ?? null,
  };
}

function memberLines(members: unknown): string[] {
  const rows = listOf(members);
  if (rows === null) return [`Known members: ${UNKNOWN}`];
  if (rows.length === 0) return [];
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
  return rowsOf(regions).flatMap((region) =>
    rowsOf(region["control"])
      .filter((hold) => hold["faction_name"] === faction)
      .map((hold) => `Holds ${said(region["name"])} (${said(hold["kind"])}).`),
  );
}

/** The faction's stances and those toward it, each pair of equal ones once. */
export function stanceLines(faction: string, stances: unknown): string[] {
  const rows = rowsOf(stances);
  const named = (side: unknown): boolean => {
    const { kind, name } = asRow(side);
    return kind === "faction" && name === faction;
  };
  const sameSide = (a: unknown, b: unknown): boolean =>
    asRow(a)["kind"] === asRow(b)["kind"] && asRow(a)["name"] === asRow(b)["name"];
  return rows.flatMap((stance) => {
    const mine = named(stance["from"]);
    if (!mine && !named(stance["to"])) return [];
    const mutual = rows.some(
      (other) =>
        other["stance"] === stance["stance"] &&
        sameSide(other["from"], stance["to"]) &&
        sameSide(other["to"], stance["from"]),
    );
    if (!mine && mutual) return [];
    const word = capital(said(stance["stance"]));
    const suffix = mutual ? " (mutual)" : stance["stance"] === "allied" ? " (unreciprocated)" : "";
    return mine
      ? [`Stance toward ${said(asRow(stance["to"])["name"])}: ${word}${suffix}.`]
      : [`${said(asRow(stance["from"])["name"])} stands ${word} toward it${suffix}.`];
  });
}

// ---- Territory ----------------------------------------------------------------------------------

export interface Hold {
  holder: string;
  kind: string;
  since: string;
  contestedBy: string[];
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
        contestedBy: rowsOf(hold["contested_by"]).map((rival) => said(rival["faction_name"])),
      })) ?? null;
    return {
      name: said(region["name"]),
      holds,
      contested: holds?.some((hold) => hold.contestedBy.length > 0) ?? false,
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
    price["is_on_sale"] === false ? "Exchange charter capitalization pending; paid purchases unavailable. " : "";
  return (
    `${closed}Retail tariff: Standard ${said(price["standard_text"])} / Priority ${said(price["priority_text"])} ` +
    `per ${said(price["unit_bytes"])}-byte unit per recipient copy. New traffic defaults to free Deferred.`
  );
}

export interface RelayCard {
  /** The link and its schedule. */
  title: string;
  service: string;
  serviceClass: string;
  state: string;
}

export const relayPairs = (relays: unknown): unknown => asRow(relays)["pairs"];

export function relayCards(relays: unknown): RelayCard[] {
  return rowsOf(relayPairs(relays)).map((pair) => ({
    title: `${said(pair["pair"])}: ${scheduleLine(pair["schedule"])}`,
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
  return (
    `schedule v${of("revision")}; Standard admission ${of("standard_delay_ic_secs")} IC seconds once per operator; ` +
    `Deferred admission ${of("deferred_min_ic_secs")}, window ${of("window_start_ic_secs")}..${end} / ` +
    `${of("window_period_ic_secs")}; aging ${of("aging_ic_secs")}; maximum ${of("max_bytes")} bytes; ` +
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
      age: since(frame["now_ic"], envelope["issued_ic"]),
      words:
        envelope["kind"] === "report"
          ? `Reports contact ${said(envelope["contact"]).slice(0, 12)}`
          : `"${said(envelope["player_text"])}"`,
      acknowledge: incoming && envelope["state"] === "delivered" ? gateButton(envelope, "can_acknowledge") : null,
    };
  });
}

// ---- Tickets and fines --------------------------------------------------------------------------

export interface TicketCard {
  id: string;
  title: string;
  queue: string;
  status: string;
  opener: string;
  assignee: string;
}

function ticketCard(ticket: Row): TicketCard {
  return {
    id: said(ticket["id"]),
    title: said(ticket["title"]),
    queue: said(ticket["queue"]),
    status: capital(said(ticket["status"])),
    opener: said(ticket["opener_name"]),
    assignee: said(ticket["assignee_name"], "Unassigned"),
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

export interface FineCard {
  id: string;
  /** What the feed calls it: an inspection's is a fine. A port's own comes as a charge, as a duty does. */
  kind: "Fine" | "Charge";
  amount: string;
  /** The organization that owes it, and "" for the reader's own. */
  owedBy: string;
  pay: GateButton;
}

/** The fines among the debts, and the charges, because the feed does not tell a port's fine from those. */
export function fineCards(obligations: unknown): FineCard[] {
  return rowsOf(obligations)
    .filter((debt) => debt["role"] === "debtor" && (debt["cause"] === "fine" || debt["cause"] === "charge"))
    .map((debt) => {
      const amount = said(debt["amount_text"]);
      const pay = gateButton(debt, "can_pay");
      return {
        id: said(debt["id"]),
        kind: debt["cause"] === "fine" ? "Fine" : "Charge",
        amount,
        owedBy: debt["is_personal"] === false ? said(debt["organization_name"], "an organization") : "",
        // Nobody pays what they were not told (Q-53-7).
        pay: amount === UNKNOWN ? { ...pay, disabled: true } : pay,
      };
    });
}

// ---- The scene ----------------------------------------------------------------------------------

export interface SceneCard {
  title: string;
  status: string;
  paused: boolean;
  turn: string;
  /** Why it is paused and what is asked of the one whose turn it is. */
  notes: string[];
  participants: { name: string; isCurrentTurn: boolean }[];
  /** How many gave which answer, and for the facilitator who did. */
  consent: string[];
}

/** The last frame of a scene goes to everybody who was in it, and then there is none to act in. */
export const sceneIsOver = (scene: unknown): boolean => asRow(scene)["status"] === "closed";

/**
 * What somebody reads who is in no scene. `glance` is the scene that the room shows to everybody who
 * looks, and `last` is the reader's own that is over.
 */
export function noSceneLine(glance: unknown, last: unknown): string {
  const id = asRow(glance)["id"];
  return id === undefined || id === asRow(last)["id"]
    ? "No active timestop scene in this room. Freeze the room into structured turn order to coordinate a scene."
    : "A scene ran in this room when you last looked, and you are not in it.";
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
    notes.push(`(paused: ${UNKNOWN})`);
  }
  const nudge = numberIn(frame["nudge_after_s"]);
  if (nudge !== null) {
    notes.push(`Nudge: the current actor is asked to pass or hold after ${Math.floor(nudge / 60)} min on their turn.`);
  }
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
