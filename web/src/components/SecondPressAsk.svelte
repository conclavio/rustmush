<script lang="ts">
  // The first press of an act whose button has no words of its own: a quick action, a chip, a card, a row of the
  // palette. It says what the act does, over whatever window is open. The window of the button can be closed by now, so
  // it has a button too.
  import type { GameApp } from "$lib/game.svelte";
  import SecondPressLine from "./SecondPressLine.svelte";

  let { app }: { app: GameApp } = $props();
  const waiting = $derived(app.twice.waiting);
  /** A key that is held down on a button presses it again and again: that is no second press. */
  function holdBack(ev: KeyboardEvent): void {
    if (waiting && ev.repeat && (ev.key === "Enter" || ev.key === " ") && ev.target instanceof HTMLButtonElement) ev.preventDefault();
  }
</script>

<svelte:window onkeydowncapture={holdBack} />

{#if waiting}
  <div class="ask">
    <SecondPressLine twice={app.twice} />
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
