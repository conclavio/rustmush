// The works and the yard (doc 53 unit CL.36): what `facilities`, `orders` and `recipes` of `port.industry` say,
// and what the player may do there, as `docs/interface/08-panel-feeds.md` describes it. The twins are Unity's
// `TacSimWorksDesk` and `works.rs` of the terminal. All three make the same rows with the same words, and
// `fixtures/works_desk_words.json` holds them to that. The server decides what is true, what an act costs and
// whether the player may; a field that is not there reads as "unknown", never as zero or "no".

import { gateButton, type FeedParams } from "../stores/portFeeds.svelte";
import { act, type BayGroup, type BayLine, deed, icTime, line, price, priced } from "./bayDesk";
import { asRow, cutLine, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

/** An order is closed by the time that the yard hands its hull over. */
export const EVERY_ORDER: FeedParams = { include_closed: true };
/** The one recipe with what so many runs of it take. */
export const ofRecipe = (recipe: string, quantity: number): FeedParams => ({ recipe, quantity });
/** The recipe and the runs of a `+works/quote` that a card of the profit advisor has, or null for another command. */
export function quotedIn(command: string): { recipe: string; quantity: number } | null {
  const asks = /^\+(?:works|yard)\/quote (\S+)(?: (\d+))?$/.exec(command);
  return asks ? { recipe: asks[1]!, quantity: Number(asks[2] ?? 1) } : null;
}

export const FINISHED = "Finished orders";
const YOURS = "Your orders";
/** The most finished orders that the desk shows. */
const FINISHED_SHOWN = 8;

type Front = "works" | "yard";
const FRONTS: readonly Front[] = ["works", "yard"];
const frontOf = (row: Row): Front => (row["front"] === "yard" ? "yard" : "works");

/** `5 of structural alloy stock, 1 of carbon ore` */
function goods(list: unknown, units: string): string {
  const rows = listOf(list);
  if (rows === null) return UNKNOWN;
  return rows.map((row) => `${said(row[units])} of ${said(row["good_label"])}`).join(", ");
}

// ---- The fronts ---------------------------------------------------------------------------------

/** The works and the yard of the port, and how many orders the player may have. `frame` is the whole answer. */
export function frontsDesk(facilities: unknown, frame: Row): BayGroup {
  const fronts = asRow(facilities);
  const lines: BayLine[] = [];
  for (const front of FRONTS) {
    if (fronts[front] === null) continue;
    if (fronts[front] === undefined) {
      lines.push(line(`Whether there is a ${front === "yard" ? "yard" : "works"} here is unknown.`));
      continue;
    }
    const row = asRow(fronts[front]);
    const kind = row["is_heavy_yard"] === true ? ", a heavy yard" : "";
    const slots = `${said(row["free_slots"], UNKNOWN)} of ${said(row["max_slots"])} slots free`;
    lines.push(line(`The ${front}: ${said(row["name"])}${kind}, ${slots}, booking fee ${price(row, "booking_fee", false)}.`));
    const { reason } = gateButton(row, "may_order");
    if (reason) lines.push(line(reason, true));
  }
  if (lines.length === 0) lines.push(line("There is no works and no yard here."));
  lines.push(line(`Your open orders: ${said(frame["open_contract_count"], UNKNOWN)} of the ${said(frame["max_open_contracts"])} that you may have.`));
  return { title: "The works and the yard", lines };
}

// ---- The player's orders ------------------------------------------------------------------------

/** `Order 169: fittings x1 at the works` */
const orderTitle = (order: Row): string =>
  `Order ${said(order["id"])}: ${said(order["recipe"])} x${said(order["quantity"])} at the ${said(order["front"])}`;

/** The orders of the player and of the organizations that they act for: one group for each open one. */
export function ordersDesk(orders: unknown): BayGroup[] {
  const rows = listOf(orders);
  if (rows === null) return [{ title: YOURS, lines: [line("What is in this list is unknown.")] }];
  const open = rows.filter((order) => (order["closed"] ?? null) === null);
  const closed = rows.filter((order) => !open.includes(order));
  const groups = open.map((order) => ({ title: orderTitle(order), lines: orderLines(order) }));
  const notes: BayLine[] = [];
  if (open.length === 0) notes.push(line("You have no open order."));
  if (asRow(orders)["record_unreadable"] === true) notes.push(line("A record cannot be read, so there can be more.", true));
  const cut = cutLine(orders);
  if (cut) notes.push(line(cut));
  if (notes.length > 0) groups.push({ title: YOURS, lines: notes });
  if (closed.length > 0) {
    const lines = closed.slice(0, FINISHED_SHOWN).map((order) => line(`${orderTitle(order)}: ${said(order["closed"])}.${commission(order)}`));
    if (closed.length > FINISHED_SHOWN) lines.push(line(`${closed.length - FINISHED_SHOWN} more not shown.`));
    groups.push({ title: FINISHED, lines });
  }
  return groups;
}

/** The hull that a finished order made. The bay desk has her, once she is there. */
function commission(order: Row): string {
  if (order["commission"] === null) return "";
  if (order["commission"] === undefined) return " Which hull it made is unknown.";
  const hull = asRow(order["commission"]);
  if (hull["record_unreadable"] === true) return " The record of its hull cannot be read.";
  const mark = said(hull["mark"]);
  if (hull["is_done"] !== true) return ` The yard is laying up ${mark}.`;
  return hull["hull_id"] === null ? ` It made ${mark}.` : ` It made ${mark}: ${said(hull["hull_name"])} (${said(hull["hull_id"])}).`;
}

/** Whether the work is done or over, so that there is something to collect and nothing to cancel. */
const isOver = (phase: unknown): boolean => phase === "delivered" || phase === "canceled" || phase === "failed";

function orderLines(order: Row): BayLine[] {
  const id = said(order["id"]);
  const verb = `+${frontOf(order)}`;
  const { phase, live_fee_minor: live } = order;
  const lines = [line(`${said(order["facility_name"])}: ${said(order["phase_text"], UNKNOWN)}.`, order["record_unreadable"] === true)];
  if (order["is_requester"] === false) lines.push(line(`${order["requester"] === null ? "A colleague" : said(asRow(order["requester"])["name"])} booked it.`));
  const whose = asRow(order["beneficiary"]);
  if (whose["kind"] === "organization") lines.push(line(`What it makes goes to ${said(whose["name"])}.`));
  lines.push(line(`Fee ${price(order, "pinned_fee", false)}, booking fee ${price(order, "booking", false)}.`));
  if (order["fee_risen"] === true) {
    const now = typeof live === "number" ? said(order["live_fee_text"]) : UNKNOWN;
    // With all of its materials there, the works cancels it at its next step.
    const when = phase === "supplied" ? "" : " once it has its materials";
    const back = order["booking_minor"] === 0 ? "the materials" : "the booking fee and the materials";
    lines.push(line(`The fee is ${now} now. For that the order will be canceled${when}, and ${back} come back.`, true));
  }
  if (order["settling"] === true) lines.push(line("The counter is still settling its last step."));
  const here = order["at_current_port"] !== false;
  const bill = listOf(order["bill"]);
  if (bill === null) lines.push(line("What it needs is unknown."));
  const short = (bill ?? []).filter((good) => good["shortfall"] !== 0);
  lines.push(...short.map((good) => billLine(good, verb, id, here)));
  if (!here) return [...lines, line("Its counter is at another port, and what you do with it is done there.")];
  if (short.length > 0 && !isOver(phase)) lines.push(delivery(order, short, verb, id));
  if (isOver(phase)) lines.push(...collection(order, verb, id));
  else lines.push(cancel(order, verb, id));
  return lines;
}

/** A line of the bill that is short, and what the next purchase for it takes, from whom and for how much. */
function billLine(good: Row, verb: string, id: string, here: boolean): BayLine {
  const label = said(good["good_label"]);
  const text = `${label}: ${said(good["delivered"], UNKNOWN)} of ${said(good["required"])} delivered`;
  if (!here) return line(text, true);
  const next = asRow(good["next_purchase"]);
  const cost = price(next, "total", false);
  const gate = priced(gateButton(good, "can_buy"), cost);
  const command = `${verb}/buy ${id}=${said(good["good"])}`;
  const [units, seller] = [said(next["quantity"]), said(next["seller_name"])];
  if (gate.disabled) return line(text, true, act("Pay Bill", `Buy ${label}`, command, gate));
  const from = `${units} from ${seller} for ${cost}`;
  if (next["offer"] === "unlisted") {
    // The port lists it for the player alone. It still asks twice: the same line pays once the good is listed.
    const names = `Have ${seller} list ${units} of ${label} for you at ${said(next["unit_text"])} each`;
    return line(`${text}. ${seller} can list ${units} for you, for ${cost}`, true, act("List It", names, command, gate));
  }
  return line(`${text}. Next: ${from}`, true, act("Pay Bill", `Buy ${units} of ${label} from ${seller} for ${cost}`, command, gate));
}

function delivery(order: Row, short: Row[], verb: string, id: string): BayLine {
  const gate = gateButton(order, "can_deliver");
  const held = short.filter((good) => good["deliverable_units"] !== 0);
  const brings = gate.disabled ? "" : `: ${goods(held, "deliverable_units")}`;
  return line(`What you hold for it${brings}`, false, act("Deliver", deed(`Deliver what order ${id} still needs`, brings, gate), `${verb}/deliver ${id}=all`, gate, false));
}

function collection(order: Row, verb: string, id: string): BayLine[] {
  const gate = gateButton(order, "can_collect");
  const made = order["phase"] === "delivered";
  const hull = made && frontOf(order) === "yard";
  const what = hull ? "the hull that it made" : made ? "what it made" : "the materials that are left";
  const names = hull ? `Take over the hull of order ${id}` : `Collect ${what} for order ${id} into your docked hold`;
  const lines = [line(`Ready to collect: ${what}`, false, act(hull ? "Commission" : "Collect", names, `${verb}/collect ${id}`, gate, false))];
  const free = numberIn(order["storage_grace_remaining_ic_secs"]);
  if (free === null) return lines;
  const storage = free > 0 ? `Storage is free for ${icTime(Math.floor(free / 86_400), "day")} more.`
    : `Storage costs ${price(order, "booking", false)} an hour now (one game day). When the account is empty, the ${frontOf(order)} keeps the goods.`;
  return [...lines, line(storage, free <= 0)];
}

function cancel(order: Row, verb: string, id: string): BayLine {
  const gate = gateButton(order, "can_cancel");
  const [booking, forfeit] = [price(order, "booking", false), price(order, "cancel_forfeit", false)];
  // Null while it cannot be canceled, and then the gate says why.
  const costs = priced(priced(gate, booking), forfeit);
  const loses = ` and lose the booking fee of ${booking}${order["cancel_forfeit_minor"] === 0 ? "" : `, and ${forfeit} for the work done`}`;
  return line("Its cancellation", false, act("Cancel", deed(`Cancel order ${id}`, loses, costs), `${verb}/cancel ${id}`, costs));
}

// ---- What an order takes ------------------------------------------------------------------------

/**
 * **What one recipe takes**, with its price, before the player books it. `row` is the recipe's row in the answer to
 * {@link ofRecipe}, null when the port does not make it, `front` the front that has it, and `facility` that front's row.
 * `organization` is whom the player books it for, "" for themself.
 */
export function quoteDesk(row: Row | null, front: Front, facility: unknown, organization = ""): BayGroup {
  if (row === null) return { title: "What an order takes", lines: [line("This port does not make it.")] };
  const recipe = said(row["recipe"]);
  const title = (words: string): string => `What an order takes: ${words}`;
  if (row["quote"] === undefined) return { title: title(recipe), lines: [line("What an order takes is unknown.")] };
  const lines: BayLine[] = [];
  let named = recipe;
  if (row["quote"] === null) lines.push(line(said(row["quote_blocked_text"], "No such order is taken here."), true));
  else {
    const quote = asRow(row["quote"]);
    named = `${recipe} x${said(quote["quantity"])}`;
    lines.push(line(`It takes ${goods(quote["bill"], "units")}.`), line(`Each run makes ${goods(row["outputs"], "units")}.`));
    lines.push(book(quote, recipe, named, front, asRow(facility), organization));
  }
  return { title: title(named), lines: [...lines, ...fund(row, recipe)] };
}

/** An organization as the command takes it. The player types a name or a number, with or without the prefix. */
const principalOf = (organization: string): string => (organization.startsWith("org:") ? organization : `org:${organization}`);

function book(quote: Row, recipe: string, named: string, front: Front, facility: Row, organization: string): BayLine {
  const [fee, booking] = [price(quote, "fee", false), price(quote, "booking_fee", false)];
  const days = icTime(quote["ic_days"], "day");
  const gate = priced(priced(gateButton(facility, "may_order"), fee), booking);
  const runs = front === "works" && quote["quantity"] !== 1 ? ` ${said(quote["quantity"])}` : "";
  const whom = organization === "" ? "" : ` for ${organization}`;
  const names = deed(`Book ${named}${whom}`, `: a booking fee of ${booking} now and a fee of ${fee} when the work starts, in ${days}`, gate);
  const command = `+${front}/order ${recipe}${runs}${organization === "" ? "" : `=${principalOf(organization)}`}`;
  const text = `Fee ${fee}, booking fee ${booking}, ${days}, ${said(quote["work_units"])} units of work`;
  return line(text, false, act("Book", names, command, gate));
}

/** What a hull costs an organization that orders her for itself, for those that the player may spend for. */
function fund(row: Row, recipe: string): BayLine[] {
  // Null at a yard that takes no such order, and for one who acts for no organization.
  if (row["fund"] === null) return [];
  if (row["fund"] === undefined) return [line("Whether an organization can order it for itself is unknown.")];
  const terms = asRow(row["fund"]);
  const cost = price(terms, "price", false);
  const rows = listOf(terms["organizations"]);
  if (rows === null) return [line("Which organizations can order it for themselves is unknown.")];
  return rows.map((org) => {
    const name = said(org["organization_name"]);
    const gate = priced(gateButton(org, "can_fund"), cost);
    const names = deed(`Order ${recipe} for ${name}`, ` from its treasury for ${cost}, in ${icTime(terms["ic_days"], "day")}`, gate);
    return line(`For ${name}, from its treasury: ${cost}`, false, act("Fund", names, `+yard/fund ${recipe}=org:${said(org["organization_id"])}`, gate));
  });
}

/** The row of the recipe that was asked for, and the front that has it. */
export function quotedRow(recipes: unknown): { row: Row | null; front: Front } {
  const lists = asRow(recipes);
  for (const front of FRONTS) {
    const row = listOf(lists[front])?.[0];
    if (row) return { row, front };
  }
  return { row: null, front: "works" };
}

// ---- For the cards of the profit advisor --------------------------------------------------------

/** What the supply card reads of an open order. */
export interface OrderFacts {
  orderId: string;
  recipe: string;
  /** What its bill still lacks. */
  shortfalls: { goodSlug: string; requiredQty: number }[];
}

/** What the order takes that the player asks about, null when no such order is taken. */
export function quoteFacts(recipes: unknown): { recipe: string; bill: OrderFacts["shortfalls"] } | null {
  const { row } = quotedRow(recipes);
  const bill = listOf(asRow(row?.["quote"])["bill"]);
  if (row === null || bill === null) return null;
  return { recipe: said(row["recipe"]), bill: bill.flatMap(({ good, units }) => (typeof good === "string" && typeof units === "number" ? [{ goodSlug: good, requiredQty: units }] : [])) };
}

/** The open orders of the player at this port, null while they were not read. */
export function orderFacts(orders: unknown): OrderFacts[] | null {
  const rows = listOf(orders);
  if (rows === null) return null;
  return rows
    .filter((order) => (order["closed"] ?? null) === null && order["at_current_port"] !== false)
    .map((order) => ({
      orderId: said(order["id"]),
      recipe: said(order["recipe"]),
      shortfalls: (listOf(order["bill"]) ?? []).flatMap(({ good, shortfall }) =>
        typeof good === "string" && typeof shortfall === "number" && shortfall > 0 ? [{ goodSlug: good, requiredQty: shortfall }] : [],
      ),
    }));
}
