<script lang="ts">
  // Visual Pack Dependency DAG, Transitive Blast-Radius Explorer,
  // Safe Topological Publish Order, and 1-Click Cascade Requires Pin Sync (PR 31).
  import type { JsonValue } from "../lib/proto";
  import type { PackSummary } from "../lib/content/store";
  import {
    buildPackDependencyDag,
    syncStagedRequiresVersions,
    type DependencyEdgeStatus,
  } from "../lib/content/pack-dependency-dag";

  let {
    stagedFiles,
    catalogPacks = [],
    onSelectFile,
    onApplyUpdates,
  }: {
    stagedFiles: ReadonlyArray<{
      id: string;
      repoPath: string;
      currentDoc: JsonValue;
    }>;
    catalogPacks?: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">>;
    onSelectFile?: (packId: string) => void;
    onApplyUpdates?: (
      updates: Array<{ id: string; nextDoc: JsonValue }>,
      summary: string,
    ) => void;
  } = $props();

  const dag = $derived(buildPackDependencyDag(stagedFiles, catalogPacks));
  const nodeById = $derived(new Map(dag.nodes.map((n) => [n.id, n])));

  function edgeColor(status: DependencyEdgeStatus): string {
    if (status === "missing" || status === "self_cycle") return "#f87171";
    if (status === "version_drift") return "#fbbf24";
    return "#34d399";
  }

  function handleSyncPins() {
    if (!onApplyUpdates) return;
    const res = syncStagedRequiresVersions(stagedFiles, catalogPacks);
    if (res.updates.length > 0) {
      onApplyUpdates(res.updates, res.summary);
    }
  }
</script>

<div class="dag-box" aria-label="Pack dependency graph and cascade audit">
  <div class="dag-head">
    <strong>
      Pack Dependency Graph ({dag.nodes.length} packs · {dag.edges.length} requires)
    </strong>
    <div class="dag-badges">
      {#if dag.cyclePackIds.length > 0}
        <span class="chip err">Cycle: {dag.cyclePackIds.join(", ")}</span>
      {/if}
      {#if dag.missingCount > 0}
        <span class="chip err">{dag.missingCount} missing</span>
      {/if}
      {#if dag.duplicateRequiresCount > 0}
        <span class="chip warn">{dag.duplicateRequiresCount} duplicate requires</span>
      {/if}
      {#if dag.driftCount > 0}
        <span class="chip warn">{dag.driftCount} version drift</span>
      {:else if dag.missingCount === 0 && dag.cyclePackIds.length === 0 && dag.duplicateRequiresCount === 0}
        <span class="chip ok">Pins Synced</span>
      {/if}
      {#if onApplyUpdates && (dag.driftCount > 0 || dag.selfCycleCount > 0 || dag.duplicateRequiresCount > 0)}
        <button type="button" class="sync-btn" onclick={handleSyncPins}>
          {dag.driftCount > 0 ? "Sync Drifted Requires Pins" : "Repair Requires Pins"}
        </button>
      {/if}
    </div>
  </div>

  {#if dag.publishOrder.length > 0}
    <div class="publish-strip">
      <span class="muted">Safe Publish Order:</span>
      {#each dag.publishOrder as pid, idx (pid)}
        <span class="order-chip">
          {idx + 1}. {pid.replace(/^tacsim\.pack\./, "")}
        </span>
      {/each}
    </div>
  {/if}

  {#if dag.nodes.length > 0}
    <div class="dag-svg-wrap">
      <svg
        viewBox={`0 0 ${dag.width} ${dag.height}`}
        class="dag-svg"
        role="img"
        aria-label="Layered pack dependency graph"
      >
        {#each dag.edges as e, idx (`${e.fromPackId}-${e.toPackId}-${idx}`)}
          {@const fromN = nodeById.get(e.fromPackId)}
          {@const toN = nodeById.get(e.toPackId)}
          {#if fromN && toN}
            <line
              x1={toN.x + 76}
              y1={toN.y}
              x2={fromN.x - 76}
              y2={fromN.y}
              stroke={edgeColor(e.status)}
              stroke-width={e.status === "ok" ? 1.4 : 2.1}
              stroke-dasharray={e.status === "missing" ? "4 2" : undefined}
            >
              <title>
                {e.fromPackId} requires {e.toPackId} v{e.requiredVersion} (actual: {e.actualVersion ?? "missing"})
              </title>
            </line>
          {/if}
        {/each}

        {#each dag.nodes as n (n.id)}
          <!-- svelte-ignore a11y_click_events_have_key_events -->
          <!-- svelte-ignore a11y_no_static_element_interactions -->
          <g
            transform={`translate(${n.x}, ${n.y})`}
            class="dag-node"
            onclick={() => n.staged && onSelectFile?.(n.id)}
          >
            <rect
              x="-76"
              y="-16"
              width="152"
              height="32"
              rx="5"
              fill={n.inCycle
                ? "rgba(127,29,29,0.7)"
                : n.staged
                  ? "rgba(14,165,233,0.22)"
                  : "rgba(30,41,59,0.85)"}
              stroke={n.inCycle
                ? "#f87171"
                : n.staged
                  ? "#38bdf8"
                  : "#64748b"}
              stroke-width={n.staged ? 1.5 : 1}
            />
            <text x="0" y="-2" text-anchor="middle" class="node-id">
              {n.id.replace(/^tacsim\.pack\./, "").slice(0, 22)}
            </text>
            <text x="0" y="10" text-anchor="middle" class="node-sub">
              v{n.version ?? "?"} · {n.staged ? "staged" : "shipped"}{n.transitiveBlastRadius.length > 0 ? ` · blast ${n.transitiveBlastRadius.length}` : ""}
            </text>
          </g>
        {/each}
      </svg>
    </div>
  {/if}
</div>

<style>
  .dag-box {
    padding: 8px;
    border-radius: 6px;
    background: rgba(15, 23, 42, 0.85);
    border: 1px solid rgba(148, 163, 184, 0.25);
    display: flex;
    flex-direction: column;
    gap: 6px;
    font-size: 11px;
  }
  .dag-head,
  .dag-badges,
  .publish-strip {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
  .dag-head {
    justify-content: space-between;
  }
  .chip,
  .order-chip {
    padding: 2px 6px;
    border-radius: 4px;
    background: rgba(30, 41, 59, 0.88);
    border: 1px solid rgba(148, 163, 184, 0.28);
    color: #e2e8f0;
  }
  .chip.ok {
    border-color: rgba(52, 211, 153, 0.5);
    color: #a7f3d0;
  }
  .chip.warn {
    border-color: rgba(251, 191, 36, 0.5);
    color: #fde68a;
  }
  .chip.err {
    border-color: rgba(248, 113, 113, 0.5);
    color: #fecaca;
  }
  .sync-btn {
    background: rgba(245, 158, 11, 0.22);
    border: 1px solid #f59e0b;
    color: #fde68a;
    border-radius: 4px;
    padding: 2px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .dag-svg-wrap {
    overflow-x: auto;
  }
  .dag-svg {
    width: 100%;
    min-width: 320px;
    height: auto;
    display: block;
  }
  .dag-node {
    cursor: pointer;
  }
  .node-id {
    font-size: 9px;
    fill: #f8fafc;
    font-weight: 600;
  }
  .node-sub {
    font-size: 7.5px;
    fill: #94a3b8;
  }
  .muted {
    color: #94a3b8;
  }
</style>
