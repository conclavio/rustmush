// The request layer of the port feeds (doc 53 unit CL.20a): it asks for the sections that a window
// shows and keeps the answers. The server's rules are in `docs/interface/08-panel-feeds.md`.
//
// A window says what it shows, reads it, and never sends the request itself:
//
//   $effect(() => app.portFeeds.show("port.fleet", ["hulls"]));
//   const hulls = $derived(app.portFeeds.view("port.fleet", "hulls"));
//
// The store asks when a window opens, when `panel.changed` says that a section on the screen has
// changed, after a new login, and when `refresh` is called. No timer asks.

import { untrack } from "svelte";
import { SvelteMap } from "svelte/reactivity";

import type { OutputEvent } from "../proto";
import { plainText } from "../render";
import { PORT_TRADE_FEED } from "../tacsim/trade";

export const PANEL_CHANGED_FEED = "panel.changed";

/** The version of each feed that this client reads. */
const versionOf = (feed: string): number => (feed === PORT_TRADE_FEED ? 2 : 1);
/** The section of a feed that has none. Such a feed is older than the rules: its answer has no header. */
export const WHOLE = "";
/**
 * A feed with a header and no sections: its answer is one voyage (unit CL.34). Nothing counts it, so it is as old as what
 * it goes by: where the ship is, what is in her, and the money.
 */
export const PASSAGE_FEED = "port.passage";
const PASSAGE_GOES_BY = ["port.fleet/hulls", "port.trade/ship", "port.trade/balance"];
/** `port.trade` counts the player's balance like a section, and sends it in the header of every answer. */
const BALANCE = "balance";
const WHOLE_FEEDS: ReadonlySet<string> = new Set(["scenes", "intel", "tactics.contacts"]);
/** How long the store collects sections before it asks (provisional). */
export const GATHER_MS = 250;
/** How long it waits for an answer. */
export const ANSWER_MS = 5_000;

type Json = Record<string, unknown>;

/** The parameters of a feed besides `sections`. */
export type FeedParams = Readonly<Record<string, string | number | boolean>>;

/** Sections of one feed that a window shows, with their parameters. */
export type Shown = readonly [feed: string, sections: readonly string[], params?: FeedParams];

/** Why there is no answer to show. */
export type Trouble =
  | { readonly state: "no_answer" }
  | { readonly state: "refused"; readonly text: string };

/** What a window knows about one section. */
export type SectionView =
  | { readonly state: "loading" }
  | Trouble
  /** The server sent `null`: it does not apply to this player, or the game is switched off. */
  | { readonly state: "not_here" }
  | {
      readonly state: "data";
      readonly data: unknown;
      /** The whole answer, for its header: `now_utc`, `port` and what else the feed adds. */
      readonly frame: Json;
      /** It may have changed since. */
      readonly old: boolean;
      /** Why the last try to renew it failed. */
      readonly trouble: Trouble | null;
    };

const LOADING: SectionView = { state: "loading" };
const NOT_HERE: SectionView = { state: "not_here" };
const NO_ANSWER: Trouble = { state: "no_answer" };

/** One section with one set of parameters, and who shows it. */
interface Slot {
  readonly key: string;
  readonly feed: string;
  readonly section: string;
  readonly params: FeedParams;
  /** How many windows show it. */
  shown: number;
  /** It goes into the next request. */
  due: boolean;
  /** The newest request for it that is still open. */
  ask: Ask | null;
  /** The section's number in `panel.changed` when the answer was made. */
  revision: number;
  /** When the server that made the answer began to count, and null when it did not say. */
  startedUtc: number | null;
  /** The number of the newest request that brought an answer, and 0 before the first. */
  answered: number;
  /** The newest request that brought none, and why. To be told to wait is no trouble. */
  unserved: { readonly ask: number; readonly trouble: Trouble | null } | null;
}

/** One request. It keeps its number when it is sent a second time. */
interface Ask {
  readonly id: number;
  readonly feed: string;
  readonly params: Json;
  readonly slots: readonly Slot[];
  /** The numbers of `panel.changed` when it was sent: the answer is at least as new. */
  readonly revisions: Json;
  timer: ReturnType<typeof setTimeout> | null;
}

