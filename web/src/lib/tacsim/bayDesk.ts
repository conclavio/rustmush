// The bay desk (doc 53 unit CL.35): what `bay` of `port.industry` says of one hull, and what the player
// may have done to her, as `docs/interface/08-panel-feeds.md` describes it. The twins are Unity's
// `TacSimBayDesk` and `bay.rs` of the terminal. All three make the same rows with the same words, and
// `fixtures/bay_desk_words.json` holds them to that. The server decides what is true, what an act costs and
// whether the player may; a field that is not there reads as "unknown", never as zero or "no".

import { gateButton, type FeedParams, type GateButton } from "../stores/portFeeds.svelte";
import { asRow, cutLine, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

export const INDUSTRY_FEED = "port.industry";

/** The whole row of one hull, which the list has only for its first. */
export const ofHull = (hullId: string): FeedParams => ({ hull_id: hullId });

/** What a press does. */
export interface BayAct {
  /** The words of the button at rest. */
  label: string;
  /** What it does and what it costs, for the second press. */
  names: string;
  command: string;
  /** Spending and ending acts ask again (Q-53-7). Taking her out of a bay and putting her back do not. */
  twice: boolean;
  gate: GateButton;
}

export interface BayLine {
  text: string;
  /** Something is wrong here, or missing. */
  warn: boolean;
  act: BayAct | null;
  /** The `selector` of a job that can go into an order with others. */
  pick: string | null;
}

export interface BayGroup {
  title: string;
  lines: BayLine[];
}

const NOT_SAID_HOW_MUCH = "The server did not say how much it is.";
const AT_RISK = "At your risk: the claim on her is open, and a failed claim repays nothing.";

export const line = (text: string, warn = false, act: BayAct | null = null, pick: string | null = null): BayLine => ({
  text,
  warn,
  act: act?.gate.offered === false ? null : act,
  pick,
});

/** `4h00`, as `+bay` prints a time of the IC clock. */
export function bayHours(secs: unknown): string {
  if (typeof secs !== "number") return UNKNOWN;
  const minutes = Math.floor(Math.max(0, secs) / 60);
  return `${Math.floor(minutes / 60)}h${String(minutes % 60).padStart(2, "0")}`;
}

/** `1 IC day`, `12 IC days`: a number of whole units of the IC clock. */
export function icTime(count: unknown, unit: "day" | "hour"): string {
  return typeof count === "number" ? `${count} IC ${unit}${count === 1 ? "" : "s"}` : `unknown IC ${unit}s`;
}

const textsOf = (list: unknown): string[] => (Array.isArray(list) ? list.map((row) => said(asRow(row)["text"])) : []);
const isAway = (row: Row): boolean => asRow(row["facility"])["away"] === true;
const kilos = (bale: Row): string => `${said(bale["alloys_kg"])} kg of alloys and ${said(bale["fittings_kg"])} kg of fittings`;

/** An amount in words. Away from port nobody is paid, and there the server sends null. */
export function price(row: Row, key: string, away: boolean): string {
  const minor = row[`${key}_minor`];
  return minor === null && away ? "no fee" : typeof minor === "number" ? said(row[`${key}_text`]) : UNKNOWN;
}

/** An open gate for an act without a price shuts: the player would pay what they did not see. */
export function priced(gate: GateButton, cost: string): GateButton {
  return gate.disabled || cost !== UNKNOWN ? gate : { offered: true, disabled: true, reason: NOT_SAID_HOW_MUCH };
}

/** What an act does, with its figures. An act that is off has none: its reason stands in their place. */
export const deed = (does: string, figures: string, gate: GateButton): string => (gate.disabled ? does : `${does}${figures}`);

/** **The desk of `row`**, which is the whole row of a hull. */
export function bayDesk(row: Row): BayGroup[] {
  const groups = [state(row), lastOrder(row), work(row), sections(row), parts(row), magazines(row), place(row)];
  return groups.filter((group) => group.lines.length > 0);
}

/** `Salt Moth (#3)` */
export const bayTitle = (row: Row): string => `${said(row["hull_name"])} (${said(row["hull_id"])})`;

/** Her condition, as every row of the list has it. The condition alone does not tell of a jam or lost armor. */
export function bayCondition(row: Row): string {
  const repair = row["needs_repair"];
  const words = repair === true ? "needs repair" : repair === false ? "needs no repair" : "whether she needs repair is unknown";
  return `${said(row["condition"], UNKNOWN)}, ${words}`;
}

function state(row: Row): BayGroup {
  const lines = [line(`Condition: ${bayCondition(row)}.`, row["needs_repair"] !== false)];
  const facility = row["facility"];
  if (facility === undefined) lines.push(line("Where she would be worked on is unknown."));
  else if (facility === null) lines.push(line(said(row["facility_blocked_text"], "Where she would be worked on is not told to you.")));
  else {
    const { class: kind, away, multiplier_permille: permille } = asRow(facility);
    const rate = typeof permille === "number" ? `, where labor is at ${permille / 1_000} times the base rate` : "";
    lines.push(line(`She stands in a ${said(kind)}${away === true ? " away from port, where her crew does the work for no fee" : rate}.`));
  }
  if (row["berthed"]) lines.push(line(`Berthed in ${said(asRow(row["berthed"])["workshop_name"])}.`));
  const right = row["right"];
  if (right === undefined) lines.push(line("Your right over her is unknown."));
  else if (right === null) lines.push(line("You hold no right to have this hull worked on."));
  else lines.push(line(`Your right: ${said(asRow(right)["text"])}.`));
  if (asRow(right)["kind"] === "salvor") lines.push(line(AT_RISK, true));
  if (row["held_for"]) lines.push(line(`She is held for ${said(asRow(row["held_for"])["name"])}.`));
  if (row["under_sale"] === true) lines.push(line("She is up for sale."));
  if (typeof row["scrapped_ic"] === "number") lines.push(line("Scrapped: an irrecoverable shell.", true));
  if (row["settling"] === true) lines.push(line("The bay's stores are still settling her last work."));
  if (row["record_unreadable"] === true) lines.push(line("Her bay record cannot be read.", true));
  if (row["bale"]) lines.push(line(`Her bale: ${kilos(asRow(row["bale"]))}.`));
  return { title: "Her state", lines };
}

function lastOrder(row: Row): BayGroup {
  const title = "Her last order";
  if (row["last_order"] === undefined) return { title, lines: [line("Her last order is unknown.")] };
  if (row["last_order"] === null) return { title, lines: [] };
  const order = asRow(row["last_order"]);
  const seq = said(order["seq"]);
  const { status, paused_remaining_ic_secs: paused } = order;
  const left = bayHours(order["remaining_ic_secs"]);
  const words =
    status === "open"
      ? typeof paused === "number"
        ? `waiting under a field with ${bayHours(paused)} left`
        : `open, done in ${left} IC time`
      : status === "canceled"
        ? `canceled (${said(order["note"], "no reason recorded")})`
        : said(status);
  // An order away from port files no fee.
  const fee = order["fee_minor"] === 0 ? "no fee" : price(order, "fee", false);
  const does = textsOf(order["jobs"]);
  const text = `Order ${seq} in a ${said(order["facility_class"])} for ${fee}: ${words}.${does.length > 0 ? ` The work: ${does.join(", ")}.` : ""}`;
  // Without an open order there is nothing to cancel, and the reason would only say so.
  const act = status === "open" || status === undefined ? cancel(row, seq, fee) : null;
  return { title, lines: [line(text, false, act)] };
}

function cancel(row: Row, seq: string, fee: string): BayAct {
  // Others than the one who booked it may cancel it, and the fee is not theirs.
  const back = fee === "no fee" ? "" : `; its fee, ${fee === UNKNOWN ? "which is unknown" : fee}, goes back to whoever paid it`;
  const gate = gateButton(row, "can_cancel");
  return act("Cancel", deed(`Cancel order ${seq}`, back, gate), `+bay/cancel ${said(row["hull_id"])}`, gate);
}

export function act(label: string, names: string, command: string, gate: GateButton, twice = true): BayAct {
  return { label, names, command, twice, gate };
}

/** What a job costs: its labor, and beside it the part or the rounds from the workshop's stores. */
function jobPrice(job: Row, away: boolean): string {
  // Her crew cannot do it, and no workshop has said what it asks.
  if (away && job["needs_facility"] === "workshop") return "only in a workshop";
  const labor = price(job, "cost", away);
  if (job["part_minor"] === 0 || (away && job["part_minor"] === null)) return labor;
  const what = asRow(job["job"])["kind"] === "replace" ? "the part" : "the rounds";
  const part = price(job, "part", false);
  return labor === UNKNOWN || part === UNKNOWN ? UNKNOWN : `${labor} and ${part} for ${what}`;
}

/**
 * What a job is offered for, in words. No price of the rounds means that there are too few of them, and then the gate
 * says so.
 */
const jobLine = (job: Row, away: boolean): string => `${said(job["text"])}: ${jobPrice(job, away)}, ${bayHours(job["duration_ic_secs"])}`;

function work(row: Row): BayGroup {
  const title = "Work";
  const hull = said(row["hull_id"]);
  const away = isAway(row);
  if (row["quote"] === undefined) return { title, lines: [line("What her work costs is unknown.")] };
  if (row["quote"] === null) return { title, lines: [line(said(row["order_blocked_text"], "What her work costs is not told to you."))] };
  const quote = asRow(row["quote"]);
  const jobs = listOf(quote["jobs"]);
  if (jobs === null) return { title, lines: [line("What her work costs is unknown.")] };
  if (jobs.length === 0) return { title, lines: [line("Nothing needs doing.")] };
  const lines = jobs.flatMap((job) => {
    const selector = said(job["selector"]);
    const cost = jobPrice(job, away);
    const gate = priced(gateButton(job, "can_order"), cost);
    const names = deed(`Order ${said(job["text"])}`, ` for ${cost}, in ${bayHours(job["duration_ic_secs"])} IC time`, gate);
    const order = act("Order", names, `+bay/order ${hull}=${selector}`, gate);
    const pick = order.gate.disabled ? null : selector;
    return [line(jobLine(job, away), true, order, pick), ...fits(job, hull, away)];
  });
  const total = quote["total"];
  if (total === undefined) lines.push(line("What all the work costs is unknown."));
  if (!total) return { title, lines };
  const all = asRow(total);
  const fee = price(all, "fee", away);
  const time = bayHours(all["duration_ic_secs"]);
  const gate = priced(gateButton(all, "can_order"), fee);
  const names = deed("Order all the work", ` for ${fee}, in ${time} IC time`, gate);
  lines.push(line(`All the work: ${fee}, ${time}`, false, act("Order all", names, `+bay/order ${hull}=all`, gate)));
  const draws = listOf(quote["draws"]);
  if (draws === null) lines.push(line("What all the work takes from the hold is unknown."));
  for (const draw of draws ?? []) {
    const { source } = draw;
    const from = source === "hold" ? "the hold" : source === "stores" ? "the workshop's stores" : said(source);
    lines.push(line(`It takes ${said(draw["units"])} of ${said(draw["good_label"])} from ${from}.`));
  }
  if (quote["bale_after"]) lines.push(line(`Her bale after it: ${kilos(asRow(quote["bale_after"]))}.`));
  if (typeof quote["berth_cost_minor"] === "number") lines.push(line(`The berth itself costs the workshop ${said(quote["berth_cost_text"])}.`));
  return { title, lines };
}

/** The loose parts in the hold that go into the slot of a `replace`. */
function fits(job: Row, hull: string, away: boolean): BayLine[] {
  if (job["fits"] === null) return [];
  const rows = listOf(job["fits"]);
  if (rows === null) {
    return asRow(job["job"])["kind"] === "replace" ? [line("Which parts in the hold fit it is unknown.")] : [];
  }
  const cost = price(job, "cost", away);
  const lines = rows.map((fit) => {
    const selector = said(fit["selector"]);
    const gate = priced(gateButton(fit, "can_fit"), cost);
    // Its own time: away from port the job has a workshop's.
    const names = deed(`Fit ${selector} from the hold`, ` for ${cost}, in ${bayHours(fit["duration_ic_secs"])} IC time`, gate);
    return line(`From the hold: ${selector}, ${said(fit["condition"], UNKNOWN)}`, false, act("Fit", names, `+bay/fit ${hull}=${selector}`, gate));
  });
  const cut = cutLine(job["fits"]);
  return cut ? [...lines, line(cut)] : lines;
}

function sections(row: Row): BayGroup {
  const rows = listOf(row["sections"]);
  const lines = rows?.map((section) => {
    const { points, points_max: most } = section;
    const whole = typeof points === "number" && typeof most === "number" && points >= most;
    return line(`${said(section["section"])}: ${said(section["condition"])}, ${said(points)}/${said(most)} points`, !whole);
  });
  return { title: "Sections", lines: lines ?? [line("Her sections are unknown.")] };
}

function parts(row: Row): BayGroup {
  const rows = listOf(row["components"]);
  const lines = rows?.map((part) => {
    const name = said(part["component"]);
    const { rounds, rounds_max: most } = part;
    const loaded = most === null ? "" : `, ${said(rounds)}/${said(most)} rounds`;
    const stocked = asRow(part["part"]);
    const fresh = part["part"] ? `. A new one is ${said(stocked["good_label"])}, ${said(stocked["price_text"])}` : "";
    const short = most !== null && !(typeof rounds === "number" && typeof most === "number" && rounds >= most);
    const strip = act("Strip", `Take ${name} off her into the hold`, `+bay/strip ${said(row["hull_id"])}=${name}`, gateButton(part, "can_strip"));
    const text = `${name} on ${said(part["section"])}: ${said(part["condition"], UNKNOWN)}${loaded}${fresh}`;
    return line(text, part["condition"] !== "intact" || short, strip);
  });
  return { title: "Parts", lines: lines ?? [line("Her parts are unknown.")] };
}

function magazines(row: Row): BayGroup {
  const title = "Magazines";
  // Null for one who is told nothing of them.
  if (row["magazines"] === null) return { title, lines: [] };
  const rows = listOf(row["magazines"]);
  const lines = rows?.map((magazine) => {
    const { rounds, rounds_max: most } = magazine;
    // Null when no good of the market loads it.
    const good = magazine["good_label"] === null ? "rounds" : `rounds, loaded with ${said(magazine["good_label"])}`;
    const full = typeof rounds === "number" && typeof most === "number" && rounds >= most;
    return line(`${said(magazine["mount"])}: ${said(rounds)}/${said(most)} ${good}`, !full);
  });
  return { title, lines: lines ?? [line("Her magazines are unknown.")] };
}

/** Taking her out of a bay and putting her back, and what the workshop buys. */
function place(row: Row): BayGroup {
  const hull = said(row["hull_id"]);
  const offers = (text: string, does: BayAct): BayLine[] => (does.gate.offered ? [line(text, false, does)] : []);
  const lines = offers(
    "Her berth: a workshop takes her out of her carrier's bay",
    act("Berth", "Berth her in the workshop", `+bay/berth ${hull}`, gateButton(row, "can_berth"), false),
  );
  if (row["stow_targets"] === undefined) lines.push(line("Which carriers can take her is unknown."));
  for (const target of listOf(row["stow_targets"]) ?? []) {
    const carrier = `${said(target["hull_name"])} (${said(target["hull_id"])})`;
    const stow = act("Stow", `Stow her in ${carrier}`, `+bay/stow ${hull}=${said(target["hull_id"])}`, gateButton(target, "can_stow"), false);
    lines.push(...offers(`A carrier for her: ${carrier}`, stow));
  }
  lines.push(...sale(row, "bale_return", "can_return", "Return", "Her bale", "Sell what is left of her bale", `+bay/return ${hull}`));
  lines.push(...sale(row, "scrap", "can_scrap", "Scrap", "Her hull", "Break her up for good", `+bay/scrap ${hull}`));
  return { title: "Berth and scrap", lines };
}

function sale(
  row: Row,
  key: "bale_return" | "scrap",
  gate: "can_return" | "can_scrap",
  label: string,
  what: string,
  does: string,
  command: string,
): BayLine[] {
  // One who is not told of it.
  if (row[key] === null) return [];
  const offer = asRow(row[key]);
  const credit = price(offer, "credit", false);
  const can = priced(gateButton(offer, gate), credit);
  if (!can.offered) return [];
  // It is null while the workshop does not take her.
  const pays = offer["credit_minor"] === null ? "nothing now" : credit;
  return [line(`${what}: the workshop pays ${pays}`, false, act(label, deed(does, `, and get ${credit}`, can), command, can))];
}

// ---- Several jobs in one order ------------------------------------------------------------------

/** What the picked jobs cost together, or why nobody can say. */
export interface PickedJobs {
  /** The picks that are still in the quote. */
  picks: string[];
  act: BayAct | null;
}

/**
 * **One order for the jobs that the player picked.** The feed prices each job as if it had the whole hold to itself, so
 * their sum is the price only while no two of them load the same good.
 */
export function orderPicked(row: Row, picked: readonly string[]): PickedJobs {
  const quote = asRow(row["quote"]);
  const away = isAway(row);
  const jobs = (listOf(quote["jobs"]) ?? []).filter((job) => job["can_order"] === true && picked.includes(said(job["selector"])));
  const picks = jobs.map((job) => said(job["selector"]));
  if (jobs.length === 0) return { picks, act: null };
  const together = priceTogether(jobs, away);
  const secs = jobs.map((job) => numberIn(job["duration_ic_secs"]));
  const time = bayHours(secs.includes(null) ? undefined : secs.reduce<number>((sum, each) => sum + each!, 0));
  const words = jobs.map((job) => said(job["text"])).join(", ");
  const gate: GateButton = { offered: true, disabled: together.why !== null, reason: together.why };
  const order = act(
    `Order the picked (${jobs.length})`,
    deed(`Order ${words}`, ` for ${together.price}, in ${time} IC time`, gate),
    `+bay/order ${said(row["hull_id"])}=${picks.join(",")}`,
    gate,
  );
  return { picks, act: order };
}

/** What several jobs cost in one order, or why that is unknown. */
export function priceTogether(jobs: readonly Row[], away: boolean): { price: string; minor: number | null; why: string | null } {
  const not = (why: string) => ({ price: UNKNOWN, minor: null, why });
  const kindOf = (job: Row): unknown => asRow(job["job"])["kind"];
  // Only the rounds of a ship's magazines are for sale here. A rig's come from the hold, and have no price.
  const loads = jobs.filter((job) => kindOf(job) === "magazine");
  const loaded = loads.map((job) => asRow(job["job"])["good"]).filter((good) => typeof good === "string");
  if (new Set(loaded).size < loaded.length) {
    return not("What these cost together is unknown, because two of them load the same rounds. Order one of them alone, or all the work.");
  }
  if (jobs.filter((job) => kindOf(job) === "replace").length > 1) {
    return not("The workshop fits one part from its stores an order. Order the others after it.");
  }
  if (away && jobs.every((job) => jobPrice(job, away) === "no fee")) return { price: "no fee", minor: 0, why: null };
  let sum = 0;
  for (const job of jobs) {
    const [labor, part] = [numberIn(job["cost_minor"]), numberIn(job["part_minor"])];
    if (labor === null || part === null) return not(NOT_SAID_HOW_MUCH);
    sum += labor + part;
  }
  return { price: creditsText(sum), minor: sum, why: null };
}

/** `1,250.50cr`, for a sum that the server did not send. */
function creditsText(minor: number): string {
  const digits = minor % 100 === 0 ? 0 : 2;
  return `${(minor / 100).toLocaleString("en-US", { minimumFractionDigits: digits, maximumFractionDigits: 2 })}cr`;
}

/** What the cash pays for, for the repair budget of the profit advisor. */
export interface RepairBudget {
  /** Whether it pays for all, for some, or for none. */
  tone: "ok" | "warn" | "neutral";
  label: string;
  note: string;
  order: BayAct | null;
}

/** **The cheapest jobs first**, as many as `cashMinor` pays for in one order. Null while no balance was read. */
export function repairBudget(bay: BayFacts | null, cashMinor: number | null): RepairBudget {
  const none = (label: string, note: string, tone: RepairBudget["tone"] = "warn"): RepairBudget => ({ tone, label, note, order: null });
  if (!bay || (bay.row["quote"] !== null && listOf(asRow(bay.row["quote"])["jobs"]) === null)) return none("Work Unknown", "What her work costs is unknown.", "neutral");
  if (bay.jobs.length === 0) return none("No Quoted Repairs", "The bay quotes no work on her.", "neutral");
  if (cashMinor === null) return none("Balance Unknown", "Your balance was not read, so what it pays for is unknown.");
  const away = isAway(bay.row);
  const priceOf = (jobs: Row[]): number => priceTogether(jobs, away).minor ?? Infinity;
  const open = bay.jobs.filter((job) => job["can_order"] === true).sort((a, b) => priceOf([a]) - priceOf([b]));
  if (open.length === 0) return none("Nothing To Order", "The bay takes none of her jobs now. The bay desk says why.");
  let picked: Row[] = [];
  for (const job of open) if (priceOf([...picked, job]) <= cashMinor) picked = [...picked, job];
  if (picked.length === 0) {
    const { price: cheapest, why } = priceTogether([open[0]!], away);
    return none("Short of Cash", why ?? `Your balance does not pay for the cheapest job, ${cheapest}.`);
  }
  const all = picked.length === bay.jobs.length;
  return {
    tone: all ? "ok" : "warn",
    label: all ? `All ${picked.length} Funded` : `Fund ${picked.length}/${bay.jobs.length} Now`,
    note: `${picked.length} of the ${bay.jobs.length} jobs of ${bayTitle(bay.row)} go into one order for ${priceTogether(picked, away).price}, the cheapest first.`,
    order: orderPicked(bay.row, picked.map((job) => said(job["selector"]))).act,
  };
}

// ---- For the cards of the profit advisor --------------------------------------------------------

/** What the planner cards read of the ship that the player acts from. Null in a field stands for "not known". */
export interface BayFacts {
  needsRepair: boolean | null;
  shortOfRounds: boolean | null;
  hasOpenOrder: boolean | null;
  /** Her whole row, for {@link priceTogether}. */
  row: Row;
  jobs: Row[];
  /** The labor of the quote: parts and rounds cost the same at every port. Null when nothing is quoted. */
  laborMinor: number | null;
  /** What all her work takes from the hold, by good. */
  fromHold: { good: string; units: number }[];
}

export function bayFacts(row: Row | null | undefined): BayFacts | null {
  if (!row) return null;
  const jobs = listOf(asRow(row["quote"])["jobs"]) ?? [];
  const labor = jobs.map((job) => numberIn(job["cost_minor"]));
  const order = row["last_order"];
  const draws = listOf(asRow(row["quote"])["draws"]) ?? [];
  return {
    needsRepair: typeof row["needs_repair"] === "boolean" ? row["needs_repair"] : null,
    shortOfRounds: shortOfRounds(row),
    hasOpenOrder: order === undefined ? null : asRow(order)["status"] === "open",
    row,
    jobs,
    laborMinor: row["quote"] && !labor.includes(null) ? labor.reduce<number>((sum, minor) => sum + minor!, 0) : null,
    fromHold: draws.flatMap(({ source, good, units }) =>
      source === "hold" && typeof good === "string" && typeof units === "number" ? [{ good, units }] : [],
    ),
  };
}

function shortOfRounds(row: Row): boolean | null {
  const [components, loads] = [listOf(row["components"]), listOf(row["magazines"])];
  const short = [...(components ?? []), ...(loads ?? [])].some(
    ({ rounds, rounds_max: most }) => typeof rounds === "number" && typeof most === "number" && rounds < most,
  );
  return short ? true : components === null || loads === null ? null : false;
}
