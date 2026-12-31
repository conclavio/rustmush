<script lang="ts">
  // The first press of an act whose button has no words of its own: a quick action, a chip, a card, a row of the
  // palette. It says what the act does, over whatever window is open. The window of the button can be closed by now, so
  // it has a button too.
  import type { GameApp } from "$lib/game.svelte";
  import { leavesAtOnce, leavingWords, voyageOf } from "$lib/tacsim/departure";
  import { utcNow } from "$lib/tacsim/ownTime";
  import { passageFor, passageShown } from "$lib/tacsim/passage";
  import { FLEET_FEED } from "$lib/tacsim/sailingPlan";
  import SecondPressLine from "./SecondPressLine.svelte";

  let { app }: { app: GameApp } = $props();
  const waiting = $derived(app.twice.waiting);
  const asked = $derived(voyageOf(waiting?.sends ?? ""));
  // No other window may show the plan that a departure goes on.
  $effect(() => (asked?.filed ? app.portFeeds.show(FLEET_FEED, ["hulls"]) : undefined));
  const atOnce = $derived(asked?.filed ? leavesAtOnce(app.portFeeds.view(FLEET_FEED, "hulls")) : true);
  /** The voyage of a departure that waits, when it begins at this berth: only then are the figures of its own leg. */
  const voyage = $derived(atOnce === null ? null : asked);
  $effect(() => (voyage ? app.portFeeds.show(...passageShown(voyage)) : undefined));
  const figures = $derived(voyage ? leavingWords(passageFor(app.portFeeds, voyage), utcNow(), voyage.hasHour, atOnce ?? false) : "");
  /** A key that is held down on a button presses it again and again: that is no second press. */
  function holdBack(ev: KeyboardEvent): void {
    if (waiting && ev.repeat && (ev.key === "Enter" || ev.key === " ") && ev.target instanceof HTMLButtonElement) ev.preventDefault();
  }
</script>

<svelte:window onkeydowncapture={holdBack} />

{#if waiting}
  <div class="ask">
    <div>
      <SecondPressLine twice={app.twice} />
      {#if figures}<p>{figures}</p>{/if}
    </div>
    <button type="button" onclick={() => app.press(waiting.sends, waiting.names)}>Confirm</button>
    <button type="button" onclick={() => app.twice.disarm()}>Cancel</button>
  </div>
{/if}

<style>
  .ask {
    position: fixed;
    top: 0.75rem;
    left: 50%;
    transform: translateX(-50%);
    z-index: 10000;
    display: flex;
    align-items: center;
    gap: 0.4rem;
    max-width: 92vw;
  }
  p {
    margin: 0;
    padding: 6px 10px;
    border: 1px solid #d9a441;
    border-radius: 6px;
    background: rgba(64, 44, 12, 0.94);
    color: #ffdf9e;
    font-size: 0.82rem;
  }
  button {
    font: inherit;
    color: var(--fg);
    background: var(--bg-raised);
    border: 1px solid var(--accent);
    border-radius: 4px;
    padding: 0.3rem 0.7rem;
    cursor: pointer;
  }
</style>