export class PortFeedStore {
  #views = new SvelteMap<string, SectionView>();
  #slots = new Map<string, Slot>();
  #asks = new Map<number, Ask>();
  #nextAsk = 1;
  #gather: ReturnType<typeof setTimeout> | null = null;
  /** The last `panel.changed`, and null before the first one of a connection. */
  #startedUtc: number | null = null;
  #revisions: Json = {};
  /** What {@link watch} waits for. */
  #watched: (readonly [feed: string, section: string])[] = [];

  /** `send` puts one request on the wire. Its answer comes back to `answer` with the same `ask`. */
  constructor(private send: (ask: number, feed: string, params: Json) => void) {}

  /** A window shows these sections until it calls what this returns. */
  show(feed: string, sections: readonly string[], params: FeedParams = {}): () => void {
    return untrack(() => {
      const slots = sections.map((section) => this.#slot(feed, section, params));
      for (const slot of slots) {
        slot.shown += 1;
        this.#want(slot);
      }
      return () => {
        for (const slot of slots) slot.shown -= 1;
      };
    });
  }

  /** `show` for sections of several feeds. */
  showAll(shown: readonly Shown[]): () => void {
    const closes = shown.map((sections) => this.show(...sections));
    return () => closes.forEach((close) => close());
  }

  /**
   * A section that the client itself goes by, whatever is on the screen. It is asked for from the first hint that
   * names it, so nobody asks for one that never changed.
   */
  watch(feed: string, section: string): void {
    this.#watched.push([feed, section]);
  }

  view(feed: string, section: string, params: FeedParams = {}): SectionView {
    return this.#views.get(slotKey(feed, section, params)) ?? LOADING;
  }

  /** Read-only snapshot of held port-feed sections for TacSim Shot Studio design exports. */
  snapshot(): Array<{
    feed: string;
    section: string | null;
    params?: Json;
    shown: number;
    state: string;
    old: boolean;
    trouble?: string;
    data?: unknown;
    frame?: Json;
  }> {
    return untrack(() => {
      const rows = [...this.#slots.values()].sort((a, b) => Number(b.shown > 0) - Number(a.shown > 0));
      return rows.map((slot) => {
        const v = this.#views.get(slot.key) ?? LOADING;
        const stateMap: Record<string, string> = {
          loading: "Loading",
          no_answer: "NoAnswer",
          refused: "Refused",
          not_here: "NotHere",
          data: "Data",
        };
        return {
          feed: slot.feed,
          section: slot.section || null,
          params: Object.keys(slot.params).length > 0 ? slot.params : undefined,
          shown: slot.shown,
          state: stateMap[v.state] ?? v.state,
          old: v.state === "data" ? v.old : false,
          trouble:
            v.state === "refused"
              ? v.text
              : v.state === "data" && v.trouble
                ? v.trouble.state === "refused"
                  ? v.trouble.text
                  : v.trouble.state
                : undefined,
          data: v.state === "data" ? v.data : undefined,
          frame: v.state === "data" ? v.frame : undefined,
        };
      });
    });
  }

  /**
   * Ask again, whatever the parameters: after the player's own act, once when a time on the screen
   * has passed, and for a Refresh button.
   */
  refresh(feed: string, sections: readonly string[]): void {
    // An effect may call this. If it read the views here, each answer would run it again.
    untrack(() => {
      for (const slot of this.#slots.values()) {
        if (slot.feed === feed && sections.includes(slot.section)) this.#outdated(slot);
      }
    });
  }

  /** `refresh` for sections of several feeds. */
  refreshAll(shown: readonly Shown[]): void {
    for (const [feed, sections] of shown) this.refresh(feed, sections);
  }

  /**
   * The answer to request `id`: a frame, or the server's line of refusal. True when a frame was taken,
   * and false for one that nobody waits for any more.
   */
  answer(id: number, event: OutputEvent): boolean {
    const ask = this.#asks.get(id);
    if (!ask) return false;
    if (event.t === "sys") {
      this.#fail(ask, { state: "refused", text: plainText(event.d) });
      return false;
    }
    if (WHOLE_FEEDS.has(ask.feed)) {
      if (event.t !== "panel" || event.d.feed !== ask.feed) return false;
      this.#close(ask);
      const slots = ask.slots.filter((slot) => takes(slot, ask));
      for (const slot of slots) {
        slot.answered = ask.id;
        const held = this.#views.get(slot.key);
        // A scene that is over is pushed again with each late vote, but no answer has it. The last
        // push stays to be read until another scene begins.
        const over = event.d.data === null && held?.state === "data" && held.frame["status"] === "closed";
        this.#answered(slot, ask, wholeView(over ? held.frame : event.d.data, slot));
      }
      return slots.length > 0;
    }
    const frame = event.t === "panel" ? asObj(event.d.data) : null;
    const schema = asObj(frame?.["schema"]);
    if (frame === null || schema?.["id"] !== ask.feed) return false;
    if (schema["version"] !== versionOf(ask.feed)) {
      const text = "This page is older than the game. Reload it to read this.";
      this.#fail(ask, { state: "refused", text });
      return false;
    }
    const off = frame["enabled"] === false;
    if (!off && paramsKey(asObj(frame["params"])) !== paramsKey(ask.params)) return false;
    this.#close(ask);
    const started = frame["started_utc"];
    const wait = !off && ask.feed === PASSAGE_FEED ? waitOf(frame) : null;
    const slots = ask.slots.filter((slot) => takes(slot, ask));
    for (const slot of slots) {
      // The number of a newer request that brought nothing stays.
      if (unservedSince(slot, ask) === null) {
        const told = ask.feed === PASSAGE_FEED || goesBy(slot) ? null : asObj(frame["revisions"]);
        slot.revision = numberOf(told ?? ask.revisions, slot);
      }
      slot.startedUtc = typeof started === "number" ? started : null;
      if (wait === null) slot.answered = ask.id;
      else if (this.#toldToWait(slot, ask, wait)) continue;
      this.#answered(slot, ask, sectionView(frame, off, slot));
    }
    return slots.length > 0;
  }

  /** What an answer says. When a newer request brought nothing, the answer is old, and only data can be marked so. */
  #answered(slot: Slot, ask: Ask, view: SectionView): void {
    const newer = unservedSince(slot, ask);
    if (newer === null) this.#views.set(slot.key, view);
    else if (view.state === "data") this.#views.set(slot.key, { ...view, old: true, trouble: newer.trouble });
  }

  /**
   * Who asks for passages too often gets none until `ask_again_utc`. Then it is asked for once more, and what is held
   * stays on the screen, marked old. True when something is held. An answer to an older request can still come and be
   * shown, and one that says to wait changes nothing after a newer request.
   */
  #toldToWait(slot: Slot, ask: Ask, waitMs: number): boolean {
    const isNewest = unservedSince(slot, ask) === null;
    if (isNewest) {
      slot.unserved = { ask: ask.id, trouble: null };
      setTimeout(() => this.#want(slot), waitMs);
    }
    const held = this.#views.get(slot.key);
    if (held?.state !== "data" || held.frame["passage"] === null) return false;
    if (isNewest) this.#views.set(slot.key, { ...held, old: true, trouble: null });
    return true;
  }

  /** A frame of a whole feed that came unasked: `scenes` goes to everybody in the scene, and to the staff in its room. */
  pushed(feed: string, data: unknown): void {
    const slot = this.#slot(feed, WHOLE, {});
    this.#views.set(slot.key, wholeView(data, slot));
  }

  /** A `panel.changed` frame: ask again for what is on the screen, and mark the rest old. */
  changed(raw: unknown): void {
    const frame = asObj(raw);
    const schema = asObj(frame?.["schema"]);
    const started = frame?.["started_utc"];
    const revisions = asObj(frame?.["revisions"]);
    if (schema?.["id"] !== PANEL_CHANGED_FEED || schema["version"] !== versionOf(PANEL_CHANGED_FEED)) return;
    if (typeof started !== "number" || revisions === null) return;
    if (this.#startedUtc !== null && this.#startedUtc !== started) this.clear();
    this.#startedUtc = started;
    this.#revisions = revisions;
    for (const slot of this.#slots.values()) {
      const held = slot.ask ? numberOf(slot.ask.revisions, slot) : slot.revision;
      // An answer from before the first hint can be of an earlier count.
      const isOfAnother = slot.startedUtc !== null && slot.startedUtc !== started;
      if (!isOfAnother && numberOf(revisions, slot) === held) continue;
      slot.startedUtc = null;
      this.#outdated(slot);
    }
    this.#watched = this.#watched.filter(([feed, section]) => {
      const waits = !(`${feed}/${section}` in revisions);
      if (!waits) this.show(feed, [section]);
      return waits;
    });
  }

  /** A new login. The requests of the last one are never answered, and what is held may be old. */
  connected(): void {
    for (const ask of this.#asks.values()) this.#close(ask);
    this.#startedUtc = null;
    this.#revisions = {};
    for (const slot of this.#slots.values()) {
      slot.startedUtc = null;
      this.#outdated(slot);
    }
  }

  /** Another character, or a server that counts anew: nothing that is held is good. */
  clear(): void {
    this.#views.clear();
    this.connected();
  }

  #slot(feed: string, section: string, params: FeedParams): Slot {
    const key = slotKey(feed, section, params);
    let slot = this.#slots.get(key);
    if (!slot) {
      slot = { key, feed, section, params, shown: 0, due: false, ask: null, revision: 0, startedUtc: null, answered: 0, unserved: null };
      this.#slots.set(key, slot);
    }
    return slot;
  }

  #outdated(slot: Slot): void {
    const view = this.#views.get(slot.key);
    if (view?.state === "data" && !view.old) this.#views.set(slot.key, { ...view, old: true });
    this.#want(slot);
  }

