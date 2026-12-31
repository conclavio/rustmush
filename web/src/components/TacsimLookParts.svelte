<script lang="ts">
  // What people read when they look at you, in its two parts: the game's line about the saved look, and
  // the description that the player wrote. Both come from the server (`tacsim.avatar`), and `look` prints
  // the same two. With `editable` the player's own part is a text box.
  import type { TacsimPortStore } from "$lib/stores/tacsim.svelte";

  let { tacsim, editable = false }: { tacsim: TacsimPortStore; editable?: boolean } = $props();
  const uid = $props.id();

  const own = $derived(tacsim.lookParts?.own ?? "");
  let draft = $state<string | null>(null);
  const oneLine = $derived((draft ?? own).replace(/\s*[\r\n]+\s*/g, " ").trim());
  const changed = $derived(draft !== null && oneLine !== own);

  function save(): void {
    if (changed) tacsim.saveSelfDescription(oneLine);
  }
</script>

{#if tacsim.lookParts}
  <section class="look-parts" aria-labelledby="{uid}-title">
    <h3 id="{uid}-title">What people read when they look at you</h3>
    <dl>
      <dt>First, the game's line about your saved look</dt>
      <dd class="line">
        {#if tacsim.lookParts?.line}
          {tacsim.lookParts.line}
        {:else}
          <span class="none">None, as you have no saved look.</span>
        {/if}
      </dd>
      <dt>
        {#if editable}<label for="{uid}-own">Below it, your own description</label>{:else}Below it, your own description{/if}
      </dt>
      <dd>
        {#if editable}
          <textarea
            id="{uid}-own"
            rows="3"
            maxlength="8000"
            placeholder="You have written none."
            value={draft ?? own}
            oninput={(e) => (draft = e.currentTarget.value)}
          ></textarea>
          <div class="row">
            <span role="status">{changed ? "Not saved yet" : ""}</span>
            <button type="button" disabled={!changed} onclick={save}>Save description</button>
          </div>
        {:else if own}
          <span class="own">{own}</span>
        {:else}
          <span class="none">You have written none.</span>
        {/if}
      </dd>
    </dl>
  </section>
{/if}

<style>
  .look-parts h3 {
    margin: 0 0 0.35rem;
    font-size: 0.78rem;
    letter-spacing: 0.03em;
    text-transform: uppercase;
    opacity: 0.8;
  }
  dl {
    margin: 0;
  }
  dt {
    font-size: 0.74rem;
    opacity: 0.8;
  }
  dd {
    margin: 0.1rem 0 0.5rem;
    font-size: 0.84rem;
    overflow-wrap: anywhere;
  }
  .own {
    white-space: pre-wrap;
  }
  .none {
    font-style: italic;
    opacity: 0.8;
  }
  textarea {
    box-sizing: border-box;
    width: 100%;
    resize: vertical;
    background: rgba(9, 17, 29, 0.85);
    border: 1px solid rgba(71, 85, 105, 0.6);
    border-radius: 6px;
    color: inherit;
    font: inherit;
    padding: 6px 8px;
  }
  .row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-top: 4px;
  }
  .row span {
    font-size: 0.74rem;
    color: #fbbf24;
  }
  .row button {
    background: rgba(30, 58, 95, 0.8);
    border: 1px solid rgba(56, 189, 248, 0.45);
    border-radius: 6px;
    color: #e0f2fe;
    cursor: pointer;
    font-size: 0.78rem;
    padding: 5px 11px;
  }
  .row button:disabled {
    opacity: 0.5;
    cursor: default;
  }
</style>
