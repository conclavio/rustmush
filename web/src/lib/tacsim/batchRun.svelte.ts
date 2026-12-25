import type { PortFeedStore } from "../stores/portFeeds.svelte";
import { INDUSTRY_FEED } from "./bayDesk";
import { letGo, mayGo } from "./secondPress.svelte";
import { PORT_TRADE_FEED } from "./trade";
import { EVERY_ORDER } from "./worksDesk";
import { asRow, FINANCE_FEED, listOf, said, type Row } from "./worldFeeds";

/** How long an act may take to show in its section. An act that ends in a later tick shows with a hint. */
export const ACT_MS = 8_000;

/** What a kind of act changes, and what says that it cannot go out. */
interface Kind {
  readonly feed: string;
  readonly section: string;
  readonly params?: typeof EVERY_ORDER;
  /** It reads differently once the act is done. `id` is the number in the command. */
  readonly reads: (data: unknown, id: string) => unknown;
  /** Whether the act is done, for one that a mere change does not show. `before` is what `reads` gave, as JSON. */
  readonly done?: (data: unknown, before: string) => boolean;
  /** Why the act cannot go out now, by its gate, or null. */
  readonly blocked?: (data: unknown, id: string) => string | null;
}

const GONE = "It is no longer on the list.";
const rowOf = (data: unknown, id: string): Row | undefined => listOf(data)?.find((row) => said(row["id"]) === id);
/** An act on a row that its gate `can_…` lets through. */
function gated(act: string): Kind["blocked"] {
  return (data, id) => {
    const row = rowOf(data, id);
    if (!row) return GONE;
    return row[`can_${act}`] === true ? null : said(row[`${act}_blocked_text`], "It cannot be done now.");
  };
}
const hold: Kind = {
  feed: PORT_TRADE_FEED,
  section: "ship",
  reads: (data) => {
    const stowage = asRow(asRow(data)["stowage"]);
    return [stowage["items"], stowage["supplies"]].map((list) =>
      (Array.isArray(list) ? list : []).map((item) => [asRow(item)["good"], asRow(item)["qty"]]),
    );
  },
};
const collected: Kind = {
  feed: INDUSTRY_FEED,
  section: "orders",
  params: EVERY_ORDER,
  // While its goods are on the way, the order is `settling` and the act is not over.
  reads: (data, id) => {
    const row = rowOf(data, id);
    return row !== undefined && (row["can_collect"] === true || row["settling"] === true);
  },
  blocked: gated("collect"),
};

const KINDS: Readonly<Record<string, Kind>> = {
  "+market/withdraw": {
    feed: FINANCE_FEED,
    section: "my_listings",
    reads: (data, id) => rowOf(data, id)?.["can_withdraw"] === true,
    blocked: gated("withdraw"),
  },
  "+market/accept": {
    feed: FINANCE_FEED,
    section: "my_orders",
    reads: (data, id) => rowOf(data, id)?.["state"] === "open",
    blocked: (data, id) => (rowOf(data, id)?.["state"] === "open" ? null : GONE),
  },
  // A purchase leaves a paid order with a new number. A refused one can leave an open order, and that can push an
  // old one off the end of the list.
  "+market/buy": {
    feed: FINANCE_FEED,
    section: "my_orders",
    reads: (data) => Math.max(0, ...(listOf(data) ?? []).map((row) => Number(row["id"]))),
    done: (data, before) => (listOf(data) ?? []).some((row) => row["state"] !== "open" && Number(row["id"]) > Number(before)),
  },
  "+market/sell": hold,
  "@inv/move": hold,
  "+works/collect": collected,
  "+yard/collect": collected,
};

interface Act {
  readonly cmd: string;
  readonly id: string;
  readonly kind: Kind;
  /** The press that began the run has asked for it, or it needs none. */
  readonly mayGo: boolean;
}

function stepOf(cmd: string): Omit<Act, "mayGo"> {
  const [verb = "", rest = ""] = cmd.trim().split(/\s+/);
  const kind = KINDS[verb];
  if (!kind) throw new Error(`no section shows that ${verb} is done`);
  return { cmd: cmd.trim(), id: /\d+/.exec(rest)?.[0] ?? "", kind };
}