  /**
   * Put it into the next request, if a window shows it then. What is held stays on the screen until
   * the answer comes.
   */
  #want(slot: Slot): void {
    slot.due = true;
    const state = this.#views.get(slot.key)?.state;
    if (state !== "data" && state !== "not_here") this.#views.set(slot.key, LOADING);
    this.#gather ??= setTimeout(() => this.#askForAllDue(), GATHER_MS);
  }

  /**
   * One request for each feed. Sections with other parameters go in one of their own, because a
   * parameter can change what another window reads.
   */
  #askForAllDue(): void {
    this.#gather = null;
    const requests = new Map<string, Slot[]>();
    for (const slot of this.#slots.values()) {
      // One that no window shows stays due, so that the answer to an earlier request does not pass for this one.
      if (!slot.due || slot.shown === 0) continue;
      slot.due = false;
      const key = slotKey(slot.feed, "", slot.params);
      requests.set(key, [...(requests.get(key) ?? []), slot]);
    }
    for (const slots of requests.values()) {
      const { feed, params } = slots[0]!;
      const ask: Ask = {
        id: this.#nextAsk++,
        feed,
        params: WHOLE_FEEDS.has(feed) || feed === PASSAGE_FEED ? params : { ...params, sections: slots.filter((slot) => !isBalance(slot)).map((slot) => slot.section) },
        slots,
        revisions: this.#revisions,
        timer: null,
      };
      for (const slot of slots) slot.ask = ask;
      this.#asks.set(ask.id, ask);
      this.#transmit(ask, true);
    }
  }

  /** Send it, and once more when nobody answers. */
  #transmit(ask: Ask, again: boolean): void {
    this.send(ask.id, ask.feed, ask.params);
    ask.timer = setTimeout(() => {
      const wanted = ask.slots.some((slot) => slot.ask === ask && slot.shown > 0);
      if (again && wanted) this.#transmit(ask, false);
      // Each lost answer is a trouble of its own, so that a window can tell it from the one before.
      else this.#fail(ask, { ...NO_ANSWER });
    }, ANSWER_MS);
  }

  /** There is no answer. A section with a newer request waits for that one, also when it is only due. */
  #fail(ask: Ask, trouble: Trouble): void {
    this.#close(ask);
    for (const slot of ask.slots) {
      if (slot.ask !== ask) continue;
      slot.ask = null;
      if (slot.due) continue;
      slot.unserved = { ask: ask.id, trouble };
      // A refusal is the answer until the section changes. A lost answer is none.
      if (trouble.state === "refused") slot.revision = numberOf(ask.revisions, slot);
      const view = this.#views.get(slot.key);
      this.#views.set(slot.key, view?.state === "data" ? { ...view, old: true, trouble } : trouble);
    }
  }

  #close(ask: Ask): void {
    if (ask.timer !== null) clearTimeout(ask.timer);
    this.#asks.delete(ask.id);
  }
}

