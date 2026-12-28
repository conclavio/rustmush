// A sailing plan that is filed whole (doc 53 units CL.7 and CL.34, ruling Q-53-8). A button puts a run of orders here,
// the player sees and changes its price limits, and the game takes all of them or none.
//
// The server says what a plan would spend (`+ship/order check`), and its answer comes as the pushed frame `port.plan`.
// The second press is this client's own (Q-53-7): a plan that neither buys nor departs is filed as soon as the check is
// good. The twin is `TacSimPlanDraft.cs`, and `fixtures/plan_draft.json` has the words of both. The terminal files no
// runs.

import type { Departing } from "../tacsim/departure";
import { forecastWords } from "../tacsim/forecast";
import { inOwnTime } from "../tacsim/ownTime";
import { asRow, listOf, numberIn, said, type Row } from "../tacsim/worldFeeds";

export const PLAN_FEED = "port.plan";
/** No answer to the last orders that were sent to be filed was seen, and the sailing plan is another one now. */
export const MAY_BE_FILED =
  "The sailing plan has changed since orders were last sent to be filed, so those may be filed already. Look at the plan before you file these.";
/** How long the store waits for the frame. */
export const PLAN_ANSWER_MS = 5_000;

export interface DraftOrder {
  /** The order without its price limit, as `+ship/order` takes it. */
  text: string;
  /** `max` of a buy and `min` of a sale, and null for an order that has no price. */
  limitWord: "max" | "min" | null;
  /** The limit in credits for each unit, as it was typed. "" is none. */
  limit: string;
}

export interface PlanAnswer {
  filed: boolean;
  /** Whether it can be filed as it stands. */
  good: boolean;
  /** Whether it is filed on a second press only. */
  asks: boolean;
  spends: boolean;
  departs: boolean;
  /** Its first departure, or null when there is none or nobody can say where to. */
  leaves: (Departing & { name: string; first: boolean }) | null;
  /** What the buys can cost and that she leaves, or why nothing can be filed. */
  summary: string;
  /** For each order what it is and what it would do now, or why it is refused. */
  rows: { head: string; note: string; refused: boolean }[];
  rev: number | null;
  from: string | null;
}

type State = "draft" | "checking" | "checked" | "filing" | "filed" | "no_answer";

/** The price limit is the player's to change, so it stands beside the order and not in it. */
export function draftOrder(command: string): DraftOrder {
  const order = command.trim().replace(/^\+ship\/order\s+/i, "");
  const kind = order.split(/\s+/)[0]?.toLowerCase();
  const limitWord = kind === "buy" ? "max" : kind === "sell" ? "min" : null;
  if (limitWord === null) return { text: order, limitWord, limit: "" };
  const limit = order.split(/\s+/).find((word) => word.startsWith(`${limitWord}=`));
  return { text: order.split(/\s+/).filter((word) => word !== limit).join(" "), limitWord, limit: limit?.slice(4) ?? "" };
}

/** Whether a limit can be sent: none, or whole credits. */
export const goodLimit = (limit: string): boolean => limit === "" || /^[1-9]\d{0,8}$/.test(limit);

export const orderText = ({ text, limitWord, limit }: DraftOrder): string =>
  limitWord && limit ? `${text} ${limitWord}=${limit}` : text;

export function planAnswer(raw: unknown): PlanAnswer | null {
  const frame = asRow(raw);
  const schema = asRow(frame["schema"]);
  if (schema["id"] !== PLAN_FEED || schema["version"] !== 1) return null;
  const orders = listOf(frame["orders"]) ?? [];
  const refused = numberIn(frame["refused_count"]);
  const own = (line: string): string => inOwnTime(line, numberIn(frame["now_utc"]) ?? 0);
  const whole = own(said(frame["refused_text"] ?? ""));
  const filed = frame["filed"] === true;
  const good = !whole && refused === 0;
  // An act that this client does not know is asked about too.
  const asks = frame["act_kind"] !== "plain";
  const spends = frame["act_kind"] === "spending";
  const at = orders.findIndex((row) => asRow(row["what"])["kind"] === "depart");
  const departs = at >= 0 || frame["act_kind"] === "ending";
  const leaves = leavesFor(asRow(orders[at]?.["what"]), at === 0);
  return {
    filed,
    good,
    asks,
    spends,
    departs,
    leaves,
    summary: whole || (good ? doesWords(frame, { filed, spends, departs, leaves }) : `${refused ?? "Some"} of ${orders.length} orders are refused, so none is filed.`),
    rows: orders.map((row) => {
      const why = own(said(row["refused_text"] ?? ""));
      const words = own(said(row["summary"] ?? "")) || said(row["typed_text"]);
      return { head: `${said(row["number"])}. ${words}`, note: why || (row["forecast"] ? forecastWords(row) : ""), refused: why !== "" };
    }),
    rev: numberIn(frame["rev"]),
    from: typeof asRow(frame["from"])["venue"] === "string" ? (asRow(frame["from"])["venue"] as string) : null,
  };
}

function leavesFor(what: Row, first: boolean): PlanAnswer["leaves"] {
  const to = asRow(what["to"]);
  if (typeof to["venue"] !== "string") return null;
  const arrive = arriveFor(what);
  const fuel = numberIn(what["fuel_t"]);
  return {
    to: to["venue"],
    via: typeof what["via"] === "string" ? what["via"] : null,
    throttle: numberIn(what["throttle_permille"]),
    ...(arrive === null ? {} : { arrive }),
    ...(fuel === null ? {} : { fuel }),
    hasHour: what["when"] !== "now",
    filed: true,
    name: said(to["port_name"]),
    first,
  };
}

