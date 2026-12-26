<script lang="ts">
  // The run of sailing orders that is about to be filed whole (doc 53 unit CL.34). `planDraft.svelte.ts` has its words.
  import type { GameApp } from "$lib/game.svelte";
  import { leavesNext, leavingWords, utcNow } from "$lib/tacsim/departure";
  import { passageFor, passageShown } from "$lib/tacsim/passage";
  import { FLEET_FEED, sailingPlan } from "$lib/tacsim/sailingPlan";

  let { app }: { app: GameApp } = $props();

  const draft = $derived(app.planDraft);
  const locked = $derived(draft.busy || draft.state === "filed");
  /** Its departure, when that begins at this berth: only then are the figures of its own leg. */
  const leaves = $derived(
    draft.canFile && leavesNext(sailingPlan(app.portFeeds.view(FLEET_FEED, "hulls"))) ? (draft.answer?.leaves ?? null) : null,
  );
  $effect(() => (leaves ? app.portFeeds.show(...passageShown(leaves)) : undefined));
  const figures = $derived(leaves ? leavingWords(passageFor(app.portFeeds, leaves), utcNow(), leaves.hasHour) : "");
</script>

{#if draft.open}
  <section aria-label="sailing plan to file">
    <div class="head">
      <strong>{draft.label}</strong>
      <div class="acts">
        {#if draft.canFile}
          <button type="button" class="armed" onclick={() => draft.file()}>
            {draft.answer?.departs ? "Confirm Departure" : `File All ${draft.orders.length}`}
          </button>
        {:else if draft.state !== "filed"}
          <button type="button" disabled={locked || draft.badLimit} onclick={() => draft.check()}>Check</button>
        {/if}
        <button type="button" onclick={() => draft.close()}>{draft.state === "filed" ? "Close" : "Drop"}</button>
      </div>
    </div>
    <ol>
      {#each draft.orders as order, index (index)}
        {@const row = draft.answer?.rows[index]}
        <li class:refused={row?.refused}>
          <span>{row?.head ?? `${index + 1}. ${order.text}`}</span>
          {#if order.limitWord}
            <label>
              {order.limitWord === "max" ? "pay at most" : "take at least"}
              <input
                type="text"
                inputmode="decimal"
                aria-label={`price limit of order ${index + 1}`}
                placeholder="no limit"
                disabled={locked}
                value={order.limit}
                onchange={(ev) => draft.setLimit(index, ev.currentTarget.value)}
              />
              cr
            </label>
          {/if}
          {#if row?.note}<div class="sub">{row.note}</div>{/if}
        </li>
      {/each}
    </ol>
    <p role="status" aria-label="sailing plan to file, answer">{draft.words}</p>
    <!-- What is bought first changes what the voyage takes. -->
    {#if figures}<p aria-label="departure to file">{leaves?.first ? "" : "At her load now: "}{figures}</p>{/if}
  </section>
{/if}

<style>
  section {
    margin: 8px 0;
    padding: 8px 10px;
    border: 1px solid #d9a441;
    border-radius: 6px;
    background: rgba(12, 22, 34, 0.8);
  }
  .head,
  .acts {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    align-items: center;
    justify-content: space-between;
  }
  ol {
    margin: 6px 0;
    padding: 0;
    list-style: none;
  }
  li {
    padding: 2px 0;
  }
  li.refused {
    color: #ff9a8a;
  }
  .sub {
    color: #9fb4c6;
    font-size: 0.82rem;
  }
  p {
    margin: 0;
    font-size: 0.86rem;
  }
  input {
    width: 6rem;
  }
  button.armed {
    border-color: #d9a441;
    color: #ffdf9e;
  }
</style>
