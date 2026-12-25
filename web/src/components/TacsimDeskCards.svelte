<script lang="ts">
  // The rows of a desk that reads a feed (doc 53 unit CL.39): their words, their buttons and why a button is off. An act
  // that spends or ends something takes a second press, which says what it does, and goes out once.
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { SENT, type SentWords } from "$lib/tacsim/sentWords.svelte";
  import { noRowsLine, unreadLine, whyOff } from "$lib/tacsim/squadFeeds";
  import type { DeskAct, DeskCard } from "$lib/tacsim/treasury";
  import { cutLine } from "$lib/tacsim/worldFeeds";
  import type { Snippet } from "svelte";

  let {
    cards,
    list = null,
    empty = "",
    twice,
    sent,
    send,
    taken = () => {},
    more,
  }: {
    /** Null when the server did not say what is in the list. */
    cards: readonly DeskCard[] | null;
    /** The section that they are from, when it is a list. */
    list?: unknown;
    empty?: string;
    twice: SecondPress;
    /** What went out and waits for the feed. */
    sent: SentWords;
    /** Sends a command and asks again for what it changes. */
    send: (command: string) => void;
    /** The feed has what went out, so the box that it was typed into can be emptied. */
    taken?: () => void;
    /** What the window itself has to say or to offer beside a row. */
    more?: Snippet<[DeskCard]>;
  } = $props();

  function press(act: DeskAct): void {
    if (act.command === null || act.disabled || sent.out) return;
    if (act.names !== "" && !twice.press(act.command, act.names)) return;
    send(act.command);
    sent.send(act.command, taken);
  }
</script>

{#each cards ?? [] as card (card.key)}
  <div class="desk-card" role="group" aria-label={card.title}>
    <strong>{card.title}</strong>
    {#each card.lines as line, i (i)}<div class="muted">{line}</div>{/each}
    <div class="acts">
      {@render more?.(card)}
      {#each card.acts as act (act.label)}
        {#if act.offered}
          {@const armed = act.command !== null && act.names !== "" && twice.armed(act.command, act.names)}
          <button
            type="button"
            class={act.names === "" ? "ghost sm" : "sellbtn sm"}
            class:armed
            disabled={act.disabled || sent.out}
            onclick={() => press(act)}
          >
            {act.command !== null && sent.words === act.command ? SENT : armed ? `Confirm ${act.label}` : act.label}
          </button>
        {/if}
      {/each}
    </div>
    {#each whyOff(card.acts) as why (why)}<div class="why">{why}</div>{/each}
  </div>
{/each}
{#if list !== null}
  {#if !cards?.length && noRowsLine(list, empty)}<p class="muted">{noRowsLine(list, empty)}</p>{/if}
  {#if unreadLine(list)}<p class="muted">{unreadLine(list)}</p>{/if}
  {#if cutLine(list)}<p class="muted">{cutLine(list)}</p>{/if}
{/if}

<style>
  .desk-card {
    padding: 6px 8px;
    border-top: 1px solid rgba(120, 150, 180, 0.25);
    overflow-wrap: anywhere;
  }
  .muted {
    color: var(--fg-muted);
    font-size: 0.85em;
  }
  .why {
    color: #ffcc66;
    font-size: 0.82em;
  }
  .acts {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
    margin-top: 4px;
  }
  .armed {
    outline: 2px solid #d9a441;
  }
</style>
