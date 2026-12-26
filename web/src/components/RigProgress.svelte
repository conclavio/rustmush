<script lang="ts">
  // A bar for each rig that does something, on every screen, while the player is aboard its ship. It runs by the clock of the
  // game and asks the server for nothing. The server says when an act begins and when it has ended.
  import type { GameApp } from "$lib/game.svelte";
  import { doingWords, doneOf, timeLeft, type RigDoing } from "$lib/tacsim/rigDoing";

  let { app }: { app: GameApp } = $props();

  const rigs = $derived(app.quests.atWork.map((rig) => ({ ...rig, act: `${rig.slot} ${rig.doing.kind} ${rig.doing.startedIc}` })));
  $effect(() => {
    if (rigs.length === 0) return;
    const ticks = setInterval(() => app.quests.tick(), 1_000);
    return () => clearInterval(ticks);
  });

  /** How far each act was shown. A bar does not go back when the server corrects the clock. */
  const most = new Map<string, number>();
  function percent(act: string, doing: RigDoing): number {
    const done = Math.max(most.get(act) ?? 0, Math.round(1_000 * doneOf(doing, app.quests.nowIc)) / 10);
    most.set(act, done);
    return done;
  }
</script>

{#if rigs.length > 0}
  <div class="rigs">
    {#each rigs as { slot, doing, act } (act)}
      {@const words = `Rig ${slot}: ${doingWords(doing)}`}
      {@const done = percent(act, doing)}
      <div class="rig" role="progressbar" aria-label={words} aria-valuemin="0" aria-valuemax="100" aria-valuenow={Math.floor(done)}>
        <span class="done" style:width="{done}%"></span>
        <span class="words">{words}</span>
        <span class="time">{timeLeft(doing, app.quests.nowIc)}</span>
      </div>
    {/each}
  </div>
{/if}

<style>
  .rigs {
    flex: none;
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(18rem, 100%), 1fr));
    gap: 0.25rem;
    padding: 0.25rem 0.7rem;
    border-top: 1px solid var(--border);
    background: var(--bg-panel);
  }

  .rig {
    position: relative;
    display: flex;
    justify-content: space-between;
    gap: 0.6rem;
    padding: 0.1rem 0.5rem;
    overflow: hidden;
    border: 1px solid var(--border);
    border-radius: 4px;
    font-size: 0.8rem;
  }

  .done {
    position: absolute;
    inset: 0 auto 0 0;
    background: var(--accent-dim);
    /* From one second to the next. */
    transition: width 1s linear;
  }

  .words,
  .time {
    position: relative;
    white-space: nowrap;
  }

  .words {
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .time {
    font-variant-numeric: tabular-nums;
  }
</style>
