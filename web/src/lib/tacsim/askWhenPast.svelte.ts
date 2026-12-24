import type { PortFeedStore } from "../stores/portFeeds.svelte";
import type { Row } from "./worldFeeds";

/**
 * Asks for these sections again when the next time in them has passed, because no hint tells of it. **One answer starts
 * one timer:** a refusal, or a hint that only marks the answer old, starts none, so nothing is asked again by itself.
 * Call it while the component starts.
 *
 * `left` says how many seconds after the answer `now` that is, and null when no time is ahead. `now` is the newest of
 * the answers that are held, and after it comes the answer of each section, in their order.
 */
export function askWhenPast(
  feeds: () => PortFeedStore,
  feed: string,
  sections: readonly string[],
  isShown: () => boolean,
  left: (now: Row, ...answers: Row[]) => number | null,
): void {
  const answers = sections.map((section) => {
    const view = $derived(feeds().view(feed, section));
    // A new view of the same answer does not run the effect again.
    const frame = $derived(view.state === "data" ? view.frame : null);
    return (): Row[] => (frame === null ? [] : [frame]);
  });
  $effect(() => {
    if (!isShown()) return;
    const held = answers.flatMap((frame) => frame());
    if (held.length < sections.length) return;
    const now = held.reduce((one, other) => (Number(one["now_utc"]) > Number(other["now_utc"]) ? one : other));
    const secs = left(now, ...held);
    if (secs === null) return;
    // The server's clock can be a moment behind, and a timer takes no more than 24 days.
    const wait = Math.min((secs + 1) * 1_000, 2 ** 31 - 1);
    const timer = setTimeout(() => feeds().refresh(feed, sections), wait);
    return () => clearTimeout(timer);
  });
}
