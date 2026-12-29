import type { PortFeedStore } from "../stores/portFeeds.svelte";
import { INDUSTRY_FEED } from "./bayDesk";
import { goodRef } from "./reference";
import { letGo, mayGo } from "./secondPress.svelte";
import { canonicalCargoGoodSlug, formatMinorCredits, isPartGood, PORT_TRADE_FEED } from "./trade";
import { EVERY_ORDER } from "./worksDesk";
import { asRow, FINANCE_FEED, listOf, said, type Row } from "./worldFeeds";

/** How long an act may take to show in its section. An act that ends in a later tick shows with a hint. */
export const ACT_MS = 8_000;
/**
 * How long the goods of a sale may take to leave before the next sale goes out without that. Until they have left, the
 * server may still have the last act in hand.
 */
export const HAND_OVER_MS = 2_000;
/** How often a sale goes out that does not show. */
const TRIES = 2;
/** How often the hold is asked for while every sale left has to wait. What they wait for has no hint. */
export const ASK_EVERY_MS = 5_000;
/** How long a run waits for the server to take more sales. They settle within two minutes. */
export const ROOM_MS = 180_000;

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

/** What a sale of the hold sells, for a run that sells all of it. */
export interface HoldSale {
  /** As `canonicalCargoGoodSlug` writes it. */
  readonly good: string;
  readonly label: string;
}

interface Act {
  readonly sale?: HoldSale;
  readonly cmd: string;
  readonly id: string;
  readonly kind: Kind;
  /** A sale before it took only a part of the good. */
  readonly isRest?: boolean;
  /** The press that began the run has asked for it, or it needs none. */
  readonly mayGo: boolean;
}

const itemsOf = (ship: unknown): Row[] => {
  const items = asRow(asRow(ship)["stowage"])["items"];
  return Array.isArray(items) ? items.map(asRow) : [];
};

const isOf = (row: Row, good: string): boolean => canonicalCargoGoodSlug(said(row["good"])) === good;

/** How much of a row of the hold is not sold. */
const unsoldOf = (row: Row): number => Number(row["qty"]) - Number(row["handing_over_qty"] ?? 0);

/** How much of a good lies in the hold, and how much of that is not sold. */
function heldOf(ship: unknown, good: string): { all: number; free: number } {
  let [all, sold] = [0, 0];
  for (const item of itemsOf(ship).filter((row) => isOf(row, good))) {
    all += Number(item["qty"]) || 0;
    sold += Number(item["handing_over_qty"]) || 0;
  }
  return { all, free: all - sold };
}

/** What was sold out of the hold, by the number of each sale: what the player gets for it, or null when the server does not say. */
const salesOf = (ship: unknown): Map<number, number> | null => {
  const sales = asRow(asRow(ship)["stowage"])["sales"];
  return Array.isArray(sales) ? new Map(sales.map(asRow).map((row) => [Number(row["id"]), Number(row["net_minor"])])) : null;
};

