<script lang="ts">
  // The arena beside the map of the Terrain & Arena Studio: hold objective, key spots, waypoints and spawns by
  // number and by name, scenario presets, and the advice on roads and fairness. It works on the arena's
  // file, so that a field it does not know stays. The map draws what it edits.
  import type { JsonValue } from "../lib/proto";
  import type { CatalogData } from "../lib/content/store";
  import type { StagedWorkspaceFile } from "../lib/content/workspace-pr";
  import { SHIPPED_GUNS } from "../lib/content/shipped-guns";
  import {
    ARENA_SCENARIO_PRESETS,
    type ArenaScenarioPresetId,
    MAX_ARENA_UNITS,
    MAX_HOLD_RADIUS_CELLS,
    MAX_KEY_SPOTS,
    MAX_HOLD_MS,
    MIN_HOLD_MS,
    addArenaHoldMode,
    addArenaKeySpot,
    arenaNoteOf,
    arenaSpotNameProblem,
    addArenaTankSpawn,
    addArenaWaypointNode,
    analyzeArenaPack,
    applyArenaScenarioPreset,
    mirrorRedToBlueSpawns,
    moveArenaKeySpot,
    parseArenaPack,
    removeArenaHoldMode,
    removeArenaKeySpot,
    removeArenaTankSpawn,
    removeArenaWaypointNode,
    renameArenaKeySpot,
    setArenaNote,
    toggleArenaWaypointEdge,
    updateArenaHoldMode,
    updateArenaTankSpawn,
  } from "../lib/content/arena-studio";
  import {
    type ArenaSuitePackInput,
    analyzeArenaMatchFairness,
    analyzeArenaReadiness,
    auditArenaRoutes,
    autoBalanceArenaFairness,
    benchmarkArenaSuite,
    healArenaGraphAndSpawns,
  } from "../lib/content/arena-route-audit";
  import HealButton from "./HealButton.svelte";

  let {
    doc,
    catalog = null,
    stagedFiles = [],
    onChange,
    selectedSpawn = -1,
    onSelectSpawn,
    onMuster,
    onLook,
  }: {
    doc: JsonValue;
    catalog?: CatalogData | null;
    stagedFiles?: readonly StagedWorkspaceFile[];
    onChange: (nextDoc: JsonValue) => void;
    /** The spawn that the map's Tanks tool moves, by its place in the file. */
    selectedSpawn?: number;
    onSelectSpawn?: (index: number) => void;
    /** Muster six tanks a side anew on ground that they can stand on. Left out while there is no ground. */
    onMuster?: () => void;
    /** Look from a cell in the preview. */
    onLook?: (x: number, y: number, headingDeg?: number) => void;
  } = $props();

  let newWpId = $state("spur_new");
  let newWpX = $state(128);
  let newWpY = $state(140);
  let connectFrom = $state("xroads");
  let edgeNodeA = $state("muster_red");
  let edgeNodeB = $state("xroads");
  let newSpotName = $state("North Ridge");
  let newSpotX = $state(128);
  let newSpotY = $state(140);
  let selectedPresetId = $state<ArenaScenarioPresetId>("crossroads_basin");
  let suiteCopyNote = $state<string>("");
  /** Why the last new name of a key spot was not taken. */
  let renameProblem = $state<string>("");

  function renameSpot(input: HTMLInputElement, name: string): void {
    const next = input.value;
    const others = (report?.arena.keySpots ?? []).map((s) => s.name).filter((n) => n !== name);
    renameProblem = arenaSpotNameProblem(next, others) ?? "";
    if (renameProblem) input.value = name;
    else onChange(renameArenaKeySpot(doc, name, next));
  }

  const report = $derived.by(() => analyzeArenaPack(doc));
  const newSpotProblem = $derived(
    arenaSpotNameProblem(newSpotName.trim(), (report?.arena.keySpots ?? []).map((s) => s.name)),
  );
  const routeAudit = $derived.by(() => auditArenaRoutes(doc));
  const fairnessReport = $derived.by(() => analyzeArenaMatchFairness(doc));
  const arenaReadiness = $derived.by(() => analyzeArenaReadiness(doc));
  const suiteBenchmark = $derived.by(() => {
    const activeParsed = parseArenaPack(doc);
    const activeEntryId = activeParsed?.entryId ?? "";
    const packs: ArenaSuitePackInput[] = [];
    if (activeParsed) {
      packs.push({ packId: activeEntryId || "active_arena", doc });
    }
    let skippedActiveSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc) continue;
      const parsed = parseArenaPack(sf.currentDoc);
      if (!parsed) continue;
      if (!skippedActiveSelf && activeEntryId && parsed.entryId === activeEntryId) {
        skippedActiveSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id || parsed.entryId, doc: sf.currentDoc });
    }
    return benchmarkArenaSuite(packs);
  });

  async function copySuiteBenchmarkMarkdown(): Promise<void> {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(suiteBenchmark.markdownReport);
        suiteCopyNote = "Copied Playlist Benchmark (.md)";
        return;
      } catch {
        // fall through
      }
    }
    suiteCopyNote = "Generated Playlist Benchmark (.md)";
  }
  const unitOptions = $derived<string[]>(
    catalog?.units && catalog.units.length > 0
      ? catalog.units.map((u) => u.unit_id)
      : [...SHIPPED_GUNS.units.keys()].sort(),
  );
