import type { SectionView } from "$lib/stores/portFeeds.svelte";
import { nextDeskTime } from "$lib/tacsim/treasury";

/** A timer cannot wait much longer than three weeks, so a longer wait is taken in days. */
const DAY_MS = 86_400_000;

/**
 * Asks again once for a section when a time in it has passed that no hint tells of. The frame tells the time at which it
 * was made, so its times are reckoned when it comes, for each section by itself. Call it while the component starts. The
 * twin is `TacSimAskAgain`.
 */
export function askWhenPassed(view: () => SectionView, ask: () => void): void {
  $effect(() => {
    const held = view();
    const next = held.state === "data" && !held.old ? nextDeskTime(held.data, held.frame) : null;
    if (next === null) return undefined;
    const at = Date.now() + next * 1_000;
    let timer: ReturnType<typeof setTimeout>;
    const wait = (): void => {
      const left = at - Date.now();
      timer = left > DAY_MS ? setTimeout(wait, DAY_MS) : setTimeout(ask, left);
    };
    wait();
    return () => clearTimeout(timer);
  });
}
