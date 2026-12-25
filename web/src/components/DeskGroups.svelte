<script lang="ts">
  // The groups of a desk with the button of each act (doc 53 unit CL.36). An act that spends or ends something goes out
  // on the second press, which shows what it does and what it costs, and none goes out while the last one is on its way.
  import type { SectionView } from "$lib/stores/portFeeds.svelte";
  import type { BayAct, BayGroup } from "$lib/tacsim/bayDesk";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { SENT, sentWords } from "$lib/tacsim/sentWords.svelte";

  let {
    groups,
    twice,
    view,
    send,
    held = false,
  }: {
    groups: BayGroup[];
    twice: SecondPress;
    /** The section that shows what became of an act. */
    view: SectionView;
    /** Sends the command and asks for that section again. */
    send: (command: string) => void;
    /** No act goes out now, such as while a run of commands does. */
    held?: boolean;
  } = $props();

  const waits = sentWords(() => view, () => []);
  function press(act: BayAct): void {
    if (act.gate.disabled || held || waits.out || (act.twice && !twice.press(act.command, act.names))) return;
    send(act.command);
    waits.send(act.command, () => {});
  }
</script>

{#each groups as group, at (`${at}-${group.title}`)}
  <div class="group" role="group" aria-label={group.title}>
    <strong>{group.title}</strong>
    {#each group.lines as { text, warn, act }, row (row)}
      <div class="line">
        <span class:warn>{text}</span>
        {#if act}
          {@const armed = act.twice && twice.armed(act.command, act.names)}
          <button
            type="button"
            class:armed
            disabled={act.gate.disabled || held || waits.out}
            title={act.gate.reason ?? `${act.names} (${act.command})`}
            onclick={() => press(act)}
          >
            {waits.out ? SENT : armed ? `Confirm: ${act.names}` : act.label}
          </button>
          {#if act.gate.reason}<span class="muted">{act.gate.reason}</span>{/if}
        {/if}
      </div>
    {/each}
  </div>
{/each}

<style>
  .group {
    display: grid;
    gap: 0.25rem;
    margin: 0.4rem 0;
    padding: 0.4rem 0.5rem;
    border: 1px solid var(--border);
    border-radius: 6px;
  }
  .line {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
    font-size: 0.85rem;
  }
  .line span {
    overflow-wrap: anywhere;
  }
  .warn {
    color: var(--warn, #ffcf85);
  }
  .muted {
    color: var(--fg-muted);
  }
  button {
    font: inherit;
    color: var(--fg);
    background: var(--bg-raised);
    border: 1px solid var(--border);
    border-radius: 4px;
    padding: 0.15rem 0.5rem;
    cursor: pointer;
  }
  button:disabled {
    cursor: default;
    opacity: 0.6;
  }
  .armed {
    border-color: var(--accent);
    font-weight: 600;
  }
</style>
