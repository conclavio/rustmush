<script lang="ts">
  // Visual Pack Dependency DAG, Transitive Blast-Radius Explorer,
  // Safe Topological Publish Order, and 1-Click Cascade Requires Pin Sync (PR 31).
  import type { JsonValue } from "../lib/proto";
  import type { PackSummary } from "../lib/content/store";
  import {
    analyzeWorkspaceBlastRadius,
    formatPackDagSummary,
    formatReleaseWaveChecklist,
    healPackReleaseGraph,
    inspectPackNodeImpact,
    planPackReleaseWaves,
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
      latchedVersion?: number | null;
    }>;
    catalogPacks?: ReadonlyArray<
      Pick<PackSummary, "id" | "repo_path" | "version"> & { latched_version?: number | null }
    >;
    onSelectFile?: (packId: string) => void;
    onApplyUpdates?: (
      updates: Array<{ id: string; nextDoc: JsonValue }>,
      summary: string,
    ) => void;
  } = $props();

  const releasePlan = $derived(planPackReleaseWaves(stagedFiles, catalogPacks));
  const blastReport = $derived(analyzeWorkspaceBlastRadius(stagedFiles, catalogPacks));
  const dag = $derived(releasePlan.dag);
  const nodeById = $derived(new Map(dag.nodes.map((n) => [n.id, n])));

  let selectedNodeId = $state<string | null>(null);
  let copyFeedback = $state("");

  const activeImpact = $derived(
    selectedNodeId ? inspectPackNodeImpact(dag, selectedNodeId) : null,
  );
  const highlightedIds = $derived(
    activeImpact ? new Set(activeImpact.highlightedNodeIds) : null,
  );

  function edgeColor(status: DependencyEdgeStatus): string {
    if (status === "missing" || status === "self_cycle") return "#f87171";
    if (status === "version_drift") return "#fbbf24";
    return "#34d399";
  }

  function edgeStatusLabel(
    requiredVersion: number,
    actualVersion: number | null,
    status: DependencyEdgeStatus,
  ): string {
    if (status === "missing") return `v${requiredVersion} (missing)`;
    if (status === "self_cycle") return "self-cycle";
    if (status === "version_drift") return `v${requiredVersion} -> v${actualVersion ?? "?"}`;
    return `v${requiredVersion}`;
  }

  function toggleInspectNode(packId: string) {
    selectedNodeId = selectedNodeId === packId ? null : packId;
  }

  function handleSyncPins() {
    if (!onApplyUpdates) return;
    const res = syncStagedRequiresVersions(stagedFiles, catalogPacks);
    if (res.updates.length > 0) {
      onApplyUpdates(res.updates, res.summary);
    }
  }

  function handleHealReleaseGraph() {
    if (!onApplyUpdates) return;
    const res = healPackReleaseGraph(stagedFiles, catalogPacks, true);
    if (res.healed && res.updates.length > 0) {
      onApplyUpdates(res.updates, res.summary);
    }
  }

  async function handleCopySummary() {
    const md = `${formatPackDagSummary(dag)}\n${formatReleaseWaveChecklist(releasePlan)}\n${blastReport.markdownMatrix}`;
    try {
      await navigator.clipboard?.writeText(md);
      copyFeedback = "Copied graph summary to clipboard.";
    } catch {
      copyFeedback = "Clipboard unavailable.";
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
      <button type="button" class="copy-btn" onclick={handleCopySummary}>
        Copy Graph Summary
      </button>
    </div>
  </div>
  {#if copyFeedback}
    <div class="copy-status">{copyFeedback}</div>
  {/if}

  {#if stagedFiles.length > 0}
    <div class="wave-bar" data-testid="pack-release-wave-bar">
      <span
        class="chip"
        class:ok={releasePlan.releaseReadinessScore >= 90}
        class:warn={releasePlan.releaseReadinessScore >= 60 && releasePlan.releaseReadinessScore < 90}
        class:err={releasePlan.releaseReadinessScore < 60}
      >
        Release Plan: {releasePlan.releaseReadinessGrade} ({releasePlan.releaseReadinessScore}%)
      </span>
      <span class="chip">
        Waves: {releasePlan.waveCount} · Parallel: {releasePlan.maxParallelism}
      </span>
      {#if releasePlan.diamondConflicts.length > 0}
        <span class="chip err">
          {releasePlan.diamondConflicts.length} diamond conflict(s)
        </span>
      {/if}
      {#if releasePlan.cycleBackEdges.length > 0}
        <span class="chip err">
          {releasePlan.cycleBackEdges.length} cycle back-edge(s)
        </span>
      {/if}
      {#if releasePlan.criticalPath.length > 0}
        <span class="muted">
          Critical Path: {releasePlan.criticalPath.map((id) => id.replace(/^tacsim\.pack\./, "")).join(" -> ")}
        </span>
      {/if}
      {#if onApplyUpdates && releasePlan.needsHealing}
        <button
          type="button"
          class="sync-btn"
          data-testid="pack-heal-release-btn"
          onclick={handleHealReleaseGraph}
        >
          Heal Release Graph
        </button>
      {/if}
    </div>
    <div class="wave-bar" data-testid="pack-blast-radius-bar">
      <span
        class="chip"
        class:ok={blastReport.overallRiskTier === "isolated" || blastReport.overallRiskTier === "local"}
        class:warn={blastReport.overallRiskTier === "regional"}
        class:err={blastReport.overallRiskTier === "systemic"}
      >
        Blast Risk: {blastReport.overallRiskTier} ({blastReport.overallRiskScore}/100)
      </span>
      <span class="chip">
        Max Depth: {blastReport.maxCascadeDepth} · Latched Impact: {blastReport.latchedImpactedCount}
      </span>
      {#if blastReport.highestRiskPackId}
        <button
          type="button"
          class="order-chip"
          data-testid="blast-focus-top-btn"
          onclick={() => toggleInspectNode(blastReport.highestRiskPackId)}
        >
          Focus Top Risk: {blastReport.highestRiskPackId.replace(/^tacsim\.pack\./, "")}
        </button>
      {/if}
    </div>
  {/if}

  {#if dag.publishOrder.length > 0}
    <div class="publish-strip">
      <span class="muted">Safe Publish Order:</span>
      {#each dag.publishOrder as pid, idx (pid)}
        <button
          type="button"
          class="order-chip"
          class:active={selectedNodeId === pid}
          onclick={() => toggleInspectNode(pid)}
        >
          {idx + 1}. {pid.replace(/^tacsim\.pack\./, "")}
        </button>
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
            {@const edgeHighlighted = !highlightedIds || (highlightedIds.has(e.fromPackId) && highlightedIds.has(e.toPackId))}
            <line
              x1={toN.x + 76}
              y1={toN.y}
              x2={fromN.x - 76}
              y2={fromN.y}
              stroke={edgeColor(e.status)}
              stroke-width={e.status === "ok" ? (edgeHighlighted && highlightedIds ? 2.2 : 1.4) : 2.2}
              stroke-dasharray={e.status === "missing" ? "4 2" : undefined}
              opacity={edgeHighlighted ? 1 : 0.22}
            >
              <title>
                {e.fromPackId} requires {e.toPackId} v{e.requiredVersion} (actual: {e.actualVersion ?? "missing"})
              </title>
            </line>
          {/if}
        {/each}

        {#each dag.nodes as n (n.id)}
          {@const nodeHighlighted = !highlightedIds || highlightedIds.has(n.id)}
          {@const isSelected = selectedNodeId === n.id}
          <g
            transform={`translate(${n.x}, ${n.y})`}
            class="dag-node"
            role="button"
            tabindex="0"
            aria-label={`Inspect pack ${n.id}`}
            opacity={nodeHighlighted ? 1 : 0.28}
            onclick={() => toggleInspectNode(n.id)}
            onkeydown={(e) => {
              if (e.key === "Enter" || e.key === " ") {
                e.preventDefault();
                toggleInspectNode(n.id);
              }
            }}
          >
            <rect
              x="-76"
              y="-16"
              width="152"
              height="32"
              rx="5"
              fill={n.inCycle
                ? "rgba(127,29,29,0.7)"
                : isSelected
                  ? "rgba(56,189,248,0.34)"
                  : n.staged
                    ? "rgba(14,165,233,0.22)"
                    : "rgba(30,41,59,0.85)"}
              stroke={isSelected
                ? "#f8fafc"
                : n.inCycle
                  ? "#f87171"
                  : n.staged
                    ? "#38bdf8"
                    : "#64748b"}
              stroke-width={isSelected ? 2.2 : n.staged ? 1.5 : 1}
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

  {#if activeImpact}
    <div class="impact-card" role="region" aria-label="Pack impact inspector">
      <div class="impact-head">
        <div>
          <strong>{activeImpact.node.id}</strong>
          <span class="muted">
            · {activeImpact.node.repoPath} · v{activeImpact.node.version ?? "?"} · layer {activeImpact.node.layer} ({activeImpact.node.staged ? "staged" : "shipped"})
          </span>
        </div>
        <div class="dag-badges">
          {#if activeImpact.node.staged && onSelectFile}
            <button type="button" class="open-btn" onclick={() => onSelectFile?.(activeImpact.node.id)}>
              Open in Editor
            </button>
          {/if}
          <button type="button" class="copy-btn" onclick={() => (selectedNodeId = null)}>
            Clear Focus
          </button>
        </div>
      </div>

      <div class="impact-cols">
        <div class="impact-col">
          <span class="muted">
            Upstream Requires ({activeImpact.outgoingEdges.length} direct · {activeImpact.transitiveUpstream.length} transitive)
          </span>
          {#if activeImpact.outgoingEdges.length === 0}
            <span class="muted">Root pack (no upstream dependencies).</span>
          {:else}
            <div class="impact-list">
              {#each activeImpact.outgoingEdges as edge, idx (`out-${edge.toPackId}-${idx}`)}
                <button
                  type="button"
                  class="impact-pill"
                  class:warn={edge.status === "version_drift"}
                  class:err={edge.status === "missing" || edge.status === "self_cycle"}
                  onclick={() => toggleInspectNode(edge.toPackId)}
                >
                  {edge.toPackId.replace(/^tacsim\.pack\./, "")} · {edgeStatusLabel(edge.requiredVersion, edge.actualVersion, edge.status)}
                </button>
              {/each}
            </div>
          {/if}
        </div>

        <div class="impact-col">
          <span class="muted">
            Downstream Blast Radius ({activeImpact.transitiveDownstream.length} pack(s))
          </span>
          {#if activeImpact.transitiveDownstream.length === 0}
            <span class="muted">Leaf pack (no downstream dependents).</span>
          {:else}
            <div class="impact-list">
              {#each activeImpact.transitiveDownstream as depId (depId)}
                <button
                  type="button"
                  class="impact-pill"
                  onclick={() => toggleInspectNode(depId)}
                >
                  {depId.replace(/^tacsim\.pack\./, "")}
                </button>
              {/each}
            </div>
          {/if}
        </div>
      </div>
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
  .publish-strip,
  .wave-bar {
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
  .order-chip {
    cursor: pointer;
    font-size: 11px;
  }
  .order-chip.active {
    border-color: #38bdf8;
    background: rgba(14, 165, 233, 0.25);
  }
  .copy-btn,
  .open-btn,
  .impact-pill {
    border-radius: 4px;
    padding: 2px 7px;
    font-size: 11px;
    cursor: pointer;
    border: 1px solid rgba(148, 163, 184, 0.35);
    background: rgba(30, 41, 59, 0.9);
    color: #e2e8f0;
  }
  .open-btn {
    border-color: rgba(56, 189, 248, 0.65);
    background: rgba(14, 165, 233, 0.22);
    color: #bae6fd;
  }
  .copy-status {
    color: #a7f3d0;
    font-size: 10.5px;
  }
  .impact-card {
    padding: 7px 8px;
    border-radius: 5px;
    border: 1px solid rgba(56, 189, 248, 0.35);
    background: rgba(2, 6, 23, 0.72);
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .impact-head {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    align-items: center;
    gap: 6px;
  }
  .impact-cols {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(180px, 1fr));
    gap: 8px;
  }
  .impact-col {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .impact-list {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
  .impact-pill.warn {
    border-color: rgba(251, 191, 36, 0.55);
    color: #fde68a;
  }
  .impact-pill.err {
    border-color: rgba(248, 113, 113, 0.55);
    color: #fecaca;
  }
</style>
