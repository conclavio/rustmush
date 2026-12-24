// `hulls` of `port.fleet` for the tests of the filed sailing plan (doc 53 unit CL.33).

import type { SectionView } from "../stores/portFeeds.svelte";
import { sailingPlan, type SailingPlan } from "../tacsim/sailingPlan";
import { list } from "./heldFeeds";
import { sample } from "./recordedServer";

type Row = Record<string, unknown>;

/** The `hulls` of a sample file, with the values of `set` put into it and those of `drop` taken out. */
export function sampledHulls(file: string, set: Row = {}, drop: readonly string[] = []): SectionView {
  const frame = sample(`${file}.json`);
  const at = (pointer: string): [Row, string] => {
    const keys = pointer.split("/").slice(1);
    const last = keys.pop()!;
    return [keys.reduce((node, key) => node[key] as Row, frame as Row), last];
  };
  for (const [pointer, value] of Object.entries(set)) {
    const [node, key] = at(pointer);
    node[key] = value;
  }
  for (const pointer of drop) {
    const [node, key] = at(pointer);
    delete node[key];
  }
  return { state: "data", data: frame["hulls"], frame, old: false, trouble: null };
}

/** The ship that the player commands, with the plan that they filed for her. */
export const shipWith = (plan: Row | null = null, over: Row = {}): Row =>
  list({
    hull_id: "#99", hull_name: "Starling", is_commanded: true, can_order: true, order_blocked_text: null, orders_plan: plan, ...over,
  });

/** One step that can be edited, at the market `venue`. */
export const step = (id: number, summary: string, what: Row, venue: string | null = null, over: Row = {}): Row => ({
  id, summary, what, venue, port_name: venue, state: "pending", forecast: null,
  can_strike: true, strike_blocked_text: null, can_skip: true, skip_blocked_text: null, can_move: true, move_blocked_text: null, ...over,
});

/** A plan with these steps, of which the first is next. */
export function planOf(steps: readonly Row[], over: Row = {}): Row {
  const rows = steps.map((row, index): Row => ({ position: index + 1, move_min: 1, move_max: steps.length, ...row }));
  const id = rows[0]?.["id"];
  return {
    record_unreadable: false, rev: 3, state: "running", hold: null, forecasts_from_utc: null, steps: list(...rows),
    can_pause: true, pause_blocked_text: null, can_resume: false, resume_blocked_text: "Nothing is held.",
    max_step_count: 16, unfinished_step_count: rows.length, total_step_count: rows.length,
    next_due: { step_id: id, state: "next_tick", due_utc: null, waits_for: null, text: `order ${String(id)} on the next tick.` },
    ...over,
  };
}

/** What the client makes of such a plan. */
export const filedPlan = (steps: readonly Row[], over: Row = {}): SailingPlan =>
  sailingPlan({ state: "data", data: shipWith(planOf(steps, over)), frame: {}, old: false, trouble: null });

export const buy = (good: string, qty: number | "fill", limit: number | null = null): Row => ({ kind: "buy", good, qty, max_unit_price_minor: limit });
export const sell = (good: string, qty: number | "all", limit: number | null = null): Row => ({ kind: "sell", good, qty, min_unit_price_minor: limit });
export const depart = (venue: string): Row => ({ kind: "depart", to: { port: `${venue}_port`, venue, port_name: venue } });
export const STOP: Row = { kind: "stop" };