/** Whether the answer to `ask` is news for the slot. It is none after the answer to a newer request. */
function takes(slot: Slot, ask: Ask): boolean {
  if (slot.ask === ask) slot.ask = null;
  return slot.answered <= ask.id;
}

/** A newer request than `ask` that brought no answer, or null when there is none. */
const unservedSince = ({ unserved }: Slot, ask: Ask): Slot["unserved"] => (unserved !== null && unserved.ask > ask.id ? unserved : null);

/** How long the server says to wait before the next request, or null. */
function waitOf(frame: Json): number | null {
  const [again, now] = [frame["ask_again_utc"], frame["now_utc"]];
  return typeof again === "number" && typeof now === "number" ? Math.max(1, again - now) * 1_000 : null;
}

const isBalance = ({ feed, section }: Slot): boolean => feed === PORT_TRADE_FEED && section === BALANCE;

function sectionView(frame: Json, off: boolean, slot: Slot): SectionView {
  const data = slot.section === WHOLE ? frame : frame[isBalance(slot) ? "balance_minor" : slot.section];
  if (off || data === null) return NOT_HERE;
  // An answer without a section that was asked for does not say that it is empty.
  if (data === undefined) return { ...NO_ANSWER };
  // With a newer request out, this answer may already be old.
  return { state: "data", data, frame, old: slot.due || slot.ask !== null, trouble: null };
}

