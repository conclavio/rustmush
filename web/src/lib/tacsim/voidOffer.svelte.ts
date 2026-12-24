import type { PortFeedStore } from "../stores/portFeeds.svelte";
import { IC_RATE } from "./trade";
import { asRow, numberIn, OPERATIONS_FEED, type Row } from "./worldFeeds";

const SECTION = "active_fields";

/**
 * The void that the server offers after a field in which the player's party fired on a friend (doc 53 unit CL.38a).
 * **The server drops it at the player's next command** (Q-53-9), and a question that a window sends by itself is one. So
 * while an offer is open the client sends none. To ask for a feed is no command. The twins are `TacSimVoidOffer.cs`
 * and the terminal's `void_offer.rs`.
 */
export class VoidOffer {
  #offer = $state.raw<Row | null>(null);
  /** The answer that was read last. */
  #frame: unknown = null;
  #timer: ReturnType<typeof setTimeout> | null = null;

  constructor(private feeds: PortFeedStore) {
    // No window has to be open for it.
    feeds.watch(OPERATIONS_FEED, SECTION);
  }

  /** The `void_offer` of the section, or null when there is none. */
  get offer(): Row | null {
    return this.#offer;
  }

  get open(): boolean {
    return this.#offer !== null;
  }

  /** Reads a new answer of the feed. The offer that it holds runs out by the clock of the game. */
  read(): void {
    const view = this.feeds.view(OPERATIONS_FEED, SECTION);
    if (view.state !== "data" || view.frame === this.#frame) return;
    this.#frame = view.frame;
    this.#stop();
    const offer = asRow(view.data)["void_offer"];
    const left = secondsLeft(offer, view.frame);
    this.#offer = offer && (left === null || left > 0) ? asRow(offer) : null;
    if (this.#offer && left !== null) this.#timer = setTimeout(() => this.#over(), left * 1_000);
  }

  /** The player has sent a command. */
  commandSent(): void {
    if (this.open) this.#over();
  }

  /** Another character plays. */
  clear(): void {
    this.#stop();
    this.#offer = null;
    this.#frame = null;
  }

  #over(): void {
    this.#stop();
    this.#offer = null;
    this.feeds.refresh(OPERATIONS_FEED, [SECTION]);
  }

  #stop(): void {
    if (this.#timer !== null) clearTimeout(this.#timer);
    this.#timer = null;
  }
}

/** How many real seconds an offer has left when its answer was made. Null when the server did not say. */
export function secondsLeft(offer: unknown, frame: Row): number | null {
  const [until, now] = [numberIn(asRow(offer)["until_ic"]), numberIn(frame["now_ic"])];
  return until === null || now === null ? null : (until - now) / IC_RATE;
}
