<script lang="ts">
  // Global Cross-Pack Omnibox Search & Reverse-Reference Impact Inspector
  // (Content Studio PR 16).
  import { onMount } from "svelte";
  import type { JsonValue } from "$lib/proto";
  import type { CatalogData, StudioSubTab } from "$lib/content/store";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import {
    auditCatalogOrphans,
    countCatalogHitsByKind,
    findEntityReferences,
    previewWorkspaceFindReplace,
    refactorBlockedReasons,
    type GlobalSearchHit,
    searchCatalog,
    type SearchEntityKind,
  } from "$lib/content/global-search";

  let {
    catalog,
    stagedFiles = [],
    onJump,
    onApplyRefactor,
    onClose,
  }: {
    catalog: CatalogData;
    stagedFiles?: readonly StagedWorkspaceFile[];
    onJump: (tab: StudioSubTab, packId: string, label: string) => void;
    onApplyRefactor?: (
      updates: Array<{ id: string; nextDoc: JsonValue }>,
      summary: string,
    ) => boolean | void;
    onClose: () => void;
  } = $props();

  let query = $state<string>("");
  let kindFilter = $state<SearchEntityKind>("all");
  let inspectedEntityId = $state<string>("");
  let inspectedEntityKind = $state<SearchEntityKind | undefined>(undefined);
  let activeIndex = $state<number>(0);
  let mode = $state<"search" | "orphans" | "refactor">("search");
  let refactorFind = $state<string>("");
  let refactorReplace = $state<string>("");
  let refactorFilter = $state<string>("");
  let refactorIncludeKeys = $state<boolean>(true);
  let refactorExactOnly = $state<boolean>(false);
  let refactorMatchCase = $state<boolean>(true);
  let refactorNotice = $state<string>("");
  let searchInput = $state<HTMLInputElement | null>(null);

  const hits = $derived<GlobalSearchHit[]>(searchCatalog(catalog, query, kindFilter, 36));
  const kindCounts = $derived(countCatalogHitsByKind(catalog, query));
  const orphanAudit = $derived(auditCatalogOrphans(catalog));
  const refactorPreview = $derived(
    mode === "refactor"
      ? previewWorkspaceFindReplace(
          stagedFiles,
          {
            findText: refactorFind,
            replaceText: refactorReplace,
            includeKeys: refactorIncludeKeys,
            exactStringOnly: refactorExactOnly,
            matchCase: refactorMatchCase,
            fileFilter: refactorFilter,
          },
          catalog,
        )
      : null,
  );

  function applyRefactorNow(): void {
    if (!refactorPreview || refactorPreview.totalReplacements === 0 || refactorPreview.safetyVerdict === "blocked") {
      return;
    }
    const { updatedDocs, summary } = refactorPreview;
    if (onApplyRefactor?.(updatedDocs, summary) === false) return;
    refactorNotice = summary;
  }
  const clampedActiveIndex = $derived(
    hits.length === 0 ? -1 : Math.max(0, Math.min(activeIndex, hits.length - 1)),
  );
  const impact = $derived(
    inspectedEntityId ? findEntityReferences(inspectedEntityId, catalog, inspectedEntityKind) : null,
  );

  onMount(() => {
    searchInput?.focus();
  });

  function openHit(hit: GlobalSearchHit): void {
    if (!hit.packId) return;
    onJump(hit.tab, hit.packId, hit.title);
    onClose();
  }

  function handleSearchKeydown(e: KeyboardEvent): void {
    if (e.key === "Escape") {
      e.preventDefault();
      onClose();
      return;
    }
    if (hits.length === 0) return;
    if (e.key === "ArrowDown") {
      e.preventDefault();
      activeIndex = (clampedActiveIndex + 1) % hits.length;
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      activeIndex = (clampedActiveIndex - 1 + hits.length) % hits.length;
    } else if (e.key === "Enter") {
      const current = hits[clampedActiveIndex];
      if (!current) return;
      e.preventDefault();
      if (e.shiftKey) {
        inspectedEntityId = current.entityId;
        inspectedEntityKind = current.kind;
      } else {
        openHit(current);
      }
    }
  }

  const FILTERS: Array<{ id: SearchEntityKind; label: string }> = [
    { id: "all", label: "All" },
    { id: "station", label: "Stations" },
    { id: "room", label: "Rooms" },
    { id: "item", label: "Items" },
    { id: "npc", label: "Cast" },
    { id: "lore", label: "Lore" },
    { id: "unit", label: "Units" },
    { id: "look", label: "Looks" },
    { id: "model", label: "Models" },
    { id: "port", label: "Ports" },
    { id: "good", label: "Goods" },
    { id: "cluster", label: "Clusters" },
    { id: "pack", label: "Packs" },
  ];
