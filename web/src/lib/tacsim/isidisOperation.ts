// What the World window shows of the Isidis operation (doc 53 unit CL.60), from `isidis_operation` of `port.network`,
// as `docs/interface/08-panel-feeds.md` describes it. The server decides what a player may do. A field that is not
// there reads as "unknown", never as zero or "no". The twins are `TacSimIsidisOperation.cs` and the terminal's
// `world_desk/isidis.rs`.

import { fmtDuration } from "../render";
import { gateButton, type GateButton } from "../stores/portFeeds.svelte";
import { unreadLine, type Act } from "./squadFeeds";
import { IC_RATE } from "./trade";
import { asRow, cutLine, emptyLine, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

export const OPERATION_SECTION = "isidis_operation";

const IC_DAY = 86_400;

/** The button of a job or of the bid. It spends or binds, so it takes a second press, which says what it does. */
export interface WorkAct extends Act {
  readonly names: string;
}

export interface WorkCard {
  key: string;
  title: string;
  pay: string;
  /** What it is, on what terms, and where to take it. */
  detail: string;
  acts: WorkAct[];
}

export interface OperationClock {
  title: string;
  side: string;
  /** Null when the server did not say. */
  filled: number | null;
  segments: number | null;
}

export interface OperationCard {
  title: string;
  phase: string;
  /** In its notice or in its window. One that is decided stays here for months. */
  isActive: boolean;
  /** Who declared it against whom, when, the stake, and how it is decided. */
  lines: string[];
  farm: { good: string; level: number | null; target: number | null };
  /** Null when the server did not say. */
  clocks: OperationClock[] | null;
  /** Null while there is no work: the operation is not active. */
  work: WorkCard[] | null;
  /** That no job is posted, or that there can be more than the list has. "" for a whole list. */
  workNote: string;
  holder: string;
  past: string[];
}

const PHASES: Record<string, string> = { notice: "Notice", open: "Open", settling: "Settling", decided: "Decided" };

const RESULTS: Record<string, string> = {
  republic: "the Republic won, and assumed the Concession's administration",
  freeport: "the Freeport held the Concession",
  none: "it ended with no change at Isidis",
};

const resultOf = (outcome: unknown): string => RESULTS[said(outcome, UNKNOWN)] ?? `the result is ${UNKNOWN}`;

const SIDES: Record<string, string> = { republic: "the Republic", freeport: "the Freeport" };

/** `a`, `a and b`, `a, b and c`. */
const inWords = (names: readonly string[]): string =>
  names.length > 1 ? `${names.slice(0, -1).join(", ")} and ${names.at(-1)}` : (names[0] ?? UNKNOWN);

/** A length of time by the IC clock. */
const span = (seconds: number): string => `${fmtDuration(seconds)} (IC)`;

/** `declared 3d ago (IC)`. */
function ago(now: unknown, at: unknown): string {
  return typeof now === "number" && typeof at === "number" ? `${fmtDuration(now - at)} ago (IC)` : `at an ${UNKNOWN} time`;
}

/** When a moment of the IC clock comes, by that clock and by the player's own. */
function ahead(now: unknown, at: unknown): string {
  if (typeof now !== "number" || typeof at !== "number") return `at an ${UNKNOWN} time`;
  const left = at - now;
  if (left <= 0) return "now";
  const hours = Math.floor(left / IC_RATE / 3_600);
  return `in ${span(left)}, ${hours < 1 ? "less than one real hour" : `about ${hours} real ${hours === 1 ? "hour" : "hours"}`}`;
}

function whenLine(operation: Row, now: unknown): string {
  switch (operation["phase"]) {
    case "notice":
      return `The window opens ${ahead(now, operation["opens_ic"])}, and closes ${ahead(now, operation["closes_ic"])}.`;
    case "open":
      return `The window is open. It closes ${ahead(now, operation["closes_ic"])}.`;
    case "settling":
      return "The window is closed, and the result is not settled yet.";
    case "decided":
      return `Decided: ${resultOf(operation["outcome"])}.`;
    default:
      return `Where it stands: ${UNKNOWN}`;
  }
}

function farmLine(farm: Row, now: unknown): string {
  const rule =
    `How it is decided: the Freeport holds if Occator's tank farm at Isidis has at least ${said(farm["target_t"])} t of ` +
    `${said(farm["good_label"])} when the window closes.`;
  if (farm["level_t"] === null) return `${rule} It has not been read yet.`;
  const [day, today] = [numberIn(farm["read_ic_day"]), numberIn(now)];
  const days = day === null || today === null ? null : Math.max(0, Math.floor(today / IC_DAY) - day);
  const since =
    days === null ? `on an ${UNKNOWN} day` : days === 0 ? "today (IC)" : `${days} IC ${days === 1 ? "day" : "days"} ago`;
  return `${rule} The last reading is ${said(farm["level_t"])} t, first read ${since}.`;
}

function holderLine(holder: unknown, now: unknown): string {
  if (holder === null) return "Isidis now: nobody administers the Concession.";
  if (holder === undefined) return `Isidis now: ${UNKNOWN}`;
  const { side, since_ic: since, terms_text: terms } = asRow(holder);
  const who = SIDES[said(side)] ?? UNKNOWN;
  const long =
    since === null ? "" : typeof since === "number" && typeof now === "number" ? `, for ${span(now - since)}` : `, since an ${UNKNOWN} time`;
  return `Isidis now: ${who} administers the Concession${long}. ${said(terms)}`;
}

/** The section in the words of the window. `frame` is the whole answer, for its clock. */
export function operationCard(section: unknown, frame: Row): OperationCard {
  const { operation, stake_text: stake, tank_farm: farm, clocks, holder, past } = asRow(section);
  const now = frame["now_ic"];
  const op = asRow(operation);
  const isActive = op["phase"] === "notice" || op["phase"] === "open";
  const over = operation === null || op["phase"] === "settling" || op["phase"] === "decided";
  const lines: string[] = [];
  if (operation === null) {
    lines.push("When the Concession Review fills, the Republic declares one.");
  } else if (operation !== undefined) {
    const defenders = Array.isArray(op["defenders"]) ? op["defenders"].map((who) => said(asRow(who)["name"])) : [];
    lines.push(
      `${said(asRow(op["declarer"])["name"])}, for the Republic, against ${inWords(defenders)}, for the Freeport, defending.`,
      `${op["declared_ic"] === null ? "" : `Declared ${ago(now, op["declared_ic"])}. `}${whenLine(op, now)}`,
      `The stake: ${said(stake)}`,
    );
  }
  lines.push(farmLine(asRow(farm), now));
  return {
    title:
      operation === null
        ? "No operation is declared at Isidis"
        : `Operation ${operation === undefined ? UNKNOWN : `#${said(op["id"])}`}`,
    phase: operation === null ? "None" : (PHASES[said(op["phase"])] ?? UNKNOWN),
    isActive,
    lines,
    farm: {
      good: said(asRow(farm)["good_label"]),
      level: numberIn(asRow(farm)["level_t"]),
      target: numberIn(asRow(farm)["target_t"]),
    },
    clocks:
      listOf(clocks)?.map((clock) => ({
        title: said(clock["title"]),
        side: SIDES[said(clock["side"])] ?? UNKNOWN,
        filled: numberIn(clock["filled"]),
        segments: numberIn(clock["segments"]),
      })) ?? null,
    work: over ? null : workCards(asRow(section)),
    workNote: over ? "" : workNote(asRow(section)),
    holder: holderLine(holder, now),
    past: pastLines(past, now),
  };
}

function pastLines(past: unknown, now: unknown): string[] {
  const rows = listOf(past);
  if (rows === null) return [emptyLine(past, "")];
  return rows.map((row) => `Operation #${said(row["id"])}, declared ${ago(now, row["declared_ic"])}: ${resultOf(row["outcome"])}.`);
}

/** The server moves an operation on once a minute, so the answer is new one minute after the time. */
const MOVED_ON_SECS = 60;

/** The real seconds until the window has opened or closed, or null when neither is ahead: no hint tells of that. */
export function nextOperationTime(section: unknown, frame: Row): number | null {
  const operation = asRow(asRow(section)["operation"]);
  const now = numberIn(frame["now_ic"]);
  const left = [operation["opens_ic"], operation["closes_ic"]].flatMap((at) =>
    typeof at === "number" && now !== null && at > now ? [(at - now) / IC_RATE + MOVED_ON_SECS] : [],
  );
  return left.length > 0 ? Math.min(...left) : null;
}

// ---- The work for it ----------------------------------------------------------------------------

const UNPRICED = "The server did not say all of its terms.";

/** A press that is off for `reason`. */
const off = (label: string, reason: string | null): WorkAct => ({
  offered: true, disabled: true, reason, label, command: null, names: "",
});

/** `complete` says that the player reads every figure that they agree to (Q-53-7). */
function workAct(label: string, gate: GateButton, command: string | null, names: string, complete: boolean): WorkAct {
  if (gate.disabled) return { ...off(label, gate.reason), offered: gate.offered };
  if (command === null) return off(label, "The server did not say which one it is.");
  return complete ? { ...gate, label, command, names } : off(label, UNPRICED);
}

function workCards(section: Row): WorkCard[] {
  const jobs = (listOf(section["work"]) ?? []).map(jobCard);
  const bid = section["bid"];
  return bid === null ? jobs : [...jobs, bidCard(asRow(bid))];
}

function workNote(section: Row): string {
  const work = section["work"];
  const empty = section["bid"] === null ? "No job is posted for it now." : "";
  const note = unreadLine(work) || (listOf(work)?.length ? "" : emptyLine(work, empty));
  return [note, cutLine(work)].filter(Boolean).join(" ");
}

function jobCard(row: Row): WorkCard {
  const kind = row["kind"];
  const job = said(row["job"]);
  const number = /^\d+$/.test(job) ? job : null;
  const term = asRow(row["term"]);
  const days = term["kind"] === "from_acceptance" ? numberIn(term["term_ic_secs"]) : null;
  const within = days === null ? `term: ${UNKNOWN}` : `within ${span(days)} of taking it`;
  const bond = row["bond_text"] === null ? "no bond" : `a bond of ${said(row["bond_text"])}`;
  const pay = said(row["pay_text"]);
  const complete = typeof row["pay_text"] === "string" && row["bond_text"] !== undefined && days !== null;
  const gate = gateButton(row, "can_take");
  const names = (what: string): string => `takes ${what} for ${pay}, with ${bond}, to be done ${within}`;
  const port = said(row["port_name"]);
  const base = { key: `${said(kind)} ${job}`, pay };
  if (kind === "haul") {
    const haul = asRow(row["haul"]);
    const to = said(asRow(haul["to"])["port_name"]);
    const load = `${said(haul["qty"])} t of ${said(haul["good_label"])}`;
    return {
      ...base,
      title: `Haul #${job}`,
      detail: `Carry ${load} from ${said(asRow(haul["from"])["port_name"])} to ${to}, with ${bond}, ${within}. Take it at ${port}.`,
      acts: [workAct("Accept", gate, number && `+haul/accept ${number} go`, names(`haul #${job}`), complete)],
    };
  }
  // The `subject` of an escort names a wrong ship while nobody has taken its haul, so it is not shown.
  const escort = asRow(row["escort"]);
  const { from, to } = asRow(escort["journey"]);
  const whom = said(escort["hull_name"], "whoever takes the haul");
  const ships = listOf(escort["with"]) ?? [];
  const withShip = (ship: Row): WorkAct => {
    const hull = said(ship["hull_id"]);
    const command = number && /^#\d+$/.test(hull) ? `+escort/accept ${number} with=${hull} go` : null;
    const name = said(ship["hull_name"]);
    return workAct(`Accept with ${name}`, gateButton(ship, "can_take"), command, names(`escort #${job} with ${name}`), complete);
  };
  return {
    ...base,
    title: `Escort #${job}`,
    detail:
      `Guard ${whom} on the passage from ${said(asRow(from)["port_name"])} to ${said(asRow(to)["port_name"])}, ` +
      `with ${bond}, ${within}. It is posted at ${port}.`,
    acts: gate.disabled || ships.length === 0 ? [workAct("Accept", gate, null, "", complete)] : ships.map(withShip),
  };
}

function bidCard(bid: Row): WorkCard {
  const listing = said(bid["listing_id"]);
  const good = said(bid["good_label"]);
  const price = `${said(bid["unit_price_text"])} a tonne`;
  const most = `${said(bid["remaining"])} t`;
  const port = said(bid["port_name"]);
  const complete = typeof bid["unit_price_text"] === "string" && typeof bid["remaining"] === "number";
  return {
    key: `bid ${listing}`,
    title: `The Republic's bid #${listing}`,
    pay: price,
    detail: `${said(asRow(bid["buyer"])["name"])} buys up to ${most} of ${good}. Sell into it at ${port}.`,
    acts: [
      workAct(
        "Sell All",
        gateButton(bid, "can_sell"),
        /^\d+$/.test(listing) ? `+market/sell ${listing}=all` : null,
        `sells all the ${good} that you hold there into the bid, ${most} at most, for ${price}`,
        complete,
      ),
    ],
  };
}
