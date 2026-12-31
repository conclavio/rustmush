<script lang="ts">
  // A repair button. It shows what the repair would change and applies it only when the
  // author accepts.
  import type { Snippet } from "svelte";
  import type { JsonValue } from "$lib/proto";
  import HealPreview from "./HealPreview.svelte";

  let {
    doc,
    heal,
    onAccept,
    children,
    ...rest
  }: {
    doc: JsonValue;
    /** The repaired document. The same content as `doc` means there is nothing to repair. */
    heal: () => JsonValue;
    onAccept: (nextDoc: JsonValue) => void;
    children: Snippet;
    "data-testid"?: string;
  } = $props();

  let proposal = $state.raw<{ before: JsonValue; after: JsonValue } | null>(null);
  // An edit made since the button was pressed drops the proposal.
  const shown = $derived(proposal && proposal.before === doc ? proposal : null);
  const empty = $derived(
    shown !== null && JSON.stringify(shown.before) === JSON.stringify(shown.after),
  );
</script>

<button type="button" class="heal-btn" {...rest} onclick={() => (proposal = { before: doc, after: heal() })}>
  {@render children()}
</button>
{#if shown && empty}
  <span role="status">This repair changes nothing.</span>
{:else if shown}
  <HealPreview
    files={[{ id: "Changes to this pack", before: shown.before, after: shown.after }]}
    onAccept={() => {
      const next = shown.after;
      proposal = null;
      onAccept(next);
    }}
    onCancel={() => (proposal = null)}
  />
{/if}

<style>
  .heal-btn {
    padding: 2px 8px;
    border: 1px solid #30363d;
    border-radius: 4px;
    background: #21262d;
    color: #c9d1d9;
    font-size: 11px;
    cursor: pointer;
  }
</style>
