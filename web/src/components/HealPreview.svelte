<script lang="ts">
  // Shows each change that a heal would make, old value to new value. Nothing is
  // changed until the author accepts.
  import { computeSemanticDiff } from "$lib/content/semantic-diff";
  import type { JsonValue } from "$lib/proto";

  let {
    files,
    onAccept,
    onCancel,
  }: {
    files: ReadonlyArray<{ id: string; before: JsonValue; after: JsonValue }>;
    onAccept: () => void;
    onCancel: () => void;
  } = $props();

  const rows = $derived(
    files.map((f) => ({
      id: f.id,
      // Every value in full: the author must see all that they accept.
      changes: computeSemanticDiff(f.before, f.after, Number.POSITIVE_INFINITY, (v) => JSON.stringify(v))
        .changes,
    })),
  );
</script>

<div class="heal-preview" role="group" aria-label="Changes this heal would make" data-testid="heal-preview">
  {#each rows as file (file.id)}
    <strong>{file.id}</strong>
    <ul>
      {#each file.changes as change, idx (idx)}
        <li>{change.summary}</li>
      {/each}
    </ul>
  {/each}
  <button type="button" data-testid="heal-accept-btn" onclick={onAccept}>Accept these changes</button>
  <button type="button" data-testid="heal-cancel-btn" onclick={onCancel}>Cancel</button>
</div>

<style>
  .heal-preview {
    flex-basis: 100%;
    margin: 6px 0;
    padding: 8px;
    border: 1px solid #30363d;
    border-radius: 4px;
    max-height: 260px;
    overflow: auto;
    overflow-wrap: anywhere;
  }
  ul {
    margin: 4px 0 8px;
    padding-left: 18px;
  }
</style>
