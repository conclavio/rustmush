import { untrack } from "svelte";

import type { PortFeedStore, SectionView } from "$lib/stores/portFeeds.svelte";

/** On a button whose command is on its way, until the list has been read again. */
export const SENT = "Sent — waiting for the game";

/** The words of a command that is `+name what=words`, as they went out. */
export const wordsOf = (cmd: string): string => cmd.slice(cmd.indexOf("=") + 1);

/**
 * Words that went out from a box. They stay in the box until the list of the feed has them, because the
 * server can refuse them, and its line is all that says so. The twin is `TacSimSentWords.cs`.
 */
export class SentWords {
  #words = $state.raw<string | null>(null);
  /** Rows with the same words that were there before. They do not say that these were taken. */
  #before: ReadonlySet<string> = new Set();
  /** The trouble of the list as they went out. A later one means that nobody knows what became of them. */
  #trouble: unknown = null;
  #taken: () => void = () => {};

  constructor(
    private view: () => SectionView,
    /** The numbers of the rows that have these words. */
    private rowsWith: (words: string, data: unknown, frame: Record<string, unknown>) => readonly string[],
    /** The words name their row, as a note's category does. One that has them already is what was asked for. */
    private nameTheirRow = false,
  ) {}

  /** Whether they are still on the way. The button is off until then, so that they go out once. */
  get out(): boolean {
    return this.#words !== null;
  }

  /** Those words, or null when nothing is on the way. */
  get words(): string | null {
    return this.#words;
  }

  /** Call it after the command and the request that follows it. `taken` empties the box. */
  send(words: string, taken: () => void): void {
    const view = this.view();
    // Without the list nobody can tell. The words stay, and the server's line is in the log.
    if (view.state === "not_here") return;
    this.#before = new Set(view.state === "data" && !this.nameTheirRow ? this.rowsWith(words, view.data, view.frame) : []);
    this.#trouble = troubleOf(view);
    this.#taken = taken;
    this.#words = words;
  }

  forget(): void {
    this.#words = null;
  }

  /** Reads what the list says now. */
  settle(): void {
    if (this.#words === null) return;
    const view = this.view();
    if (view.state === "data" && !view.old) {
      const taken = this.rowsWith(this.#words, view.data, view.frame).some((row) => !this.#before.has(row));
      this.#words = null;
      if (taken) untrack(this.#taken);
    } else if (view.state === "not_here") {
      this.#words = null; // The list is gone, so nobody can tell any more.
    } else {
      const trouble = troubleOf(view);
      if (trouble !== null && trouble !== this.#trouble) this.#words = null;
    }
  }
}

const troubleOf = (view: SectionView): unknown =>
  view.state === "data" ? view.trouble : view.state === "no_answer" || view.state === "refused" ? view : null;

/** One for a box of a window. Call it while the component starts. */
export function sentWords(...args: ConstructorParameters<typeof SentWords>): SentWords {
  const sent = new SentWords(...args);
  $effect(() => sent.settle());
  return sent;
}

const ofDesks = new WeakMap<object, Map<string, SentWords>>();

/**
 * One for the acts on a section of a desk that is gone while its tab is closed. The wait goes on, and every place that
 * shows the section has the same one. Call it while the component starts.
 */
export function deskSent(app: () => { portFeeds: PortFeedStore }, feed: string, section: string): SentWords {
  const of = app();
  const held = ofDesks.get(of) ?? new Map<string, SentWords>();
  ofDesks.set(of, held);
  const key = `${feed}/${section}`;
  const sent = held.get(key) ?? new SentWords(() => of.portFeeds.view(feed, section), () => []);
  held.set(key, sent);
  $effect(() => sent.settle());
  return sent;
}
