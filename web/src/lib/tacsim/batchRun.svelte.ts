import type { PortFeedStore } from "../stores/portFeeds.svelte";
import { INDUSTRY_FEED } from "./bayDesk";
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
  // A purchase leaves an order that is paid. One whose price has moved leaves an open one.
  "+market/buy": {
    feed: FINANCE_FEED,
    section: "my_orders",
    reads: (data) => (listOf(data) ?? []).filter((row) => row["state"] !== "open").map((row) => row["id"]),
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
}

function actOf(cmd: string): Act {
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
    this.#acts = commands.map(actOf);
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
    const now = this.#section(this.#acts[this.#sent - 1]!);
    if (now === null || now.said === this.#before) return;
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
    const section = this.#section(act);
    if (section === null) return;
    if (section.blocked !== null) return this.#end(this.#told(section.blocked));
    this.#before = section.said;
    this.#sent += 1;
    this.#wait("The game does not show that the last one was done.");
    this.#send(act.cmd);
    this.feeds()?.refresh(act.kind.feed, [act.kind.section]);
  }

  /** What the act's section says, or null until there is an answer that is not old. */
  #section({ kind, id }: Act): { said: string; blocked: string | null } | null {
    const view = this.feeds()?.view(kind.feed, kind.section, kind.params);
    if (view?.state !== "data" || view.old) return null;
    return { said: JSON.stringify(kind.reads(view.data, id)), blocked: kind.blocked?.(view.data, id) ?? null };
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
