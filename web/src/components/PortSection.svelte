<script lang="ts">
  // One section of a port feed in a window (doc 53 unit CL.20a). It draws the section when there is
  // one, and otherwise says why there is none, so that a lost or refused answer never looks like an
  // empty list.
  import type { Snippet } from "svelte";
  import type { SectionView, Trouble } from "$lib/stores/portFeeds.svelte";

  let {
    view,
    onRefresh,
    children,
  }: {
    view: SectionView;
    onRefresh: () => void;
    /** The section, and the whole answer for its header. */
    children: Snippet<[unknown, Record<string, unknown>]>;
  } = $props();

  const why = (trouble: Trouble): string =>
    trouble.state === "refused" ? trouble.text : "No answer from the game.";
</script>

{#snippet failed(line: string)}
  <p role="alert">
    {line}
    <button type="button" onclick={onRefresh}>Ask again</button>
  </p>
{/snippet}

{#if view.state === "loading"}
  <p role="status">Loading…</p>
{:else if view.state === "not_here"}
  <p>There is nothing here for you.</p>
{:else if view.state === "data"}
  {#if view.trouble}
    {@render failed(`This may be out of date. ${why(view.trouble)}`)}
  {/if}
  {@render children(view.data, view.frame)}
{:else}
  {@render failed(why(view))}
{/if}
