// How far a step of a quest has come, as the server counts it, and what an order at the works needs next (plan PT9).
// The terminal's twin is `tui/quests/progress.rs`, and `fixtures/quest_progress_words.json` holds both to the same words.

import type { QuestCheckpointView } from "../stores/quests.svelte";
import { amount } from "./fullHold";
import { CONSTANTS, goodRef, RECIPES, type RecipeRef } from "./reference";
import { clockLeft } from "./rigDoing";
import { asRow, listOf, numberIn, type Row } from "./worldFeeds";

/** `progress` of a step: what the server counts now, of how many, and what is on its way. */
export interface StepProgress {
  have: number;
  need: number;
  /** Agreed and not settled, or runs that are ordered and not collected. */
  pending: number;
  /** `buy` or `sell` for a trade, and `order`, `supply`, `working` or `collect` for an order at the works. */
  stage: string;
}

type Step = Pick<QuestCheckpointView, "checked" | "liveReady" | "objective" | "progress">;

export function readProgress(raw: unknown): StepProgress | null {
  const { have, need, pending, stage } = asRow(raw);
  if (typeof have !== "number" || typeof need !== "number") return null;
  return { have, need, pending: numberIn(pending) ?? 0, stage: typeof stage === "string" ? stage : "" };
}

const DEEDS: Readonly<Record<string, string>> = {
  market_purchase: "bought",
  market_sale: "sold",
  surface_mine: "mined",
  works_order: "collected",
};

/** What the numbers of a step count, or null for a step that is met or that the server does not count. */
function deedOf({ checked, liveReady, objective, progress }: Step): string | null {
  if (checked || liveReady || !objective || !progress) return null;
  return objective.kind === "trade" ? (progress.stage === "buy" ? "bought" : "sold") : (DEEDS[objective.kind] ?? null);
}

/** Whether the server counts sales for the step now. */
export const countsSales = (step: Step): boolean => deedOf(step) === "sold";

/** Whether a purchase or a sale for the step is agreed and not settled. There is nowhere to go meanwhile. */
export function isSettling(step: Step): boolean {
  const deed = deedOf(step);
  return (deed === "bought" || deed === "sold") && step.progress!.pending > 0;
}

/** `12/20 sold`, or `Sold, payment settling...`. Null when the server does not count the step. */
export function progressWords(step: Step): string | null {
  const deed = deedOf(step);
  if (!deed) return null;
  const { have, need, pending } = step.progress!;
  if (!isSettling(step)) return `${have}/${need} ${deed}`;
  const agreed = have + pending;
  const words = agreed < need ? `${agreed}/${need} ${deed}` : deed[0]!.toUpperCase() + deed.slice(1);
  return `${words}, payment settling...`;
}

// ---- An order at the works ----------------------------------------------------------------------

/** What the works feed says of the player's orders, with the game's clock at the answer. */
export interface WorksFacts {
  orders: unknown;
  /** `now_ic` of that answer. */
  answeredIc: unknown;
  nowIc: number | null;
}

/** The player's own open orders of the recipe, the newest first, no more of them than the quest waits for. */
function ordersFor(orders: unknown, recipe: string, runs: number): Row[] {
  const out: Row[] = [];
  let left = runs;
  for (const order of listOf(orders) ?? []) {
    const isOurs = order["is_requester"] !== false && asRow(order["beneficiary"])["kind"] !== "organization";
    if (left <= 0 || (order["closed"] ?? null) !== null || order["recipe"] !== recipe || !isOurs) continue;
    out.push(order);
    left -= numberIn(order["quantity"]) ?? 1;
  }
  return out;
}

/** `20 t of metals and 5 t of carbon ore`. The quests name goods so, and the board by their labels. */
function goods(rows: ReadonlyMap<string, number>): string {
  const said = [...rows].filter(([, qty]) => qty > 0).map(([good, qty]) => `${amount(qty, goodRef(good)?.unit ?? "t")} of ${good.replaceAll("_", " ")}`);
  return said.length < 2 ? said.join("") : `${said.slice(0, -1).join(", ")} and ${said.at(-1)}`;
}

/** What the orders still lack, by the bill of each. Null when nobody has said. */
function lacking(orders: readonly Row[]): Map<string, number> | null {
  const out = new Map<string, number>();
  for (const order of orders.filter((it) => it["phase"] === "booked")) {
    for (const { good, shortfall } of listOf(order["bill"]) ?? []) {
      if (typeof good === "string" && typeof shortfall === "number") out.set(good, (out.get(good) ?? 0) + shortfall);
    }
  }
  return [...out.values()].some((qty) => qty > 0) ? out : null;
}

/** When the first of the orders that are worked on is done, by the clock of the game: a slot does so many units in a day. */
function readyIc(orders: readonly Row[], answeredIc: unknown): number | null {
  if (typeof answeredIc !== "number") return null;
  const ends = orders.flatMap(({ phase, progress_units: done, total_units: total }) =>
    phase === "running" && typeof done === "number" && typeof total === "number"
      ? [answeredIc + ((total - done) * 86_400) / CONSTANTS.work_units_per_day]
      : [],
  );
  return ends.length > 0 ? Math.min(...ends) : null;
}

/** What the player does now for an order at the works, by its stage. Null for another step, or an older server. */
export function worksWords(step: Step, facts: WorksFacts | null = null): string | null {
  const { objective, progress } = step;
  if (objective?.kind !== "works_order" || deedOf(step) === null || !progress) return null;
  const recipe = (RECIPES as Readonly<Record<string, RecipeRef>>)[objective.recipe];
  const { have, need, pending, stage } = progress;
  const orders = facts ? ordersFor(facts.orders, objective.recipe, pending) : [];
  switch (stage) {
    case "order": {
      const runs = Math.max(1, need - have - pending);
      const label = recipe ? recipe.label.toLowerCase() : objective.recipe.replaceAll("_", " ");
      return `Order ${runs} ${runs === 1 ? "run" : "runs"} of ${label}`;
    }
    case "supply": {
      const bill = lacking(orders) ?? new Map(recipe?.inputs.map(({ good, qty }) => [good, qty * pending]));
      return `Bring ${goods(bill) || "what the order still needs"} to the works`;
    }
    case "working": {
      const time = clockLeft(readyIc(orders, facts?.answeredIc), facts?.nowIc ?? null);
      return `The works is busy${time ? `: ready in ${time}` : ""}`;
    }
    case "collect": {
      const done = orders.filter((order) => order["phase"] === "delivered");
      const runs = done.length > 0 ? done.reduce((sum, order) => sum + (numberIn(order["quantity"]) ?? 1), 0) : pending;
      const made = recipe && runs > 0 ? goods(new Map([[recipe.output, recipe.output_qty * runs]])) : "";
      return `Collect ${made || "what the works made"}`;
    }
    default:
      return null;
  }
}

/** The line that tells the player what to do now, when the progress of the step says it better than its title. */
export const stepWords = (step: Step, facts: WorksFacts | null = null): string | null =>
  isSettling(step) ? progressWords(step) : worksWords(step, facts);
