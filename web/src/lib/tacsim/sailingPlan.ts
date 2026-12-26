// The filed sailing plan (doc 53 unit CL.33), from `port.fleet` `hulls`, as `docs/interface/08-panel-feeds.md`
// describes it. The server says where each step runs, what the plan waits for and what a player may do, and this file
// only puts it into words. Its twins are `TacSimSailingPlan.cs` and the terminal's `sailing_plan.rs`, and
// `fixtures/sailing_plan.json` has the same words for all three.

import { gateButton, type GateButton, type SectionView } from "../stores/portFeeds.svelte";
import type { Destination } from "./passage";
import { CONSTANTS, PORT_IDS, portRef } from "./reference";
import type { StowageSnapshot } from "./spatial";
import { forecastWords } from "./forecast";
import type { Act } from "./squadFeeds";
import { canonicalCargoGoodSlug, type PortTradeSnapshot, resolveCanonicalVenuePortId } from "./trade";
import { resolveOrderPortAsk, resolveOrderPortBid } from "./tradePlans";
import { asRow, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

export const FLEET_FEED = "port.fleet";

export interface SailingStep {
  id: string;
  /** `4. depart for Ceres Freeport now`. */
  head: string;
  /** The word of `+ship/orders`, such as "next" or "at the counter". */
  state: string;
  where: string;
  /** Why it has not run yet. */
  why: string;
  /** What a buy or a sale would do as things stand, or "". */
  forecast: string;
  /** Up, Down, Skip and Strike. */
  acts: Act[];
  strikeNames: string;
  /** What a move does that puts a departure first, by its label. Every other move goes out on one press. */
  moveNames: Record<string, string>;
  what: Row;
  /** The market where it runs, or null while nobody can say. */
  venue: string | null;
  /** The server's figures for it, or null. */
  trade: { units: number; unitMinor: number } | null;
}

/** The sailing plan of the ship that the player commands. */
export interface SailingPlan {
  title: string;
  /** `running`, `paused`, `held`, or "" without a plan. */
  state: string;
  nextDue: string;
  steps: SailingStep[];
  /** Pause or Resume, and Clear. None without a plan. */
  acts: Act[];
  clearNames: string;
  /** Whether a new step can be filed. */
  file: GateButton;
  /** How many steps still fit, or null when the server did not say. */
  free: number | null;
  /** The second from which the forecasts can be asked for again, or null. */
  forecastsFromUtc: number | null;
}

const NO_GATE: GateButton = { offered: true, disabled: true, reason: null };

const NO_PLAN: SailingPlan = {
  title: "",
  state: "",
  nextDue: "",
  steps: [],
  acts: [],
  clearNames: "",
  file: NO_GATE,
  free: null,
  forecastsFromUtc: null,
};

const act = (label: string, gate: GateButton, command: string | null): Act => ({
  ...gate,
  label,
  disabled: gate.disabled || command === null,
  command: gate.disabled ? null : command,
});

/** What the section `hulls` says of the plan. Before there is an answer, nothing can be filed. */
export function sailingPlan(view: SectionView): SailingPlan {
  if (view.state !== "data") return NO_PLAN;
  const ship = listOf(view.data)?.find((row) => row["is_commanded"] === true);
  if (!ship) {
    const title = listOf(view.data) === null ? "Your ships are unknown." : said(view.frame["no_ship_text"], "You command no ship.");
    return { ...NO_PLAN, title };
  }
  const name = said(ship["hull_name"]);
  const file = gateButton(ship, "can_order");
  if (ship["orders_plan"] === undefined) return { ...NO_PLAN, title: `Whether a sailing plan is filed for the ${name} is unknown.`, file };
  if (ship["orders_plan"] === null) {
    return { ...NO_PLAN, title: `You have filed no sailing plan for the ${name}.`, file, free: CONSTANTS.max_sailing_orders };
  }
  const plan = asRow(ship["orders_plan"]);
  if (plan["record_unreadable"] === true) return { ...NO_PLAN, title: `The sailing plan of the ${name} cannot be read.`, file };

  const state = said(plan["state"]);
  const most = numberIn(plan["max_step_count"]);
  const left = numberIn(plan["unfinished_step_count"]);
  const all = numberIn(plan["total_step_count"]);
  const finished = all !== null && left !== null && all > left ? `, ${all - left} finished` : "";
  const steps = `${left ?? UNKNOWN} of ${most ?? UNKNOWN} steps`;
  const running = state === "running";
  return {
    title: `Sailing plan of the ${name}, revision ${said(plan["rev"])}: ${state}. ${steps}${finished}.`,
    state,
    nextDue: `Next due: ${said(asRow(plan["next_due"])["text"])}`,
    steps: stepsOf(plan, numberIn(view.frame["now_utc"])),
    acts: [
      running
        ? act("Pause", gateButton(plan, "can_pause"), "+ship/order pause")
        : act("Resume", gateButton(plan, "can_resume"), "+ship/order resume"),
      act("Clear", file, "+ship/order clear"),
    ],
    clearNames: `strikes the whole sailing plan (${steps}${finished}, revision ${said(plan["rev"])})`,
    file,
    free: most === null || left === null ? null : Math.max(0, most - left),
    forecastsFromUtc: numberIn(plan["forecasts_from_utc"]),
  };
}

/** Why the passage of the commanded ship stopped, or null for a ship that was not stopped. */
export function stoppedText(view: SectionView): string | null {
  if (view.state !== "data") return null;
  const text = asRow(listOf(view.data)?.find((row) => row["is_commanded"] === true)?.["voyage"])["stopped_text"];
  return typeof text === "string" && text ? text : null;
}

/**
 * The ports that a departure can be filed for: those that she can clear for now, and every port once she leaves from
 * another one first. The server checks the route from there.
 */
export function departPorts(plan: SailingPlan, underWay: boolean, clears: readonly Destination[]): { venue: string; name: string }[] {
  const later = underWay || plan.steps.some((step) => step.what["kind"] === "depart");
  const others = later ? PORT_IDS.filter((id) => !clears.some((port) => port.venue === id)) : [];
  return [...clears, ...others.map((id) => ({ venue: id, name: portRef(id)?.name ?? id }))];
}

const STATE_WORDS: Record<string, string> = { inflight: "at the counter" };

function stepsOf(plan: Row, now: number | null): SailingStep[] {
  const rows = listOf(plan["steps"]) ?? [];
  const next = asRow(plan["next_due"]);
  return rows.map((row, index) => {
    const id = said(row["id"]);
    const summary = said(row["summary"], UNKNOWN);
    const isNext = row["id"] === next["step_id"];
    const state = said(row["state"]);
    const waits = `waits for order ${said(rows[index - 1]?.["id"] ?? next["step_id"], UNKNOWN)}`;
    const forecast = asRow(row["forecast"]);
    const [units, unitMinor] = [numberIn(forecast["units"]), numberIn(forecast["unit_price_minor"])];
    return {
      id,
      head: `${id}. ${summary}`,
      state: isNext && state === "pending" ? "next" : (STATE_WORDS[state] ?? state),
      where: whereOf(row["port_name"]),
      why: isNext ? whyNext(asRow(plan["hold"]), next, now) : waits,
      forecast: forecastWords(row),
      acts: [
        act("Up", gateButton(row, "can_move"), moveTo(row, rows[index - 1])),
        act("Down", gateButton(row, "can_move"), moveTo(row, rows[index + 1])),
        act("Skip", gateButton(row, "can_skip"), `+ship/order skip ${id}`),
        act("Strike", gateButton(row, "can_strike"), `+ship/order del ${id}`),
      ],
      strikeNames: `strikes "${summary}"`,
      moveNames: { ...(index === 1 && leavesFirst(row, "Up")), ...(index === 0 && leavesFirst(rows[1], "Down")) },
      what: asRow(row["what"]),
      venue: typeof row["venue"] === "string" ? row["venue"] : null,
      trade: units === null || row["forecast"] === null ? null : { units, unitMinor: unitMinor ?? 0 },
    };
  });
}

/** What the move `label` does when it puts `row` first and that is a departure. */
const leavesFirst = (row: Row | undefined, label: string): Record<string, string> =>
  asRow(row?.["what"])["kind"] === "depart"
    ? { [label]: `puts "${said(row?.["summary"], UNKNOWN)}" first, and she leaves when it is due` }
    : {};

/** Null is a port that nobody knows before she docks. */
const whereOf = (port: unknown): string =>
  port === undefined ? "its port is unknown" : `at ${said(port, "a port that nobody can name yet")}`;

/** To the place of the step beside it. A finished step between the two is not on the list. */
function moveTo(row: Row, beside: Row | undefined): string | null {
  const place = numberIn(beside?.["position"]);
  const first = numberIn(row["move_min"]);
  const last = numberIn(row["move_max"]);
  if (place === null || first === null || last === null || place < first || place > last) return null;
  return `+ship/order move ${said(row["id"])}=${place}`;
}

/** What the step waits for that the plan does next. */
function whyNext(hold: Row, next: Row, now: number | null): string {
  const reason = said(hold["reason"]);
  const due = numberIn(next["due_utc"]);
  switch (next["state"]) {
    case "held":
      return `held: ${reason}`;
    case "paused":
      return "waits while the plan is paused";
    case "inflight":
      return "is being carried out";
  }
  if (hold["retry"] === true) return `tries again by itself: ${reason}`;
  switch (next["state"]) {
    case "next_tick":
      return "runs on the next tick";
    case "scheduled":
      return due !== null && now !== null && due <= now ? "leaves on the next tick" : "waits for its hour of departure";
    case "waiting":
      if (next["waits_for"] === "parking") return "waits until her rigs are parked";
      if (next["waits_for"] === "docking") return `waits until she docks${due === null ? "" : ", and for its hour of departure"}`;
  }
  return `waits for: ${UNKNOWN}`;
}

/** Why `count` more steps cannot be filed now, or null when they can. */
export function whyNotFiled(plan: SailingPlan, count: number): string | null {
  if (plan.free === null) {
    return plan.state ? "How many more steps fit into the sailing plan is unknown." : plan.title || "The sailing plan was not read yet.";
  }
  if (plan.file.disabled) return plan.file.reason ?? UNKNOWN;
  if (plan.free < count) return `The sailing plan has room for ${plan.free} more, and this needs ${count}.`;
  return null;
}

/** The market where the plan leaves her, or `here`. */
export function planEndsAt(steps: readonly SailingStep[], here: string | null | undefined): string {
  const last = steps.filter((step) => step.what["kind"] === "depart").at(-1);
  const to = asRow(last?.what["to"])["venue"];
  return resolveCanonicalVenuePortId(typeof to === "string" ? to : (here ?? ""));
}

/**
 * What the buys and sales of the plan cost and bring, from what each step is and not from its words. The server's
 * forecast counts where there is one. Behind the next departure it is the daily bulletin.
 */
export function planProfit(
  steps: readonly SailingStep[],
  trade: Pick<PortTradeSnapshot, "asks" | "bids" | "marketBulletins" | "venueId" | "hullPort"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
): { spentMinor: number; earnedMinor: number; netMinor: number; text: string } | null {
  let port = resolveCanonicalVenuePortId(trade?.venueId || trade?.hullPort || "");
  // One hold through the whole plan: a buy adds to it and a sale takes from it (53a B-333).
  const aboard = new Map<string, number>();
  for (const line of stowage?.cargoLines ?? []) {
    if (!line || line.qty <= 0) continue;
    const good = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (good) aboard.set(good, (aboard.get(good) ?? 0) + line.qty);
  }
  const spent = { count: 0, minor: 0 };
  const earned = { count: 0, minor: 0 };
  for (const { what, venue, trade: told } of steps) {
    if (venue) port = resolveCanonicalVenuePortId(venue);
    if (what["kind"] === "depart") port = resolveCanonicalVenuePortId(said(asRow(what["to"])["venue"]));
    const buys = what["kind"] === "buy";
    if (!buys && what["kind"] !== "sell") continue;
    const good = canonicalCargoGoodSlug(said(what["good"]));
    if (!good || good === "propellant" || good === "provisions") continue;
    const held = aboard.get(good) ?? 0;
    const wanted = numberIn(what["qty"]) ?? (what["qty"] === "all" ? held : 0);
    if (wanted <= 0) continue;
    const board = buys ? resolveOrderPortAsk(port, good, trade) : resolveOrderPortBid(port, good, trade, wanted);
    const limit = numberIn(what[buys ? "max_unit_price_minor" : "min_unit_price_minor"]);
    const refused = limit !== null && (buys ? board.unitMinor > limit : board.unitMinor < limit);
    const unitMinor = told ? told.unitMinor : refused ? 0 : board.unitMinor;
    if (unitMinor <= 0) continue;
    const units = told ? told.units : Math.min(wanted, board.qty, buys ? wanted : held);
    const side = buys ? spent : earned;
    side.count += 1;
    side.minor += unitMinor * units;
    aboard.set(good, buys ? held + units : Math.max(0, held - units));
  }
  if (spent.count + earned.count === 0) return null;
  const netMinor = earned.minor - spent.minor;
  const credits = (minor: number): string => `${Math.round(minor / 100)}cr`;
  const parts = [
    ...(spent.count > 0 ? [`buys for about ${credits(spent.minor)}`] : []),
    ...(earned.count > 0 ? [`sells for about ${credits(earned.minor)}`] : []),
  ];
  const net = parts.length === 2 ? `, ${netMinor < 0 ? "-" : "+"}${credits(Math.abs(netMinor))} before fuel, stores and duty` : "";
  return { spentMinor: spent.minor, earnedMinor: earned.minor, netMinor, text: `The plan ${parts.join(" and ")}${net}.` };
}