</script>

<div class="search-card" role="dialog" aria-label="Global cross-pack search and reference explorer">
  <div class="search-head">
    <strong>Global Cross-Pack Search &amp; Reference Explorer</strong>
    <div class="head-actions">
      <button
        type="button"
        class="mini-btn"
        aria-pressed={mode === "orphans"}
        onclick={() => (mode = mode === "orphans" ? "search" : "orphans")}
      >
        {mode === "orphans" ? "Back to Search" : `Orphans (${orphanAudit.totalOrphans})`}
      </button>
      <button
        type="button"
        class="mini-btn"
        data-testid="toggle-refactor-mode-btn"
        aria-pressed={mode === "refactor"}
        onclick={() => (mode = mode === "refactor" ? "search" : "refactor")}
      >
        {mode === "refactor" ? "Back to Search" : `Find & Replace (${stagedFiles.length})`}
      </button>
      <button type="button" class="mini-btn" onclick={onClose}>Close</button>
    </div>
  </div>

  {#if mode === "refactor"}
    <div class="orphan-panel" data-testid="cross-pack-refactor-panel">
      <div class="search-bar">
        <input
          type="text"
          aria-label="Refactor find text"
          placeholder="Find across staged packs (e.g. room.c10_concourse or Ceres)"
          bind:value={refactorFind}
        />
        <input
          type="text"
          aria-label="Refactor replace text"
          placeholder="Replace with..."
          bind:value={refactorReplace}
        />
        <input
          type="text"
          aria-label="Refactor file filter"
          placeholder="Optional pack/path filter"
          bind:value={refactorFilter}
        />
      </div>
      <div class="orphan-summary">
        <label><input type="checkbox" bind:checked={refactorIncludeKeys} /> Include entry keys</label>
        <label><input type="checkbox" bind:checked={refactorExactOnly} /> Exact match</label>
        <label><input type="checkbox" bind:checked={refactorMatchCase} /> Match case</label>
        {#if onApplyRefactor && refactorPreview}
          <button
            type="button"
            class="mini-btn primary"
            data-testid="apply-refactor-btn"
            disabled={refactorPreview.totalReplacements === 0 || refactorPreview.safetyVerdict === "blocked"}
            onclick={applyRefactorNow}
          >
            Apply Refactor ({refactorPreview.totalReplacements})
          </button>
        {/if}
      </div>
      {#if refactorNotice}
        <div class="hit-sub" role="status">{refactorNotice}</div>
      {/if}
      {#if refactorPreview}
        <div class="orphan-summary" data-testid="refactor-safety-banner">
          <strong>{refactorPreview.summary}</strong>
        </div>
        {#if refactorPreview.safetyVerdict === "blocked"}
          <div class="hit-sub" data-testid="refactor-blocked-reason">
            Blocked: {refactorBlockedReasons(refactorPreview).join("; ")}.
          </div>
        {/if}
        {#if refactorPreview.affectedFiles.length > 0}
          <div class="hit-list">
            {#each refactorPreview.affectedFiles as af (af.id)}
              <div class="hit-row">
                <div class="hit-main">
                  <div class="hit-title">
                    <span class="kind-badge">{af.matchCount} hit(s)</span>
                    <strong>{af.id}</strong>
                  </div>
                  <small class="hit-sub">
                    {af.repoPath} · {af.keyRenamesCount} key(s) · {af.valueReplacementsCount} value(s)
                    {#if af.samplePaths.length > 0} · {af.samplePaths.slice(0, 3).join(", ")}{/if}
                  </small>
                </div>
              </div>
            {/each}
          </div>
        {/if}
      {/if}
    </div>
  {:else if mode === "orphans"}
    <div class="orphan-panel" data-testid="catalog-orphan-auditor">
      <div class="orphan-summary">
        <span>
          Cleanliness: <strong>{orphanAudit.cleanlinessScore}%</strong> ·
          {orphanAudit.errorCount} error(s) · {orphanAudit.warningCount} warning(s)
        </span>
        {#if orphanAudit.totalModelBytesWasted > 0}
          <span class="hit-sub">
            Unused baked models: {Math.round(orphanAudit.totalModelBytesWasted / 1024)} KB
          </span>
        {/if}
      </div>
      {#if orphanAudit.items.length === 0}
        <p class="muted">No orphaned or unused assets detected across the loaded catalog.</p>
      {:else}
        <div class="hit-list">
          {#each orphanAudit.items as item (`${item.category}-${item.entityId}`)}
            <div class="hit-row">
              <div class="hit-main">
                <div class="hit-title">
                  <span class="kind-badge">{item.category}</span>
                  <strong>{item.title}</strong>
                </div>
                <small class="hit-sub">{item.detail}</small>
              </div>
              {#if item.packId}
                <button
                  type="button"
                  class="mini-btn primary"
                  onclick={() => {
                    onJump(item.tab, item.packId, item.title);
                    onClose();
                  }}
                >
                  Open
                </button>
              {/if}
            </div>
          {/each}
        </div>
      {/if}
    </div>
  {:else}

  <div class="search-bar">
    <input
      bind:this={searchInput}
      type="text"
      class="search-input"
      placeholder="Search rooms, items, characters, lore, ships, looks, models, ports, goods, clusters, or packs..."
      aria-label="Global catalog search query"
      bind:value={query}
      oninput={() => (activeIndex = 0)}
      onkeydown={handleSearchKeydown}
    />
  </div>

  <div class="filter-pills">
    {#each FILTERS as f (f.id)}
      <button
        type="button"
        class="pill"
        class:active={kindFilter === f.id}
        onclick={() => {
          kindFilter = f.id;
          activeIndex = 0;
        }}
      >
        {f.label} ({kindCounts[f.id] ?? 0})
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
          {#each hits as hit, idx (`${hit.kind}-${hit.entityId}-${hit.packId}-${idx}`)}
            <div
              class="hit-row"
              class:selected={inspectedEntityId === hit.entityId}
              class:keyboard-active={clampedActiveIndex === idx}
            >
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
                  onclick={() => {
                    activeIndex = idx;
                    inspectedEntityId = hit.entityId;
                    inspectedEntityKind = hit.kind;
                  }}
                >
                  Usages
                </button>
                {#if hit.packId}
                  <button
                    type="button"
                    class="mini-btn primary"
                    onclick={() => openHit(hit)}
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
            {#if !impact.traced && impact.references.length === 0}
              Not traced
            {:else if !impact.traced}
              {impact.references.length} reference(s) (partial)
            {:else if impact.safeToRename}
              Zero cross-references
            {:else}
              {impact.references.length} reference(s)
            {/if}
          </span>
        </div>
        {#if impact.untracedReason}
          <div class="warn-box">{impact.untracedReason}</div>
        {/if}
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
  <div class="kbd-hint">
    Keyboard: ArrowUp / ArrowDown to move · Enter to open · Shift+Enter to inspect usages · Esc to close
  </div>
  {/if}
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
  .impact-hdr,
  .head-actions,
  .orphan-summary {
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
  .hit-row.keyboard-active {
    outline: 1px solid #79c0ff;
    background: rgba(88, 166, 255, 0.08);
  }
  .kbd-hint {
    font-size: 10.5px;
    color: #8b949e;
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