function wholeView(data: unknown, slot: Slot): SectionView {
  const frame = asObj(data);
  if (frame === null) return NOT_HERE;
  return { state: "data", data: frame, frame, old: slot.due || slot.ask !== null, trouble: null };
}

/**
 * The numbers that sections go by when nothing counts them. Which work of the operation the player may take depends on
 * where their ship is docked. An answer's header has only the numbers of its own feed, so that one is not there. Whether
 * they may ask for a site depends on their standing.
 */
const GOES_BY: Readonly<Record<string, string>> = {
  "port.network/isidis_operation": "port.trade/ship",
  "build/places": "build/standing",
};
const goesBy = ({ feed, section }: Slot): string | null => GOES_BY[`${feed}/${section}`] ?? null;

/**
 * The section's number. One that is not there has not changed, and its number is 0. The header of an
 * answer may leave out the feed's name.
 */
function numberOf(revisions: Json, slot: Slot): number {
  if (slot.feed === PASSAGE_FEED) {
    return PASSAGE_GOES_BY.reduce((sum, key) => sum + (typeof revisions[key] === "number" ? revisions[key] : 0), 0);
  }
  const told = revisions[goesBy(slot) ?? `${slot.feed}/${slot.section}`] ?? revisions[slot.section];
  return typeof told === "number" ? told : 0;
}

function slotKey(feed: string, section: string, params: FeedParams): string {
  return `${feed}/${section} ${paramsKey(params)}`;
}

function paramsKey(params: Json | null): string {
  return JSON.stringify(Object.entries(params ?? {}).sort(([a], [b]) => (a < b ? -1 : 1)));
}

function asObj(value: unknown): Json | null {
  return typeof value === "object" && value !== null && !Array.isArray(value)
    ? (value as Json)
    : null;
}

/** How a button that acts is drawn. */
export interface GateButton {
  /** Whether to draw it. The act is not for this player when the server sent `null`. */
  readonly offered: boolean;
  readonly disabled: boolean;
  /** The server's reason, in the words of the command. */
  readonly reason: string | null;
}

/**
 * **A button is drawn from its gate** (Q-53-1): `can_cancel` of a row, with its reason in
 * `cancel_blocked_text`. A gate that is not there is unknown, and that is neither yes nor no.
 */
export function gateButton(row: Json, gate: `can_${string}` | `may_${string}`): GateButton {
  const allowed = row[gate];
  if (allowed === undefined) {
    return { offered: true, disabled: true, reason: "The server did not say whether you can." };
  }
  const reason = row[`${gate.slice(4)}_blocked_text`];
  return {
    offered: allowed !== null,
    disabled: allowed !== true,
    reason: allowed === false && typeof reason === "string" ? reason : null,
  };
}
