// Jobs, crew, passengers and salvage (doc 53 unit CL.37): what `port.jobs`, `passengers` of `port.fleet`, and `salvage`
// and `used_hulls` of `port.operations` say, and what the player may do there, as `docs/interface/08-panel-feeds.md`
// describes it. The twin is `jobs.rs` of the terminal. Both make the same rows with the same words, and
// `fixtures/jobs_desk_words.json` holds them to that. Unity's tab has pages and words of its own. The rules are those of
// `bayDesk.ts`.

import { gateButton, type FeedParams, type GateButton } from "../stores/portFeeds.svelte";
import { act, type BayAct, type BayGroup, type BayLine, deed, icTime, line, price, priced } from "./bayDesk";
import { asRow, cutLine, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

export const JOBS_FEED = "port.jobs";
export const FLEET_FEED = "port.fleet";

/** The board of a port, "" for the one where the player stands, with the jobs of one kind, "" for all. */
export const boardOf = (venue: string, kind: string): FeedParams => ({ ...(venue ? { venue } : {}), ...(kind ? { kind } : {}) });

/** A page to somebody. The press writes its first words in the input line, and the player says the rest. */
export const isPageTo = (command: string): boolean => command.startsWith("page ");

/** Whether a card's command only prints what the Jobs & Crew tab shows. The press opens the tab in its place. */
export const opensJobs = (command: string): boolean => ["+passage", "+salvage", "+sortie/crew", "+survey"].includes(command);

const DAY = 86_400;
const CUT_RECORD = "A record cannot be read, so there can be more.";
const OPEN: GateButton = { offered: true, disabled: false, reason: null };
const portOf = (row: unknown): string => said(asRow(row)["port_name"], UNKNOWN);
const nameOf = (row: unknown): string => said(asRow(row)["name"], UNKNOWN);
const capital = (words: string): string => words.charAt(0).toUpperCase() + words.slice(1);
/** The words in a plain array, null when it is not there. */
const wordsIn = (list: unknown): string[] | null => (Array.isArray(list) ? list.map((word) => said(word)) : null);

/** A time of the IC clock in whole days, or in hours when it is less than one. */
export function icSpan(secs: number | null): string {
  if (secs !== null && secs < DAY) return icTime(Math.max(0, Math.floor(secs / 3_600)), "hour");
  return icTime(secs === null ? null : Math.floor(secs / DAY), "day");
}

/** How long it is from `now` to `at`, both on one clock. */
export function until(at: unknown, now: unknown): number | null {
  const [end, from] = [numberIn(at), numberIn(now)];
  return end === null || from === null ? null : end - from;
}

/** What a list says beside its rows: that it is empty, was not read whole, or was cut. */
export function notesOf(list: unknown, empty: string): BayLine[] {
  const rows = listOf(list);
  if (rows === null) return [line("What is in this list is unknown.")];
  const unread = asRow(list)["record_unreadable"] === true;
  const notes = unread ? [line(CUT_RECORD, true)] : rows.length === 0 ? [line(empty)] : [];
  const cut = cutLine(list);
  return cut ? [...notes, line(cut)] : notes;
}

/** A group for each row of a list, and one for its notes. */
function groupsOf(title: string, list: unknown, empty: string, groupOf: (row: Row) => BayGroup): BayGroup[] {
  const notes = notesOf(list, empty);
  const groups = (listOf(list) ?? []).map(groupOf);
  return notes.length > 0 ? [{ title, lines: notes }, ...groups] : groups;
}

// ---- A job --------------------------------------------------------------------------------------

const KINDS: Readonly<Record<string, string>> = {
  haul: "Haul",
  escort: "Escort",
  survey: "Survey",
  retrieval: "Retrieval",
  passage: "Passage",
  crew: "Crew",
};

const aboutOf = (row: Row): Row => asRow(row[said(row["kind"])]);

/** `a rating for mining, technician` */
function skills(row: Row): string {
  const rank = row["rank"] === "rating" ? "a rating" : row["rank"] === "officer" ? "an officer" : `of rank ${said(row["rank"], UNKNOWN)}`;
  const duties = wordsIn(row["duties"]);
  return `${rank} for ${duties === null ? "unknown duties" : duties.length === 0 ? "no duty" : duties.join(", ")}`;
}

/** What a job is about, in a few words. */
function matter(row: Row): string {
  const about = aboutOf(row);
  switch (row["kind"]) {
    case "haul":
      return `${said(about["qty"])} of ${said(about["good_label"])} to ${portOf(about["to"])}`;
    case "escort": {
      const whom = said(about["hull_name"], "whoever takes the haul");
      const way = asRow(about["journey"]);
      if (way["kind"] === "passage") return `${whom} from ${portOf(way["from"])} to ${portOf(way["to"])}`;
      return way["kind"] === "field" ? `${whom} in the field at ${portOf(way)}` : `${whom} on an unknown journey`;
    }
    case "survey":
      return `block ${said(about["block"])} of ${portOf(about)}`;
    case "retrieval":
      return `${said(about["hull_name"])} to ${portOf(about["to"])}`;
    case "passage":
      return `${nameOf(about["traveler"])} to ${portOf(about["to"])}`;
    case "crew":
      return `${nameOf(about["person"])}, ${skills(about)}`;
    default:
      return said(row["subject"], UNKNOWN);
  }
}

/** `Haul 19: 3 of metal concentrate to Stickney Yards` */
export const jobTitle = (row: Row): string => `${KINDS[said(row["kind"])] ?? "Job"} ${said(row["job"])}: ${matter(row)}`;

/** The goods, the pockets, or where the hull lies. */
function details(row: Row): BayLine[] {
  const about = aboutOf(row);
  if (row["kind"] === "haul") {
    return [line(`They load at ${portOf(about["from"])}: ${said(about["mass_kg"], UNKNOWN)} kg and ${said(about["volume_l"], UNKNOWN)} L.`)];
  }
  if (row["kind"] === "survey") {
    const done = "pockets_done" in about ? `${said(about["pockets_done"])} of ` : "";
    return [line(`${done}${said(about["pocket_count"])} pockets to sound${done ? " are done" : ""}.`)];
  }
  if (row["kind"] !== "retrieval") return [];
  if (about["lies"] === null) return [line("Where she lies is not told any more.")];
  const lies = asRow(about["lies"]);
  if (lies["kind"] === "site") return [line(`She lies at ${portOf(lies)}.`)];
  if (lies["kind"] === "aboard") return [line(`She lies aboard ${said(lies["carrier_name"])}.`)];
  return [line(lies["kind"] === "elsewhere" ? "She lies elsewhere." : "Where she lies is unknown.")];
}

function pays(row: Row): string {
  const daily = asRow(row["term"])["kind"] === "daily" ? " an IC day" : "";
  const perTonne = numberIn(aboutOf(row)["pay_per_tonne_minor"]);
  const rate = perTonne === null ? "" : `, ${(perTonne / 100).toFixed(2)}cr a tonne`;
  const talk = row["is_negotiable"] === true ? ", to be agreed" : "";
  const bond = row["bond_minor"] === null ? "" : ` The bond is ${price(row, "bond", false)}.`;
  return `${row["side"] === "offered" ? "Asks" : "Pays"} ${price(row, "pay", false)}${daily}${rate}${talk}.${bond}`;
}

// ---- The board ----------------------------------------------------------------------------------

function portAtEnd(row: Row): unknown {
  const about = aboutOf(row);
  return asRow(about["journey"])["to"] ?? about["to"];
}

/** Where a job ends, by the word of its port, or "" for one without an end. */
function endOf(row: Row): string {
  const venue = asRow(portAtEnd(row))["venue"];
  return typeof venue === "string" ? venue : "";
}

/**
 * **The board of a port.** The server sorts it: what the player can take, then by the time left. `route` is the port that they plan for, which the server
 * does not know: its jobs come first. `nowIc` is that of the answer.
 */
export function boardDesk(board: unknown, nowIc: unknown, route = ""): BayGroup[] {
  const whose = asRow(board);
  const title = whose["port_name"] === null && whose["venue"] === null ? "Jobs" : `Jobs at ${said(whose["port_name"], said(whose["venue"]))}`;
  if (whose["venue"] === null) return [{ title, lines: [line("You are not at a market. Choose whose board to read.")] }];
  const rows = listOf(board);
  const notes = rows === null || rows.length === 0 || whose["record_unreadable"] === true ? notesOf({ ...whose, truncated: false }, "No job is posted here.") : [];
  if (whose["more_posted"] === true) notes.push(line(`The first ${rows?.length ?? 0} are shown, and more are posted.`));
  const onRoute = (row: Row): boolean => route !== "" && endOf(row) === route;
  const jobs = [...(rows ?? []).filter(onRoute), ...(rows ?? []).filter((row) => !onRoute(row))];
  const groups = jobs.map((row) => ({ title: jobTitle(row), lines: postedLines(row, nowIc, onRoute(row)) }));
  return notes.length > 0 ? [{ title, lines: notes }, ...groups] : groups;
}

function postedLines(row: Row, nowIc: unknown, onRoute: boolean): BayLine[] {
  const text = `${pays(row)}${termOf(row, nowIc)} Posted by ${nameOf(row["poster"])}.`;
  const lines = [line(text, false, row["kind"] === "escort" ? null : takes(row)), ...details(row)];
  if (onRoute) lines.push(line("It ends at the port that is set on the Sailing tab."));
  if (typeof row["for_operation"] === "number") lines.push(line("It is work for the Isidis operation."));
  return row["kind"] === "escort" ? [...lines, ...guards(row)] : lines;
}

function termOf(row: Row, nowIc: unknown): string {
  const term = asRow(row["term"]);
  switch (term["kind"]) {
    case "from_acceptance":
      return ` It must be done within ${icSpan(numberIn(term["term_ic_secs"]))} of taking it.`;
    case "by":
      return ` It must be done within ${icSpan(until(term["deadline_ic"], nowIc))}.`;
    case "on_performance":
      return " It is paid when it is done.";
    case "daily":
      return "";
    default:
      return " When it must be done is unknown.";
  }
}

const TAKES: Readonly<Record<string, string>> = { haul: "+haul/accept", escort: "+escort/accept", survey: "+survey/accept", retrieval: "+salvage/accept" };

/** The act that takes a job, begins the talk about a fare, or writes to somebody who offers to work. */
function takes(row: Row): BayAct | null {
  const job = said(row["job"]);
  if (row["kind"] === "crew") {
    const who = nameOf(row["poster"]);
    return who === UNKNOWN ? null : act("Page", `Write a page to ${who}`, `page ${who}=`, OPEN, false);
  }
  if (row["kind"] === "passage") {
    return act("Ask Fare", `Ask ${nameOf(aboutOf(row)["traveler"])} what they pay`, `+passage/offer ${job}`, gateButton(row, "can_take"), false);
  }
  const verb = TAKES[said(row["kind"])];
  return verb === undefined ? null : taking(row, gateButton(row, "can_take"), "", `${verb} ${job} go`);
}

/** Taking a job, with what it pays and what the player leaves for it. */
function taking(row: Row, open: GateButton, how: string, command: string): BayAct {
  const pay = price(row, "pay", false);
  const bond = row["bond_minor"] === null ? null : price(row, "bond", false);
  const gate = priced(priced(open, pay), bond ?? pay);
  const costs = bond === null ? "" : `, and leave a bond of ${bond}`;
  return act("Take", deed(`Take ${said(row["kind"])} ${said(row["job"])}${how}`, ` for ${pay}${costs}`, gate), command, gate);
}

/** The ships and rigs that the player could guard her with. */
function guards(row: Row): BayLine[] {
  const rows = listOf(aboutOf(row)["with"]);
  if (rows === null) return [line("Which of your ships and rigs can guard her is unknown.")];
  if (rows.length === 0) return [line(gateButton(row, "can_take").reason ?? "You have nothing that can guard her.", true)];
  return rows.map((guard) => {
    const name = `${said(guard["hull_name"])} (${said(guard["hull_id"])})`;
    const command = `${TAKES["escort"]} ${said(row["job"])} with=${said(guard["hull_id"])} go`;
    return line(`Guard with ${name}`, false, taking(row, gateButton(guard, "can_take"), ` with ${name}`, command));
  });
}

// ---- The player's own jobs ----------------------------------------------------------------------

/** The jobs that the player posted or took. `nowIc` is that of the answer. */
export function workDesk(work: unknown, nowIc: unknown): BayGroup[] {
  return groupsOf("Your work", work, "You have no job under way.", (row) => ({ title: jobTitle(row), lines: workLines(row, nowIc) }));
}

/** Whether the player has this part in a job. While their parts are unknown, the gate alone decides. */
function plays(row: Row, role: "poster" | "taker"): boolean {
  return wordsIn(row["roles"])?.includes(role) ?? true;
}

function workLines(row: Row, nowIc: unknown): BayLine[] {
  const stage = until(row["deadline_ic"], nowIc);
  const waits = row["taker"] === null;
  const over = stage !== null && stage <= 0;
  const left =
    row["deadline_ic"] === null ? "" : over ? " Its time is over." : waits ? ` It waits ${icSpan(stage)} more for a taker.` : ` ${icSpan(stage)} left.`;
  const stands = line(`${parties(row)} Stage: ${said(row["stage_text"], UNKNOWN)}.${left}`, over, delivery(row));
  return [stands, line(pays(row), false, withdrawal(row)), ...details(row)];
}

/** `Shipper posted it, and you took it.` An organization's part is told by its name. */
function parties(row: Row): string {
  const roles = wordsIn(row["roles"]) ?? [];
  const who = (role: string): string => {
    const party = asRow(row[role]);
    return roles.includes(role) && party["kind"] !== "organization" ? "you" : nameOf(party);
  };
  return `${capital(who("poster"))} posted it, and ${row["taker"] === null ? "nobody has taken it yet" : `${who("taker")} took it`}.`;
}

/** Handing the goods over is the taker's alone. Whoever posted the haul has no such act (B-251). */
function delivery(row: Row): BayAct | null {
  if (row["kind"] !== "haul" || !plays(row, "taker")) return null;
  const job = said(row["job"]);
  return act("Deliver", `Deliver haul ${job} at ${portOf(aboutOf(row)["to"])}`, `+haul/deliver ${job} go`, gateButton(row, "can_deliver"), false);
}

function withdrawal(row: Row): BayAct | null {
  const job = said(row["job"]);
  const gate = gateButton(row, "can_withdraw");
  if (row["kind"] === "survey") {
    return act("Give Up", `Give up survey ${job}, and its pay goes back to ${nameOf(row["poster"])}`, `+survey/cancel ${job} go`, gate);
  }
  if ((row["kind"] !== "haul" && row["kind"] !== "escort") || !plays(row, "poster")) return null;
  return act("Withdraw", `Withdraw ${said(row["kind"])} ${job}, and its pay comes back`, `+${said(row["kind"])}/withdraw ${job} go`, gate);
}

// ---- Crew ---------------------------------------------------------------------------------------

/** What somebody earns, or null when the port has nobody to pay it to. */
export const wageOf = (row: Row): string | null =>
  row["payee"] === null || row["daily_wage_minor"] === null ? null : `${price(row, "daily_wage", false)} an IC day`;

/** The people for hire in the room where the player stands. */
export function forHireDesk(people: unknown): BayGroup {
  const lines = (listOf(people) ?? []).map((row) => {
    const name = nameOf(row["person"]);
    const wage = wageOf(row);
    const text = `${name}, ${skills(row)}: ${wage === null ? "no wage" : `${wage}, paid to ${nameOf(row["payee"])}`}`;
    const terms = said(row["terms_hash"], UNKNOWN);
    let gate = gateButton(row, "can_hire");
    if (wage !== null) gate = priced(gate, price(row, "daily_wage", false));
    if (!gate.disabled && terms === UNKNOWN) gate = { offered: true, disabled: true, reason: "The server did not send the terms." };
    const names = deed(`Hire ${name}`, wage === null ? " for no wage" : ` for ${wage}`, gate);
    return line(text, false, act("Hire", names, `+sortie/hire ${said(asRow(row["person"])["id"])}=${terms}`, gate));
  });
  return { title: "For hire in this room", lines: [...notesOf(people, "Nobody here is for hire."), ...lines] };
}

/** The people whom the player has hired. */
export function crewDesk(crew: unknown): BayGroup[] {
  return groupsOf("Your crew", crew, "You have hired nobody.", (row) => {
    const person = asRow(row["person"]);
    const id = said(person["id"]);
    return { title: `${nameOf(person)} (${id})`, lines: hireLines(row, nameOf(person), id) };
  });
}

function hireLines(row: Row, name: string, id: string): BayLine[] {
  const wage = wageOf(row);
  const arrears = price(row, "arrears", false);
  const owes = row["arrears_minor"] !== 0;
  const owed = !owes ? "" : arrears === UNKNOWN ? " Whether you owe any is unknown." : ` You owe ${arrears} of wages.`;
  const pay = wage === null ? "No wage is charged." : `The wage is ${wage}, paid to ${nameOf(row["payee"])}.`;
  const where = asRow(row["location"]);
  return [
    line(`${capital(skills(row))}, hired at ${portOf(row["hired_in"])}.`),
    line(`${pay}${owed}`, owes, act("Discharge", `End the hire of ${name} and settle the last wage`, `+sortie/discharge ${id}`, gateButton(row, "can_discharge"))),
    line(`Now ${placeOf(where)}.`, where["kind"] === "captured"),
    line("A place aboard your ship", false, act("Board", `Call ${name} aboard your ship`, `+sortie/board ${id}`, gateButton(row, "can_board"), false)),
    line("The way out of a unit", false, act("Unseat", `Ask ${name} to leave the unit`, `+sortie/unseat ${id}`, gateButton(row, "can_unseat"), false)),
  ];
}

function placeOf(where: Row): string {
  switch (where["kind"]) {
    case "port":
      return `in port at ${portOf(where)}`;
    case "ship":
      return `aboard ${said(where["hull_name"])} (${said(where["hull_id"])})`;
    case "unit":
      return `in ${said(where["unit_name"])} (${said(where["unit_id"])})`;
    case "captured":
      return "captured";
    case "elsewhere":
      return "elsewhere";
    default:
      return "in a place that is unknown";
  }
}

// ---- Passengers ---------------------------------------------------------------------------------

const PHASES: Readonly<Record<string, string>> = { booked: "Booked on", aboard: "Aboard", delivered: "Arrived on", canceled: "Canceled on" };

/** The passages that the player agreed on as a captain. */
export function passengersDesk(passengers: unknown): BayGroup[] {
  return groupsOf("Your passengers", passengers, "You have agreed on no passage.", (row) => {
    const name = said(row["npc_name"]);
    const npc = said(row["npc_id"]);
    const { phase } = row;
    const booked = phase === "booked";
    const live = booked || phase === "aboard";
    const left = live ? ` ${icSpan(numberIn(row["remaining_deadline_ic_secs"]))} left.` : "";
    const ship = `${PHASES[said(phase)] ?? `${capital(said(phase, UNKNOWN))}:`} ${said(row["hull_name"])} (${said(row["hull_id"])}), from ${portOf(row["from"])}.`;
    const board = act("Invite Aboard", `Invite ${name} aboard`, `+passage/board ${npc}`, gateButton(row, "can_board"), false);
    const cancel = act("Cancel", `Cancel the passage of ${name}, and the fare goes back to them`, `+passage/cancel ${npc}`, gateButton(row, "can_cancel"));
    return {
      title: `${name} to ${portOf(row["to"])}`,
      lines: [
        line(`${ship}${left}`, false, booked ? board : null),
        line(`The fare is ${price(row, "fare", false)}, ${fareState(row)}.`, false, live ? cancel : null),
      ],
    };
  });
}

function fareState(row: Row): string {
  if (row["phase"] === "canceled") return "and it goes back";
  if (row["paid"] === true) return "and it is paid";
  if (row["fare_reserved"] === true) return "held until they arrive";
  return row["fare_reserved"] === false ? "and it is not held yet" : "and whether it is held is unknown";
}

// ---- Salvage ------------------------------------------------------------------------------------

const PARTS: Readonly<Record<string, string>> = {
  custodian: "you hold her",
  title: "you answer for the title that she had",
  landholder: "she lay on your block",
  evidence: "you hold evidence of the recovery",
};

/** The salvaged hulls that the player has a part in. `nowUtc` is that of the answer. */
export function salvageDesk(salvage: unknown, nowUtc: unknown): BayGroup[] {
  return groupsOf("Salvage claims", asRow(salvage)["custody"], "You have a part in no salvage claim.", (row) => ({
    title: `${said(row["hull_name"])} (${said(row["hull_id"])})`,
    lines: custodyLines(row, nowUtc),
  }));
}

function custodyLines(row: Row, nowUtc: unknown): BayLine[] {
  const id = said(row["hull_id"]);
  const roles = wordsIn(row["roles"]);
  const part = roles === null ? "unknown" : roles.length === 0 ? "you were told of the claim" : roles.map((role) => PARTS[role] ?? role).join(", ");
  const carrier = said(row["carrier_name"]);
  const place = row["in_space"] === true ? `She is in space with ${carrier}.` : `${carrier} brought her to ${portOf(row)}.`;
  const file = act("File Claim", `File your claim on ${said(row["hull_name"])}`, `+salvage/claim ${id} go`, gateButton(row, "can_file"));
  const contest = act("Contest", `Contest the claim on ${said(row["hull_name"])}`, `+salvage/contest ${id} go`, gateButton(row, "can_contest"));
  // One of the two gates is null for everybody.
  const does = file.gate.offered ? [line(claimOf(row, nowUtc), false, file)] : [line(claimOf(row, nowUtc), false, contest)];
  return [line(`Your part: ${part}.`), line(place), ...does];
}

function claimOf(row: Row, nowUtc: unknown): string {
  if (row["claim_status"] === "owed") return "No claim on her is filed yet.";
  if (row["claim_status"] !== "filed") return "Whether a claim on her is filed is unknown.";
  const contests = said(row["claim_contest_count"], UNKNOWN);
  const ends = until(row["claim_window_ends_utc"], nowUtc);
  const window =
    row["claim_window_paused"] === true
      ? "The time to contest it is paused"
      : row["claim_window_ends_utc"] === null || (ends !== null && ends <= 0)
        ? "The time to contest it is over"
        : `It can be contested for ${realSpan(ends)} more`;
  return `The claim is filed, contract #${said(row["claim_contract_id"])}. ${window}. Contests: ${contests}.`;
}

/** A time of the real clock. */
function realSpan(secs: number | null): string {
  if (secs === null) return "an unknown time";
  const [count, unit] = secs >= DAY ? [Math.floor(secs / DAY), "day"] : secs >= 3_600 ? [Math.floor(secs / 3_600), "hour"] : [Math.ceil(secs / 60), "minute"];
  return `${count} ${unit}${count === 1 ? "" : "s"}`;
}

/** What the recovery houses have restored and sell. */
export function usedHullsDesk(hulls: unknown): BayGroup {
  const lines = (listOf(hulls) ?? []).map((row) => {
    const name = `${said(row["hull_name"])} (${said(row["hull_id"])})`;
    const cost = price(row, "price", false);
    const gate = priced(gateButton(row, "can_buy"), cost);
    const buy = act("Buy", deed(`Buy ${name}`, ` from ${said(row["house_name"])} for ${cost}`, gate), `+salvage/buy ${said(row["hull_id"])} go`, gate);
    return line(`${name}, ${said(row["class"])}, at ${portOf(row)}: ${cost} from ${said(row["house_name"])}`, false, buy);
  });
  return { title: "Restored hulls for sale", lines: [...notesOf(hulls, "No recovery house has a hull for sale."), ...lines] };
}

/** The ports where the player's jobs end, to plan a voyage to: the word of each and its name. */
export function voyagesOf(work: unknown): { venue: string; name: string }[] {
  const ends = (listOf(work) ?? []).filter((row) => endOf(row) !== "" && plays(row, "taker"));
  const names = new Map(ends.map((row) => [endOf(row), said(asRow(portAtEnd(row))["port_name"], endOf(row))]));
  return [...names].map(([venue, name]) => ({ venue, name }));
}

// ---- For the cards of the profit advisor --------------------------------------------------------

/** What the cargo planner reads of a job that the player can take now. */
export interface JobFacts {
  title: string;
  /** The word of the port where it ends. */
  endsAt: string;
  payText: string;
  payMinor: number;
  bondMinor: number;
  /** The good of a haul, with what all of it weighs and the room it takes. */
  good: string | null;
  massKg: number;
  volumeL: number;
  take: BayAct;
}

/** The jobs of the board that the player can take. One whose load or pay was not sent is left out. */
export function jobFacts(board: unknown): JobFacts[] {
  return (listOf(board) ?? []).flatMap((row) => {
    const about = aboutOf(row);
    const acts = row["kind"] === "escort" ? guards(row).map((guard) => guard.act) : [takes(row)];
    const take = acts.find((each) => each?.gate.disabled === false);
    const [pay, bond] = [numberIn(row["pay_minor"]), row["bond_minor"] === null ? 0 : numberIn(row["bond_minor"])];
    const isHaul = row["kind"] === "haul";
    const [mass, volume] = isHaul ? [numberIn(about["mass_kg"]), numberIn(about["volume_l"])] : [0, 0];
    // What is still to be agreed is no pay to plan with.
    if (!take || row["is_negotiable"] !== false || pay === null || bond === null || mass === null || volume === null) return [];
    return [
      {
        title: jobTitle(row),
        endsAt: endOf(row),
        payText: price(row, "pay", false),
        payMinor: pay,
        bondMinor: bond,
        good: isHaul ? said(about["good"]) : null,
        massKg: mass,
        volumeL: volume,
        take,
      },
    ];
  });
}

/** What the payroll card reads of the crew and the passengers. */
export interface RosterFacts {
  crewCount: number;
  dailyWageMinor: number;
  /** The passages that are not over. */
  passengers: { fareMinor: number | null; invite: BayAct | null }[];
}

/** Null while one of the two lists was not read, or a record or a wage in it. */
export function rosterFacts(crew: unknown, passengers: unknown): RosterFacts | null {
  const [hires, people] = [listOf(crew), listOf(passengers)];
  const wages = (hires ?? []).map((row) => (row["daily_wage_minor"] === null ? 0 : numberIn(row["daily_wage_minor"])));
  const isShort = [crew, passengers].some((list) => asRow(list)["record_unreadable"] === true);
  if (hires === null || people === null || isShort || wages.includes(null)) return null;
  return {
    crewCount: hires.length,
    dailyWageMinor: wages.reduce<number>((sum, wage) => sum + wage!, 0),
    passengers: people
      .filter(({ phase }) => phase === "booked" || phase === "aboard")
      .map((row) => {
        const gate = gateButton(row, "can_board");
        const invite = act("Invite Aboard", `Invite ${said(row["npc_name"])} aboard`, `+passage/board ${said(row["npc_id"])}`, gate, false);
        return { fareMinor: numberIn(row["fare_minor"]), invite: gate.disabled ? null : invite };
      }),
  };
}
