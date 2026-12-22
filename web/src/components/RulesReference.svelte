<script lang="ts">
  import { findRulesCards, type RulesCard } from "$lib/tacsim/rulesCards";

  /** The static rules text. Only the open topic is in the page. */
  let { onQuery, onClose }: { onQuery: (cmd: string) => void; onClose: () => void } = $props();

  const SHOWN = 12;
  let search = $state("");
  let topic = $state.raw<RulesCard | null>(null);
  const found = $derived(findRulesCards(search));
  const text = $derived(topic?.read() ?? null);
</script>

<section aria-label="rules reference">
  <div class="row">
    <h3>Rules Reference</h3>
    <button type="button" onclick={onClose}>Hide</button>
  </div>
  <input type="search" bind:value={search} placeholder="Find a topic, for example: salvage" aria-label="Find a rules topic" />
  <div class="row">
    {#each found.slice(0, SHOWN) as card (card.title)}
      <button type="button" aria-pressed={card === topic} onclick={() => (topic = card)}>{card.title}</button>
    {:else}
      <p>No topic matches.</p>
    {/each}
  </div>
  {#if found.length > SHOWN}
    <p>{found.length - SHOWN} more match. Type another word to narrow the list.</p>
  {/if}
  {#if topic && text}
    <article aria-label={topic.title}>
      <div class="row">
        <strong>{topic.name}: {text.statusLabel}</strong>
        {#each text.asks as ask (ask.label)}
          <button type="button" onclick={() => onQuery(ask.command)}>{ask.label}</button>
        {/each}
      </div>
      <p>{text.advisoryNote}</p>
    </article>
  {/if}
</section>

<style>
  section {
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
    padding: 0.55rem 0.65rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.34);
    background: rgba(9, 19, 32, 0.88);
  }
  h3 {
    margin: 0;
    font-size: 0.8rem;
    text-transform: uppercase;
    color: #93c5fd;
  }
  .row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
  }
  p {
    margin: 0.25rem 0 0;
    color: var(--fg-muted);
    font-size: 0.78rem;
  }
  button {
    padding: 0.22rem 0.48rem;
    border: 1px solid rgba(78, 130, 178, 0.5);
    background: rgba(19, 34, 52, 0.9);
    color: #c2dff5;
    font-size: 0.78rem;
    cursor: pointer;
  }
  button[aria-pressed="true"] {
    border-color: #3dd69b;
  }
</style>