/** When a filed departure is to be there, as `arrive=` takes it for the passage that is shown. See `voyageOf`. */
function arriveFor(what: Row): string | null {
  const [after, at, leaves] = [numberIn(what["arrive_after_utc_secs"]), numberIn(what["arrive_utc"]), numberIn(what["not_before_utc"])];
  const span = after ?? (at !== null && leaves !== null ? at - leaves : null);
  if (span !== null) return `+${Math.max(1, Math.round(span / 60))}m`;
  return at === null ? null : new Date(at * 1_000).toISOString().slice(11, 16);
}

function doesWords(frame: Row, { filed, spends, departs, leaves }: Pick<PlanAnswer, "filed" | "spends" | "departs" | "leaves">): string {
  if (filed) return "Filed on the sailing plan.";
  const parts = [
    ...(spends ? [spendWords(frame)] : []),
    ...(departs ? [`She leaves${leaves ? ` for ${leaves.name}` : ""} by herself when it is due, also while you are logged off.`] : []),
  ];
  return parts.join(" ") || "It buys nothing.";
}

function spendWords(frame: Row): string {
  const open = numberIn(frame["unlimited_buy_count"]) ?? 0;
  if (frame["most_minor"] === null) return "The buys have no price limit, so they pay what the board asks.";
  const most = said(frame["most_text"]);
  return open === 0
    ? `The buys spend ${most} at most.`
    : `The buys with a price limit spend ${most} at most. ${open} without one pay what the board asks.`;
}

export class PlanDraftStore {
  label = $state("");
  orders = $state<DraftOrder[]>([]);
  answer = $state<PlanAnswer | null>(null);
  state = $state<State>("draft");
  #sent: string[] = [];
  /** Orders were filed for this revision, and no answer to them was seen yet. It outlives the run itself, since the same
   *  button makes the same run again. It holds until the server says what became of them. */
  #lost = $state<{ rev: number | null } | null>(null);
  #timer: ReturnType<typeof setTimeout> | null = null;

  constructor(private send: (command: string) => void) {}

  get open(): boolean {
    return this.orders.length > 0;
  }

  get busy(): boolean {
    return this.state === "checking" || this.state === "filing";
  }

  /** Whether the next press files it. */
  get canFile(): boolean {
    return this.state === "checked" && this.answer?.good === true;
  }

  get badLimit(): boolean {
    return this.orders.some((order) => !goodLimit(order.limit));
  }

  /** What the window says of it. */
  get words(): string {
    switch (this.state) {
      case "checking":
        return "The game was asked what it would do.";
      case "filing":
        return "It was sent.";
      case "no_answer":
        return "The game did not answer. The log has what it said.";
      case "draft":
        return this.badLimit ? "A price limit is a whole number of credits, or nothing." : "Nothing is filed yet.";
    }
    return `${this.#lost ? `${MAY_BE_FILED} ` : ""}${this.answer?.summary ?? ""}`;
  }

  /** Puts a run of `+ship/order` commands here and asks what it would do. */
  start(label: string, commands: readonly string[]): void {
    if (commands.length === 0) return;
    this.close();
    this.label = label;
    this.orders = commands.map(draftOrder);
    this.check();
  }

  setLimit(index: number, limit: string): void {
    const order = this.orders[index];
    if (!order || this.busy || this.state === "filed" || order.limit === limit.trim()) return;
    order.limit = limit.trim();
    this.answer = null;
    this.state = "draft";
  }

  check(): void {
    if (!this.open || this.busy || this.badLimit) return;
    this.answer = null;
    this.#transmit("checking", "check");
  }

  file(): void {
    if (!this.canFile || !this.answer) return;
    const { rev, from } = this.answer;
    this.#lost = { rev };
    this.#transmit("filing", `file${rev === null ? "" : ` rev=${rev}`}${from === null ? "" : ` from=${from}`}`);
  }

  /** Another character can come: nothing that was filed counts for them. */
  forget(): void {
    this.close();
    this.#lost = null;
  }

  close(): void {
    this.#stop();
    this.orders = [];
    this.answer = null;
    this.state = "draft";
    this.label = "";
  }

  /** A `port.plan` frame. One that answers another command than the last of this store is not taken. */
  observe(raw: unknown): void {
    const act = asRow(raw)["act"];
    const answer = planAnswer(raw);
    // The answer to a plan that was filed counts even when it comes late.
    const late = this.state === "no_answer" && this.#lost !== null;
    if (!answer || !(this.busy || late) || act !== (this.state === "checking" ? "check" : "file")) return;
    const typed = (listOf(asRow(raw)["orders"]) ?? []).map((row) => row["typed_text"]);
    if (typed.length > 0 && typed.join(";") !== this.#sent.join(";")) return;
    this.#stop();
    this.answer = answer;
    this.state = answer.filed ? "filed" : "checked";
    if (act === "file" || this.#lost?.rev === answer.rev) this.#lost = null;
    // A plan that neither spends nor departs needs no second press, unless it may be filed already.
    if (act === "check" && answer.good && !answer.asks && !this.#lost) this.file();
  }

  #transmit(state: State, act: string): void {
    this.#stop();
    this.state = state;
    this.#sent = this.orders.map(orderText);
    this.#timer = setTimeout(() => {
      this.state = "no_answer";
    }, PLAN_ANSWER_MS);
    this.send(`+ship/order ${act} ${this.#sent.join("; ")}`);
  }

  #stop(): void {
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = null;
  }
}