/** Why the sale of `good` into the bid `id` cannot go out now, and whether waiting is enough. Null when it can. */
function saleHeldUp(ship: unknown, good: string, id: string): { why: string; waits: boolean } | null {
  const bids = itemsOf(ship).filter((row) => isOf(row, good)).map((row) => asRow(row["bid_here"]));
  const bid = bids.find((one) => said(one["listing"]) === id);
  if (!bid) return { why: "Its bid takes no more of it.", waits: false };
  if (bid["can_sell"] !== false) return null;
  return { why: said(bid["sell_blocked_text"], "It cannot be sold now."), waits: bid["sell_waits"] === true };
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
 *
 * **The sales of a whole hold** go by their goods (plan PT15), and one of them does not stop the others. A sale is done
 * when its goods are out, or sold and on their way out. Where the server says that a sale has to wait, the run sells to
 * the others first, and then waits. A buyer that took only a part gets the rest too, if it takes more. One that cannot be
 * made is left out. The end says which ones, and why, or that every lot is sold and what they bring by `sales`.
 */
export class BatchRun {
  /** Whether a run is on. */
  out = $state(false);
  #acts: Act[] = [];
  /** How many acts the run began with. */
  #count = 0;
  /** What was not sold, and why. */
  #leftOut: string[] = [];
  /** The goods of a sale of the hold, those that were left out, and the newest sale before it. */
  #lots = new Set<string>();
  #unsold = new Set<string>();
  #soldBefore: number | null = null;
  /** The sale that is out: what the hold had of its good before, when it went, and how often. */
  #sale: { sale: HoldSale; act: Act; all: number; free: number; at: number; tries: number } | null = null;
  /** When the run stops waiting for the server to take more sales. */
  #roomUntil: number | null = null;
  #sent = 0;
  /** What the section of the act that is out said before it. Null while the next act waits for its section. */
  #before: string | null = null;
  #timer: ReturnType<typeof setTimeout> | null = null;
  #hide: () => void = () => {};
  #send: (cmd: string) => void = () => {};
  #onEnd: (stopped: string | null) => void = () => {};
  #onWait: (why: string) => void = () => {};

  constructor(private feeds: () => PortFeedStore | undefined) {}

  /**
   * Begins, unless a run is on. `onEnd` hears how many went out and what was not sent, or how the sale of a hold
   * went, or null when there is nothing to tell. `sales` names the goods of the commands that sell the whole hold,
   * and `onWait` hears it when those have to wait.
   */
  start(
    commands: readonly string[],
    send: (cmd: string) => void,
    onEnd: (stopped: string | null) => void,
    sales: ReadonlyMap<string, HoldSale> = new Map(),
    onWait: (why: string) => void = () => {},
  ): boolean {
    const feeds = this.feeds();
    if (this.out || !feeds || commands.length === 0) return false;
    this.#acts = commands.map((cmd) => ({ ...stepOf(cmd), mayGo: mayGo(cmd), sale: sales.get(cmd) }));
    this.#count = commands.length;
    this.#leftOut = [];
    this.#lots = new Set(this.#acts.flatMap((act) => (act.sale ? [act.sale.good] : [])));
    this.#unsold = new Set();
    this.#soldBefore = null;
    this.#sale = null;
    this.#roomUntil = null;
    this.#onWait = onWait;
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
    if (this.#sale) return this.#readSale();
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
    const isAllOut = this.#sent === this.#acts.length && this.#leftOut.length === 0;
    if (this.out) this.#end(reason !== null && !isAllOut ? this.#told(reason) : null);
  }

  #next(): void {
    const act = this.#acts[this.#sent];
    if (!act) return this.#end(this.#leftOut.length > 0 ? this.#told("The sale of the hold is over.") : this.#allSold());
    if (act.sale) return this.#nextSale();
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

  /** Sends the first sale that can go, and else waits or ends. */
  #nextSale(): void {
    const ship = this.#section(hold);
    if (ship === null) {
      const why = "The game did not answer.";
      return this.#roomUntil === null ? this.#wait(why) : this.#askAgain(why);
    }
    this.#soldBefore ??= Math.max(0, ...(salesOf(ship)?.keys() ?? []));
    let isHeldUp = false;
    for (let at = this.#sent; at < this.#acts.length; ) {
      const act = this.#acts[at]!;
      const now = act.sale ? saleHeldUp(ship, act.sale.good, act.id) : null;
      if (act.sale && now === null) {
        this.#acts.splice(at, 1);
        this.#acts.splice(this.#sent, 0, act);
        this.#sent += 1;
        this.#roomUntil = null;
        return this.#sendSale(act, act.sale, ship, 1);
      }
      if (now?.waits === false) {
        this.#leaveOut(act, now.why);
        this.#acts.splice(at, 1);
        continue;
      }
      isHeldUp ||= now !== null;
      at += 1;
    }
    if (!isHeldUp) return this.#next();
    if (this.#roomUntil === null) {
      this.#roomUntil = Date.now() + ROOM_MS;
      this.#onWait(`${this.#soldLots()} so far. The buyers are still settling the last sales, and the rest goes out by itself in a minute or two.`);
    }
    this.#askAgain("The buyers did not settle the last sales in time.");
  }

  /** Looks at the hold again in a while, or ends when the run has waited long enough. */
  #askAgain(why: string): void {
    if (Date.now() >= this.#roomUntil!) return this.#end(this.#told(why));
    this.#after(ASK_EVERY_MS, () => {
      this.#nextSale();
      if (this.out && this.#sale === null) this.feeds()?.refresh(hold.feed, [hold.section]);
    });
  }

  #sendSale(act: Act, sale: HoldSale, ship: unknown, tries: number): void {
    this.#sale = { sale, act, ...heldOf(ship, sale.good), at: Date.now(), tries };
    if (act.mayGo) letGo([act.cmd]);
    this.#send(act.cmd);
    this.feeds()?.refresh(hold.feed, [hold.section]);
    this.#after(HAND_OVER_MS, () => this.#readSale());
  }

  /** Goes on when the sale that is out is taken. One that does not show goes out once more, and then the others go on. */
  #readSale(): void {
    const { sale, act, all, free, at, tries } = this.#sale!;
    const waited = Date.now() - at;
    const ship = this.#section(hold);
    const now = ship === null ? null : heldOf(ship, sale.good);
    const isTaken = now !== null && now.free < free && (now.all < all || waited >= HAND_OVER_MS);
    if (!isTaken && waited < ACT_MS) {
      return this.#after((waited < HAND_OVER_MS ? HAND_OVER_MS : ACT_MS) - waited, () => this.#readSale());
    }
    if (ship === null) return this.#end(this.#told("The game did not answer."));
    this.#sale = null;
    if (!isTaken) {
      if (tries < TRIES && saleHeldUp(ship, sale.good, act.id) === null) return this.#sendSale(act, sale, ship, tries + 1);
      this.#leaveOut(act, "The game does not show that it was sold.");
    } else if (now.free > 0 && act.cmd.endsWith("=all")) {
      // A part sells by its number, and the player agreed to no more of them.
      this.#acts.splice(this.#sent, 0, { ...act, isRest: true });
      this.#count += 1;
    }
    this.#next();
  }

  /** The parts of the run that are in the hold and not sold: a part sells by its number. */
  #partsAboard(): Row[] {
    return itemsOf(this.#section(hold)).filter((row) => {
      const good = canonicalCargoGoodSlug(said(row["good"]));
      return isPartGood(good) && this.#lots.has(good) && unsoldOf(row) > 0;
    });
  }

  /** `16 of 17 lots are sold`. A lot that a buyer took only some of is not sold. */
  #soldLots(): string {
    const left = this.#acts.slice(this.#sent).flatMap((act) => (act.sale ? [act.sale.good] : []));
    const parts = this.#partsAboard().map((row) => canonicalCargoGoodSlug(said(row["good"])));
    const { size } = new Set([...this.#unsold, ...left, ...parts]);
    return `${this.#lots.size - size} of ${this.#lots.size} lots are sold`;
  }

  /** The end of a sale of the hold that left nothing out: the lots, what they bring, and what is still aboard. Else null. */
  #allSold(): string | null {
    if (this.#lots.size === 0) return null;
    const ship = this.#section(hold);
    const isOne = this.#lots.size === 1;
    const parts = this.#partsAboard();
    const lines =
      parts.length > 0
        ? [isOne ? "Only some of the lot is sold." : `${this.#soldLots()} whole.`]
        : [isOne ? "The lot is sold." : `All ${this.#lots.size} lots are sold.`];
    const nets = [...(salesOf(ship) ?? [])].filter(([id]) => id > (this.#soldBefore ?? 0)).map(([, net]) => net);
    if (nets.length > 0) lines.push(`${isOne ? "It brings" : "They bring"} you ${formatMinorCredits(nets.reduce((sum, net) => sum + net, 0))}.`);
    const finds = itemsOf(ship).filter((row) => goodRef(canonicalCargoGoodSlug(said(row["good"])))?.is_find && unsoldOf(row) > 0);
    if (parts.length > 0) lines.push(`Still aboard, for a part is sold by itself: ${parts.map((row) => `${unsoldOf(row)} × ${said(row["label"])}`).join(", ")}.`);
    if (finds.length > 0) lines.push(`Still aboard, for a find is sold by itself: ${finds.map((row) => said(row["label"])).join(", ")}.`);
    return [...lines, this.#onTheWay()].filter(Boolean).join(" ");
  }

  #leaveOut({ sale, isRest }: Act, why: string): void {
    this.#unsold.add(sale!.good);
    const line = `Not sold: ${isRest ? "the rest of " : ""}${sale!.label}. ${why}`;
    if (!this.#leftOut.includes(line)) this.#leftOut.push(line);
  }

  /** What is sold and still in the hold at the end of a sale of the hold, or "". */
  #onTheWay(): string {
    if (!this.#acts.some((act) => act.sale)) return "";
    const goods = itemsOf(this.#section(hold)).filter((row) => Number(row["handing_over_qty"]) > 0);
    if (goods.length === 0) return "";
    const names = goods.map((row) => said(row["label"])).join(", ");
    return `Sold, but still in the hold: ${names}. The game hands it over in a minute or two, and then the ship can leave.`;
  }

  /** The section of a kind of act, or null until there is an answer that is not old. */
  #section(kind: Kind): unknown {
    const view = this.feeds()?.view(kind.feed, kind.section, kind.params);
    return view?.state === "data" && !view.old ? view.data : null;
  }

  #wait(reason: string): void {
    this.#after(ACT_MS, () => this.#end(this.#told(reason)));
  }

  #after(ms: number, then: () => void): void {
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = setTimeout(then, ms);
  }

  #told(reason: string): string {
    const left = this.#acts.slice(this.#sent);
    for (const act of left) if (act.sale) this.#leaveOut(act, "It did not go out.");
    const acts = left.filter((act) => !act.sale).map((act) => act.cmd);
    const lines = [`${reason} ${this.#sent} of ${this.#count} went out.`, ...this.#leftOut, this.#onTheWay()];
    if (acts.length > 0) lines.push(`Not sent: ${acts.join(", ")}.`);
    return lines.filter(Boolean).join(" ");
  }

  #end(stopped: string | null): void {
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = null;
    this.out = false;
    this.#sale = null;
    this.#acts = [];
    this.#hide();
    this.#onEnd(stopped);
  }
}