</script>

{#if report}
  {@const arena = report.arena}
  <div class="arena-panel" data-testid="arena-panel">
    <div class="arena-summary" data-testid="arena-readiness-bar">
      <span
        class="pill"
        class:ok={arenaReadiness.readyForRelease}
        class:warn={!arenaReadiness.readyForRelease}
      >
        Arena advice score: <strong>{arenaReadiness.readinessScore}%</strong>
      </span>
      <span class="pill">
        Routes {arenaReadiness.routeHealthScore}% · Fairness {arenaReadiness.matchFairnessScore}% · {arenaReadiness.totalErrors} err / {arenaReadiness.totalWarnings} warn
      </span>
    </div>
    <div class="arena-summary" data-testid="arena-suite-benchmark-bar">
      <span
        class="pill"
        class:ok={suiteBenchmark.errorCount === 0 && suiteBenchmark.warningCount === 0}
        class:warn={suiteBenchmark.errorCount > 0 || suiteBenchmark.warningCount > 0}
      >
        Playlist advice score: <strong>{suiteBenchmark.playlistScore}%</strong>
      </span>
      <span class="pill">
        {suiteBenchmark.totalMaps} map(s) · {suiteBenchmark.readyMapCount}/{suiteBenchmark.totalMaps} clear · Scales {suiteBenchmark.coveredScaleTiers.length}/3 · Pacings {suiteBenchmark.coveredPacingTiers.length}/3 · {suiteBenchmark.distinctUnitHulls.length} hull(s)
      </span>
      <button
        type="button"
        class="action-btn"
        data-testid="copy-arena-suite-md-btn"
        onclick={copySuiteBenchmarkMarkdown}
      >
        Copy Playlist Benchmark (.md)
      </button>
      {#if suiteCopyNote}
        <span class="pill ok" data-testid="arena-suite-copy-note">{suiteCopyNote}</span>
      {/if}
    </div>
    <div class="arena-summary">
      <span class="pill">
        Grid: <strong>{arena.cols}×{arena.rows} ({arena.widthM}m × {arena.heightM}m)</strong>
      </span>
      <span class="pill">
        Spawns: <strong>Red {report.redCount} vs Blue {report.blueCount}</strong>
      </span>
      <span class="pill" class:ok={report.mustersConnected} class:warn={!report.mustersConnected}>
        Waypoints: <strong>{arena.waypointNodes.length} nodes · {report.roadNetworkKm} km · {report.connectedComponents} comp</strong>
      </span>
      <select
        class="preset-select"
        aria-label="Arena tactical scenario preset"
        bind:value={selectedPresetId}
      >
        {#each ARENA_SCENARIO_PRESETS as preset (preset.id)}
          <option value={preset.id}>{preset.label}</option>
        {/each}
      </select>
      <button
        type="button"
        class="action-btn"
        onclick={() => onChange(applyArenaScenarioPreset(doc, selectedPresetId))}
      >
        Apply Scenario Preset
      </button>
      <button
        type="button"
        class="action-btn"
        onclick={() => onChange(mirrorRedToBlueSpawns(doc))}
      >
        Mirror Red to Blue Spawns
      </button>
      {#if healArenaGraphAndSpawns(doc).fixedCount > 0}
        <HealButton
          doc={doc}
          heal={() => healArenaGraphAndSpawns(doc).doc}
          onAccept={onChange}
        >
          Heal Waypoint Graph &amp; Spawns
        </HealButton>
      {/if}
    </div>

    {#if fairnessReport}
      <div class="arena-diag" data-testid="arena-match-fairness">
        <strong>
          Match Fairness: {fairnessReport.matchFairnessScore}%
        </strong>
        {#each fairnessReport.holdWindows as hw (hw.modeIndex)}
          <span class="diag-tag" class:err={!hw.contestedBeforeCapture}>
            {hw.spotName}: Hold {hw.holdSeconds}s · First {hw.firstArrivalTeam} ({hw.arrivalAdvantageS}s skew) ·
            {hw.contestedBeforeCapture ? `Contest +${hw.contestMarginS}s` : `Uncontestable (${hw.contestMarginS}s)`}
          </span>
        {/each}
        {#if fairnessReport.spawnDelta > 0 || fairnessReport.uncontestableModeCount > 0 || fairnessReport.entryAreaDeltaPct > 25 || fairnessReport.holdWindows.length === 0}
          <HealButton doc={doc} heal={() => autoBalanceArenaFairness(doc).doc} onAccept={onChange}>
            Auto-Balance Fairness
          </HealButton>
        {/if}
      </div>
    {/if}

    {#if routeAudit}
      <div class="arena-diag" data-testid="arena-route-audit">
        <strong>
          Road-Network Arrival Timing ({routeAudit.routeHealthScore}%):
        </strong>
        {#each routeAudit.objectives as obj, oIdx (`${obj.spotName}-${oIdx}`)}
          <span class="diag-tag">
            {obj.spotName}: Red {obj.redRoadM}m ({obj.redTankS}s tank / {obj.redScoutS}s scout / {obj.redWalkerS}s walker) vs Blue {obj.blueRoadM}m ({obj.blueTankS}s tank) · Δ {obj.roadDeltaM}m
          </span>
        {/each}
        {#each routeAudit.findings as rf, rIdx (`${rf.code}-${rIdx}`)}
          <span class="diag-tag" class:err={rf.severity === "error"}>
            [{rf.code}] {rf.message}
          </span>
        {/each}
      </div>
    {/if}

    {#if report.diagnostics.length > 0}
      <div class="arena-diag" role="status">
        <strong>Arena Checks ({report.diagnostics.length}):</strong>
        {#each report.diagnostics as d, i (i)}
          <span class="diag-tag" class:err={d.severity === "error"}>
            [{d.code}] {d.message}
          </span>
        {/each}
      </div>
    {/if}

    <div class="sub-card" data-testid="hold-objective-panel">
      <div class="card-head">
        <strong>Hold Objective &amp; Distance Symmetry ({arena.modes.length})</strong>
        <button
          type="button"
          class="mini-btn"
          disabled={arena.keySpots.length === 0 || arena.modes.some((m) => m.mode === "hold")}
          onclick={() => onChange(addArenaHoldMode(doc))}
        >
          + Hold Mode
        </button>
      </div>
      {#each report.objectiveFairness as obj, mIdx (`${obj.spot}-${mIdx}`)}
        {@const rawMode = arena.modes[mIdx]}
        <div class="obj-row">
          <span><strong>{obj.spot}</strong> ({obj.mode}, {obj.radiusM}m, {obj.holdSeconds}s)</span>
          <span class:ok-txt={obj.balanced && !obj.overlapsEntryZone} class:warn-txt={!obj.balanced || obj.overlapsEntryZone}>
            Red {obj.redDistM}m vs Blue {obj.blueDistM}m (Δ {obj.deltaM}m){obj.overlapsEntryZone ? " · overlaps zone" : ""}
          </span>
        </div>
        {#if rawMode}
          <div class="coord-row">
            <select
              aria-label="Hold mode {mIdx + 1} spot"
              value={rawMode.spot}
              onchange={(e) =>
                onChange(
                  updateArenaHoldMode(doc, mIdx, {
                    spot: (e.currentTarget as HTMLSelectElement).value,
                  }),
                )}
            >
              {#each arena.keySpots as sp, i (i)}
                <option value={sp.name}>{sp.name}</option>
              {/each}
            </select>
            <input
              type="number"
              min="1"
              max={MAX_HOLD_RADIUS_CELLS}
              aria-label="Hold mode {mIdx + 1} radius cells"
              value={rawMode.radiusCells}
              onchange={(e) =>
                onChange(
                  updateArenaHoldMode(doc, mIdx, {
                    radiusCells: Number((e.currentTarget as HTMLInputElement).value) || 1,
                  }),
                )}
            />
            <span class="muted">cells</span>
            <input
              type="number"
              min={MIN_HOLD_MS / 1000}
              max={MAX_HOLD_MS / 1000}
              step="5"
              aria-label="Hold mode {mIdx + 1} hold seconds"
              value={Math.round(rawMode.holdMs / 1000)}
              onchange={(e) =>
                onChange(
                  updateArenaHoldMode(doc, mIdx, {
                    holdMs: (Number((e.currentTarget as HTMLInputElement).value) || 10) * 1000,
                  }),
                )}
            />
            <span class="muted">s hold</span>
            <button
              type="button"
              class="mini-btn danger"
              aria-label="Remove hold mode {mIdx + 1}"
              title="Without a hold the ground is fought to elimination"
              onclick={() => onChange(removeArenaHoldMode(doc, mIdx))}
            >
              ×
            </button>
          </div>
        {/if}
      {/each}
    </div>

    <div class="sub-card">
      <div class="card-head">
        <strong>Key Spots ({arena.keySpots.length}/{MAX_KEY_SPOTS})</strong>
      </div>
      <div class="wp-add-row">
        <input
          type="text"
          aria-label="New key spot name"
          placeholder="Spot name"
          bind:value={newSpotName}
        />
        <input
          type="number"
          min="0"
          max={arena.cols - 1}
          aria-label="New key spot X"
          bind:value={newSpotX}
        />
        <input
          type="number"
          min="0"
          max={arena.rows - 1}
          aria-label="New key spot Y"
          bind:value={newSpotY}
        />
        <button
          type="button"
          class="mini-btn"
          disabled={arena.keySpots.length >= MAX_KEY_SPOTS || newSpotProblem !== null}
          onclick={() =>
            onChange(addArenaKeySpot(doc, newSpotName, newSpotX, newSpotY))}
        >
          Add Spot
        </button>
        {#if newSpotName.trim() && newSpotProblem}
          <span class="row-lbl" data-testid="spot-name-problem">{newSpotProblem}</span>
        {/if}
      </div>
      {#if renameProblem}
        <span class="warn-txt" role="alert">Not renamed: {renameProblem}.</span>
      {/if}
      {#each arena.keySpots as sp, i (i)}
        {@const usedByMode = arena.modes.some((m) => m.spot === sp.name)}
        <div class="coord-row">
          <input
            type="text"
            aria-label="Name of spot {sp.name}"
            value={sp.name}
            onchange={(e) => renameSpot(e.currentTarget as HTMLInputElement, sp.name)}
          />
          <input
            type="number"
            min="0"
            max={arena.cols - 1}
            aria-label="Spot {sp.name} X"
            value={sp.x}
            onchange={(e) =>
              onChange(
                moveArenaKeySpot(
                  doc,
                  sp.name,
                  Number((e.currentTarget as HTMLInputElement).value) || 0,
                  sp.y,
                ),
              )}
          />
          <input
            type="number"
            min="0"
            max={arena.rows - 1}
            aria-label="Spot {sp.name} Y"
            value={sp.y}
            onchange={(e) =>
              onChange(
                moveArenaKeySpot(
                  doc,
                  sp.name,
                  sp.x,
                  Number((e.currentTarget as HTMLInputElement).value) || 0,
                ),
              )}
          />
          {#if onLook}
            <button type="button" class="mini-btn" title="Look from here in the preview" onclick={() => onLook(sp.x, sp.y)}>
              Cam
            </button>
          {/if}
          <button
            type="button"
            class="mini-btn danger"
            aria-label="Remove key spot {sp.name}"
            disabled={arena.keySpots.length <= 1 || usedByMode}
            title={usedByMode ? "Referenced by an active hold mode" : "Remove key spot"}
            onclick={() => onChange(removeArenaKeySpot(doc, sp.name))}
          >
            ×
          </button>
        </div>
      {/each}
    </div>

    <div class="sub-card">
      <strong>Waypoint Graph ({arena.waypointNodes.length} nodes · {arena.waypointEdges.length} edges)</strong>
      <div class="wp-add-row">
        <input type="text" placeholder="id" bind:value={newWpId} />
        <input type="number" min="0" max={arena.cols - 1} bind:value={newWpX} />
        <input type="number" min="0" max={arena.rows - 1} bind:value={newWpY} />
        <select bind:value={connectFrom}>
          {#each arena.waypointNodes as node, i (i)}
            <option value={node.id}>link {node.id}</option>
          {/each}
        </select>
        <button
          type="button"
          class="mini-btn"
          onclick={() =>
            onChange(
              addArenaWaypointNode(doc, newWpId, newWpX, newWpY, connectFrom),
            )}
        >
          Add Node
        </button>
      </div>
      {#if arena.waypointNodes.length >= 2}
        <div class="wp-add-row">
          <select aria-label="Edge node A" bind:value={edgeNodeA}>
            {#each arena.waypointNodes as node, i (i)}
              <option value={node.id}>{node.id}</option>
            {/each}
          </select>
          <span class="muted">↔</span>
          <select aria-label="Edge node B" bind:value={edgeNodeB}>
            {#each arena.waypointNodes as node, i (i)}
              <option value={node.id}>{node.id}</option>
            {/each}
          </select>
          <button
            type="button"
            class="mini-btn"
            disabled={edgeNodeA === edgeNodeB}
            onclick={() =>
              onChange(toggleArenaWaypointEdge(doc, edgeNodeA, edgeNodeB))}
          >
            Toggle Edge
          </button>
        </div>
      {/if}
      <div class="wp-chip-row">
        {#each arena.waypointNodes as node, i (i)}
          {@const protectedMuster = node.id === "muster_red" || node.id === "muster_blue"}
          <span class="wp-chip">
            {node.id} ({node.x},{node.y})
            {#if !protectedMuster}
              <button
                type="button"
                class="chip-del"
                aria-label="Remove waypoint {node.id}"
                onclick={() => onChange(removeArenaWaypointNode(doc, node.id))}
              >
                ×
              </button>
            {/if}
          </span>
        {/each}
      </div>
    </div>

    <div class="sub-card" data-testid="tank-roster-panel">
      <div class="card-head">
        <strong>Team Spawns ({arena.tanks.length}/{MAX_ARENA_UNITS})</strong>
        <div class="wp-add-row">
          <button
            type="button"
            class="mini-btn"
            disabled={arena.tanks.length >= MAX_ARENA_UNITS}
            onclick={() => onChange(addArenaTankSpawn(doc, "red"))}
          >
            + Red Spawn
          </button>
          <button
            type="button"
            class="mini-btn"
            disabled={arena.tanks.length >= MAX_ARENA_UNITS}
            onclick={() => onChange(addArenaTankSpawn(doc, "blue"))}
          >
            + Blue Spawn
          </button>
          <button
            type="button"
            class="mini-btn"
            title="Replace all spawns by six line tanks a side, on ground that they can stand on"
            disabled={!onMuster}
            onclick={onMuster}
          >
            Auto-Muster Tanks
          </button>
        </div>
      </div>
      <div class="spawn-list">
        {#each arena.tanks as tank, tIdx (tIdx)}
          {@const teamSize = tank.team === "red" ? report.redCount : report.blueCount}
          <div class="coord-row">
            <button
              type="button"
              class="row-lbl spawn-pick"
              class:red-txt={tank.team === "red"}
              class:blue-txt={tank.team === "blue"}
              class:picked={tIdx === selectedSpawn}
              title="Pick {tank.name} for the Tanks tool of the map"
              onclick={() => onSelectSpawn?.(tIdx)}
            >
              {tank.id}
            </button>
            <input
              type="number"
              min="0"
              max={arena.cols - 1}
              aria-label="Spawn {tank.id} X"
              value={tank.x}
              onchange={(e) =>
                onChange(
                  updateArenaTankSpawn(doc, tank.id, {
                    x: Number((e.currentTarget as HTMLInputElement).value) || 0,
                  }),
                )}
            />
            <input
              type="number"
              min="0"
              max={arena.rows - 1}
              aria-label="Spawn {tank.id} Y"
              value={tank.y}
              onchange={(e) =>
                onChange(
                  updateArenaTankSpawn(doc, tank.id, {
                    y: Number((e.currentTarget as HTMLInputElement).value) || 0,
                  }),
                )}
            />
            <input
              type="number"
              min="0"
              max="359"
              step="15"
              aria-label="Spawn {tank.id} heading deg"
              value={Math.round(tank.headingMdeg / 1000)}
              onchange={(e) =>
                onChange(
                  updateArenaTankSpawn(doc, tank.id, {
                    headingMdeg: (Number((e.currentTarget as HTMLInputElement).value) || 0) * 1000,
                  }),
                )}
            />
            <select
              aria-label="Spawn {tank.id} unit"
              value={tank.unit}
              onchange={(e) =>
                onChange(
                  updateArenaTankSpawn(doc, tank.id, {
                    unit: (e.currentTarget as HTMLSelectElement).value,
                  }),
                )}
            >
              {#if !unitOptions.includes(tank.unit)}
                <option value={tank.unit}>{tank.unit.replace("tacsim.unit.", "")}</option>
              {/if}
              {#each unitOptions as u (u)}
                <option value={u}>{u.replace("tacsim.unit.", "")}</option>
              {/each}
            </select>
            {#if onLook}
              <button
                type="button"
                class="mini-btn"
                title="Look from this spawn in the preview"
                onclick={() => onLook(tank.x, tank.y, Math.round(tank.headingMdeg / 1000))}
              >
                Cam
              </button>
            {/if}
            <button
              type="button"
              class="mini-btn danger"
              aria-label="Remove spawn {tank.id}"
              disabled={teamSize <= 1}
              title={teamSize <= 1 ? "Each team requires at least one spawn" : "Remove spawn"}
              onclick={() => onChange(removeArenaTankSpawn(doc, tank.id))}
            >
              ×
            </button>
          </div>
        {/each}
      </div>
    </div>

    <label class="sub-card">
      <strong>Designer Note</strong>
      <textarea
        rows="3"
        value={arenaNoteOf(doc)}
        onchange={(e) => onChange(setArenaNote(doc, (e.currentTarget as HTMLTextAreaElement).value))}
      ></textarea>
    </label>
  </div>
{/if}

<style>
  .arena-panel {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .arena-summary,
  .arena-diag {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
  .pill {
    padding: 3px 7px;
    border-radius: 4px;
    font-size: 11px;
    background: rgba(30, 41, 59, 0.85);
    border: 1px solid rgba(148, 163, 184, 0.28);
    color: #e2e8f0;
  }
  .pill.ok {
    border-color: rgba(52, 211, 153, 0.45);
    color: #a7f3d0;
  }
  .pill.warn {
    border-color: rgba(251, 191, 36, 0.5);
    color: #fde68a;
  }
  .action-btn,
  .mini-btn {
    background: rgba(14, 165, 233, 0.22);
    border: 1px solid rgba(56, 189, 248, 0.5);
    color: #bae6fd;
    border-radius: 4px;
    padding: 3px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .mini-btn.danger {
    background: rgba(239, 68, 68, 0.16);
    border-color: rgba(248, 113, 113, 0.5);
    color: #fca5a5;
  }
  .mini-btn:disabled {
    opacity: 0.4;
    cursor: not-allowed;
  }
  .wp-chip-row {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
  .wp-chip {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    padding: 2px 6px;
    border-radius: 999px;
    background: rgba(30, 41, 59, 0.85);
    border: 1px solid rgba(148, 163, 184, 0.28);
    font-size: 10px;
    color: #cbd5e1;
  }
  .chip-del {
    background: transparent;
    border: none;
    color: #fca5a5;
    cursor: pointer;
    padding: 0 2px;
    font-size: 11px;
    line-height: 1;
  }
  .action-btn {
    margin-left: auto;
  }
  .arena-diag {
    padding: 6px 8px;
    border-radius: 5px;
    background: rgba(127, 29, 29, 0.25);
    border: 1px solid rgba(248, 113, 113, 0.4);
    font-size: 11px;
    color: #fecaca;
  }
  .diag-tag {
    padding: 2px 5px;
    border-radius: 3px;
    background: rgba(15, 23, 42, 0.72);
  }
  .diag-tag.err {
    color: #fca5a5;
  }
  .sub-card {
    padding: 8px;
    border-radius: 6px;
    background: rgba(15, 23, 42, 0.82);
    border: 1px solid rgba(148, 163, 184, 0.22);
    display: flex;
    flex-direction: column;
    gap: 6px;
    font-size: 11px;
  }
  .card-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 6px;
  }
  .obj-row,
  .coord-row,
  .wp-add-row {
    display: flex;
    align-items: center;
    gap: 5px;
    flex-wrap: wrap;
  }
  .row-lbl {
    font-weight: 600;
  }
  .spawn-pick {
    background: transparent;
    border: 1px solid transparent;
    border-radius: 3px;
    padding: 1px 4px;
    font: inherit;
    font-weight: 600;
    cursor: pointer;
  }
  .spawn-pick.picked {
    border-color: #facc15;
  }
  textarea,
  .coord-row input,
  .coord-row select,
  .wp-add-row input,
  .wp-add-row select {
    width: 58px;
    background: rgba(2, 6, 23, 0.88);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #f8fafc;
    border-radius: 3px;
    padding: 2px 4px;
    font-size: 11px;
  }
  .coord-row select {
    width: 112px;
  }
  .coord-row input[type="text"],
  .wp-add-row input[type="text"] {
    width: 100px;
  }
  textarea {
    width: 100%;
  }
  .wp-add-row select {
    width: 100px;
  }
  .spawn-list {
    max-height: 260px;
    overflow-y: auto;
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .red-txt {
    color: #fca5a5;
  }
  .blue-txt {
    color: #93c5fd;
  }
  .ok-txt {
    color: #6ee7b7;
  }
  .warn-txt {
    color: #fde68a;
  }
  .muted {
    color: #94a3b8;
  }
  .preset-select {
    background: rgba(2, 6, 23, 0.9);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #f8fafc;
    border-radius: 4px;
    padding: 3px 6px;
    font-size: 11px;
  }
</style>