/**
 * **Several acts, sent one by one** (doc 53 unit CL.41): the server takes one act of a player at a time. An act goes
 * out, its section is asked for, and the next goes when the answer shows that it is done. One that does not show in
 * time, or whose gate is closed, stops the run, and nothing more of it is sent. No line of the server is read. The
 * twin is `TacSimBatchCommandQueue` in Unity.
 */
export class BatchRun {
  /** Whether a run is on. */
  out = $state(false);
  #acts: readonly Act[] = [];
  #sent = 0;
  /** What the section of the act that is out said before it. Null while the next act waits for its section. */
  #before: string | null = null;
  #timer: ReturnType<typeof setTimeout> | null = null;
  #hide: () => void = () => {};
  #send: (cmd: string) => void = () => {};
  #onEnd: (stopped: string | null) => void = () => {};

  constructor(private feeds: () => PortFeedStore | undefined) {}

  /**
   * Begins, unless a run is on. `onEnd` hears how many went out and what was not sent, or null when there is
   * nothing to tell.
   */
  start(commands: readonly string[], send: (cmd: string) => void, onEnd: (stopped: string | null) => void): boolean {
    const feeds = this.feeds();
    if (this.out || !feeds || commands.length === 0) return false;
    this.#acts = commands.map((cmd) => ({ ...stepOf(cmd), mayGo: mayGo(cmd) }));
    this.#sent = 0;
    this.#before = null;
    this.#send = send;
    this.#onEnd = onEnd;
    this.out = true;
    const kinds = [...new Set(this.#acts.map((act) => act.kind))];
    this.#hide = feeds.showAll(kinds.map((kind) => [kind.feed, [kind.section], kind.params] as const));
    this.#next();
    return true;
  }

  /** An answer of a feed came. */
  read(): void {
    if (!this.out) return;
    if (this.#before === null) return this.#next();
    const { kind, id } = this.#acts[this.#sent - 1]!;
    const data = this.#section(kind);
    if (data === null) return;
    if (!(kind.done?.(data, this.#before) ?? JSON.stringify(kind.reads(data, id)) !== this.#before)) return;
    this.#before = null;
    this.#next();
  }

  /** Ends the run for a reason of the client's own. Nobody is told without one, or when all of it went out. */
  stop(reason: string | null): void {
    if (this.out) this.#end(reason !== null && this.#sent < this.#acts.length ? this.#told(reason) : null);
  }

  #next(): void {
    const act = this.#acts[this.#sent];
    if (!act) return this.#end(null);
    this.#wait("The game did not answer.");
    const data = this.#section(act.kind);
    if (data === null) return;
    const blocked = act.kind.blocked?.(data, act.id) ?? null;
    if (blocked !== null) return this.#end(this.#told(blocked));
    this.#before = JSON.stringify(act.kind.reads(data, act.id));
    this.#sent += 1;
    this.#wait("The game does not show that the last one was done.");
    if (act.mayGo) letGo([act.cmd]);
    this.#send(act.cmd);
    this.feeds()?.refresh(act.kind.feed, [act.kind.section]);
  }

  /** The section of a kind of act, or null until there is an answer that is not old. */
  #section(kind: Kind): unknown {
    const view = this.feeds()?.view(kind.feed, kind.section, kind.params);
    return view?.state === "data" && !view.old ? view.data : null;
  }

  #wait(reason: string): void {
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = setTimeout(() => this.#end(this.#told(reason)), ACT_MS);
  }

  #told(reason: string): string {
    const left = this.#acts.slice(this.#sent).map((act) => act.cmd);
    const went = `${reason} ${this.#sent} of ${this.#acts.length} went out.`;
    return left.length === 0 ? went : `${went} Not sent: ${left.join(", ")}.`;
  }

  #end(stopped: string | null): void {
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = null;
    this.out = false;
    this.#acts = [];
    this.#hide();
    this.#onEnd(stopped);
  }
}
