<script lang="ts">
  // Global Cross-Pack Omnibox Search & Reverse-Reference Impact Inspector
  // (Content Studio PR 16).
  import type { CatalogData, StudioSubTab } from "$lib/content/store";
  import {
    findEntityReferences,
    type GlobalSearchHit,
    searchCatalog,
    type SearchEntityKind,
  } from "$lib/content/global-search";

  let {
    catalog,
    onJump,
    onClose,
  }: {
    catalog: CatalogData;
    onJump: (tab: StudioSubTab, packId: string, label: string) => void;
    onClose: () => void;
  } = $props();

  let query = $state<string>("");
  let kindFilter = $state<SearchEntityKind>("all");
  let inspectedEntityId = $state<string>("");

  const hits = $derived<GlobalSearchHit[]>(searchCatalog(catalog, query, kindFilter, 36));
  const impact = $derived(
    inspectedEntityId ? findEntityReferences(inspectedEntityId, catalog) : null,
  );

  const FILTERS: Array<{ id: SearchEntityKind; label: string }> = [
    { id: "all", label: "All" },
    { id: "station", label: "Stations" },
    { id: "room", label: "Rooms" },
    { id: "npc", label: "Cast" },
    { id: "unit", label: "Units" },
    { id: "look", label: "Looks" },
    { id: "model", label: "Models" },
    { id: "port", label: "Ports" },
    { id: "good", label: "Goods" },
    { id: "pack", label: "Packs" },
  ];
</script>

<div class="search-card" role="dialog" aria-label="Global cross-pack search and reference explorer">
  <div class="search-head">
    <strong>Global Cross-Pack Search &amp; Reference Explorer</strong>
    <button type="button" class="mini-btn" onclick={onClose}>Close</button>
  </div>

  <div class="search-bar">
    <input
      type="text"
      class="search-input"
      placeholder="Search rooms, characters, ships, looks, baked models, ports, goods, or packs..."
      aria-label="Global catalog search query"
      bind:value={query}
    />
  </div>

  <div class="filter-pills">
    {#each FILTERS as f (f.id)}
      <button
        type="button"
        class="pill"
        class:active={kindFilter === f.id}
        onclick={() => (kindFilter = f.id)}
      >
        {f.label}
      </button>
    {/each}
  </div>

  <div class="search-split">
    <div class="results-col">
      <div class="col-head">Matches ({hits.length})</div>
      {#if hits.length === 0}
        <p class="muted">No matching entities in catalog for "{query}".</p>
      {:else}
        <div class="hit-list">
          {#each hits as hit (`${hit.kind}-${hit.entityId}-${hit.packId}`)}
            <div class="hit-row" class:selected={inspectedEntityId === hit.entityId}>
              <div class="hit-main">
                <div class="hit-title">
                  <span class="kind-badge">{hit.badge}</span>
                  <strong>{hit.title}</strong>
                </div>
                <small class="hit-sub">{hit.subtitle}</small>
              </div>
              <div class="hit-actions">
                <button
                  type="button"
                  class="mini-btn"
                  onclick={() => (inspectedEntityId = hit.entityId)}
                >
                  Usages
                </button>
                {#if hit.packId}
                  <button
                    type="button"
                    class="mini-btn primary"
                    onclick={() => {
                      onJump(hit.tab, hit.packId, hit.title);
                      onClose();
                    }}
                  >
                    Open
                  </button>
                {/if}
              </div>
            </div>
          {/each}
        </div>
      {/if}
    </div>

    <div class="impact-col" aria-label="Reverse-reference impact panel">
      <div class="col-head">Impact &amp; Usages</div>
      {#if !impact}
        <p class="muted">
          Click <strong>Usages</strong> on any search hit to trace every port, station, character, and look referencing that entity before renaming or retiring it.
        </p>
      {:else}
        <div class="impact-hdr">
          <code>{impact.entityId}</code>
          <span class="impact-badge" class:safe={impact.safeToRename}>
            {impact.safeToRename
              ? "Zero cross-references"
              : `${impact.references.length} reference(s)`}
          </span>
        </div>
        {#if impact.codeBoundWarnings.length > 0}
          <div class="warn-box">
            {#each impact.codeBoundWarnings as w, idx (idx)}
              <div>{w}</div>
            {/each}
          </div>
        {/if}
        {#if impact.references.length > 0}
          <div class="ref-list">
            {#each impact.references as r, idx (idx)}
              <div class="ref-row">
                <div>
                  <strong>{r.sourceKind}:</strong> {r.sourceLabel}
                  <div class="hit-sub">{r.relation}</div>
                </div>
                <button
                  type="button"
                  class="mini-btn"
                  onclick={() => {
                    onJump(r.sourceTab, r.sourcePackId, r.sourceLabel);
                    onClose();
                  }}
                >
                  Jump
                </button>
              </div>
            {/each}
          </div>
        {/if}
      {/if}
    </div>
  </div>
</div>

<style>
  .search-card {
    background: #141a24;
    border: 1px solid #58a6ff;
    border-radius: 6px;
    padding: 10px;
    margin: 6px 10px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .search-head,
  .filter-pills,
  .impact-hdr {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    flex-wrap: wrap;
  }
  .filter-pills {
    justify-content: flex-start;
  }
  .search-input {
    width: 100%;
    box-sizing: border-box;
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 5px 8px;
    font: inherit;
  }
  .pill,
  .mini-btn {
    background: #21262d;
    border: 1px solid #30363d;
    color: #c9d1d9;
    border-radius: 999px;
    padding: 2px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .pill.active {
    background: rgba(56, 139, 253, 0.2);
    border-color: #58a6ff;
    color: #79c0ff;
  }
  .mini-btn.primary {
    background: #238636;
    border-color: #2ea043;
    color: #ffffff;
  }
  .search-split {
    display: grid;
    grid-template-columns: 1.35fr 1fr;
    gap: 8px;
  }
  .results-col,
  .impact-col {
    background: #0d1117;
    border: 1px solid #21262d;
    border-radius: 5px;
    padding: 6px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .col-head {
    font-size: 11px;
    font-weight: 600;
    color: #8b949e;
    text-transform: uppercase;
  }
  .hit-list,
  .ref-list {
    display: flex;
    flex-direction: column;
    gap: 4px;
    max-height: 210px;
    overflow-y: auto;
  }
  .hit-row,
  .ref-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    padding: 4px 6px;
    border: 1px solid #21262d;
    border-radius: 4px;
    background: rgba(255, 255, 255, 0.02);
  }
  .hit-row.selected {
    border-color: #58a6ff;
    background: rgba(88, 166, 255, 0.1);
  }
  .hit-main {
    min-width: 0;
    flex: 1;
  }
  .hit-title {
    display: flex;
    align-items: center;
    gap: 5px;
  }
  .hit-sub {
    color: #8b949e;
    font-size: 10.5px;
  }
  .hit-actions {
    display: flex;
    gap: 4px;
    flex-shrink: 0;
  }
  .kind-badge,
  .impact-badge {
    font-size: 10px;
    padding: 1px 5px;
    border-radius: 4px;
    background: rgba(88, 166, 255, 0.16);
    color: #79c0ff;
  }
  .impact-badge.safe {
    background: rgba(63, 185, 80, 0.16);
    color: #7ee787;
  }
  .warn-box {
    padding: 4px 6px;
    border: 1px solid rgba(248, 81, 73, 0.45);
    background: rgba(248, 81, 73, 0.1);
    color: #ff7b72;
    border-radius: 4px;
    font-size: 11px;
  }
  .muted {
    color: #8b949e;
    margin: 0;
  }
</style>
