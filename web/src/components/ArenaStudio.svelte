<script lang="ts">
  // Visual Tactical Arena Battlefield Map, Waypoint Road Graph Editor,
  // Team Spawn Mirror, and Hold-Objective Fairness Analyzer (Content Studio PR 29).
  import type { JsonValue } from "../lib/proto";
  import {
    MAX_HOLD_RADIUS_CELLS,
    addArenaWaypointNode,
    analyzeArenaPack,
    holdSquareOverlapsEntryZone,
    mirrorRedToBlueSpawns,
    moveArenaKeySpot,
    updateArenaHoldMode,
    updateArenaTankSpawn,
  } from "../lib/content/arena-studio";
  import {
    auditArenaRoutes,
    healArenaGraphAndSpawns,
  } from "../lib/content/arena-route-audit";

  let {
    doc,
    onChange,
  }: {
    doc: JsonValue;
    onChange: (nextDoc: JsonValue) => void;
  } = $props();

  let newWpId = $state("spur_new");
  let newWpX = $state(128);
  let newWpY = $state(140);
  let connectFrom = $state("xroads");

  const report = $derived.by(() => analyzeArenaPack(doc));
  const routeAudit = $derived.by(() => auditArenaRoutes(doc));

  function polylinePoints(nodeIds: string[]): string {
    if (!report) return "";
    const map = new Map(report.arena.waypointNodes.map((n) => [n.id, n]));
    const rows = report.arena.rows;
    return nodeIds
      .map((id) => map.get(id))
      .filter((n): n is NonNullable<typeof n> => n !== undefined)
      .map((n) => `${n.x},${rows - 1 - n.y}`)
      .join(" ");
  }

  function headingArrow(x: number, y: number, mdeg: number): { x2: number; y2: number } {
    const rad = ((mdeg / 1000 - 90) * Math.PI) / 180;
    return {
      x2: x + Math.cos(rad) * 10,
      y2: y + Math.sin(rad) * 10,
    };
  }
</script>

{#if report}
  {@const arena = report.arena}
  <div class="arena-studio">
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
      <button
        type="button"
        class="action-btn"
        onclick={() => onChange(mirrorRedToBlueSpawns(doc))}
      >
        Mirror Red to Blue Spawns
      </button>
      {#if routeAudit && (routeAudit.danglingEdgeCount > 0 || routeAudit.componentCount > 1 || routeAudit.outOfZoneSpawnCount > 0 || routeAudit.duplicateSpawnCellCount > 0 || routeAudit.invalidModeCount > 0 || routeAudit.errorCount > 0)}
        <button
          type="button"
          class="action-btn"
          onclick={() => {
            const { doc: healed, fixedCount } = healArenaGraphAndSpawns(doc);
            if (fixedCount > 0) onChange(healed);
          }}
        >
          Heal Waypoint Graph &amp; Spawns
        </button>
      {/if}
    </div>

    {#if routeAudit}
      <div class="arena-diag" data-testid="arena-route-audit">
        <strong>
          Road-Network Arrival Timing ({routeAudit.routeHealthScore}%):
        </strong>
        {#each routeAudit.objectives as obj (obj.spotName)}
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

    <div class="arena-grid">
      <!-- 256x256 SVG Tactical Battlefield Map -->
      <div class="map-card">
        <div class="card-head">
          <strong>Tactical Arena Map — {arena.label}</strong>
          <span class="muted">{arena.region}</span>
        </div>
        <svg
          class="arena-svg"
          viewBox={`0 0 ${arena.cols} ${arena.rows}`}
          role="img"
          aria-label="Tactical battlefield map for {arena.label}"
        >
          <rect
            x="0"
            y="0"
            width={arena.cols}
            height={arena.rows}
            fill="#0b1220"
            stroke="#334155"
            stroke-width="1.5"
          />

          <!-- Entry deployment zones -->
          {#each arena.entryZones as ez, idx (idx)}
            <rect
              x={ez.x0}
              y={arena.rows - 1 - ez.y1}
              width={Math.max(1, ez.x1 - ez.x0 + 1)}
              height={Math.max(1, ez.y1 - ez.y0 + 1)}
              fill={ez.team === "red" ? "rgba(239,68,68,0.18)" : "rgba(59,130,246,0.18)"}
              stroke={ez.team === "red" ? "#ef4444" : "#3b82f6"}
              stroke-width="1"
            />
          {/each}

          <!-- Waypoint road edges -->
          {#each arena.waypointEdges as [aId, bId], idx (idx)}
            {@const na = arena.waypointNodes.find((n) => n.id === aId)}
            {@const nb = arena.waypointNodes.find((n) => n.id === bId)}
            {#if na && nb}
              <line
                x1={na.x}
                y1={arena.rows - 1 - na.y}
                x2={nb.x}
                y2={arena.rows - 1 - nb.y}
                stroke="#94a3b8"
                stroke-width="1.6"
                stroke-dasharray="3 2"
              />
            {/if}
          {/each}

          <!-- Dijkstra shortest-path routes from Red & Blue musters to primary objective -->
          {#if routeAudit && routeAudit.objectives[0]}
            {@const prim = routeAudit.objectives[0]}
            {#if prim.redPathNodeIds.length >= 2}
              <polyline
                points={polylinePoints(prim.redPathNodeIds)}
                fill="none"
                stroke="#f87171"
                stroke-width="2.6"
                opacity="0.88"
              />
            {/if}
            {#if prim.bluePathNodeIds.length >= 2}
              <polyline
                points={polylinePoints(prim.bluePathNodeIds)}
                fill="none"
                stroke="#60a5fa"
                stroke-width="2.6"
                opacity="0.88"
              />
            {/if}
          {/if}

          <!-- Waypoint nodes -->
          {#each arena.waypointNodes as node (node.id)}
            <circle
              cx={node.x}
              cy={arena.rows - 1 - node.y}
              r="2.4"
              fill="#cbd5e1"
            >
              <title>Waypoint {node.id} ({node.x}, {node.y})</title>
            </circle>
          {/each}

          <!-- Hold mode Chebyshev capture squares ([x-r..x+r] x [y-r..y+r]) -->
          {#each arena.modes as mode, idx (idx)}
            {@const sp = arena.keySpots.find((s) => s.name === mode.spot)}
            {#if sp}
              {@const r = Math.max(1, mode.radiusCells)}
              {@const x0 = Math.max(0, sp.x - r)}
              {@const x1 = Math.min(arena.cols - 1, sp.x + r)}
              {@const y0 = Math.max(0, sp.y - r)}
              {@const y1 = Math.min(arena.rows - 1, sp.y + r)}
              {@const overlaps = holdSquareOverlapsEntryZone(sp.x, sp.y, mode.radiusCells, arena.cols, arena.rows, arena.entryZones) !== null}
              <rect
                x={x0}
                y={arena.rows - 1 - y1}
                width={Math.max(1, x1 - x0 + 1)}
                height={Math.max(1, y1 - y0 + 1)}
                fill={overlaps ? "rgba(239,68,68,0.22)" : "rgba(250,204,21,0.16)"}
                stroke={overlaps ? "#f87171" : "#facc15"}
                stroke-width="1.4"
              >
                <title>Hold zone ({mode.spot}): r={mode.radiusCells} cells, {Math.round(mode.holdMs / 1000)}s{overlaps ? " — overlaps entry zone!" : ""}</title>
              </rect>
            {/if}
          {/each}

          <!-- Strategic Key Spots -->
          {#each arena.keySpots as sp (sp.name)}
            <g transform={`translate(${sp.x}, ${arena.rows - 1 - sp.y})`}>
              <circle r="3.8" fill="#facc15" stroke="#0f172a" stroke-width="0.9" />
              <text x="5" y="3" class="spot-lbl">{sp.name}</text>
            </g>
          {/each}

          <!-- Team tank spawns + heading vectors -->
          {#each arena.tanks as tank (tank.id)}
            {@const cy = arena.rows - 1 - tank.y}
            {@const vec = headingArrow(tank.x, cy, tank.headingMdeg)}
            <g>
              <line
                x1={tank.x}
                y1={cy}
                x2={vec.x2}
                y2={vec.y2}
                stroke={tank.team === "red" ? "#fca5a5" : "#93c5fd"}
                stroke-width="1.2"
              />
              <circle
                cx={tank.x}
                cy={cy}
                r="3.2"
                fill={tank.team === "red" ? "#ef4444" : "#3b82f6"}
                stroke="#f8fafc"
                stroke-width="0.7"
              >
                <title>{tank.name} ({tank.unit}) @ ({tank.x}, {tank.y})</title>
              </circle>
            </g>
          {/each}
        </svg>
      </div>

      <!-- Right Controls: Objective Fairness, Key Spots, Waypoint Adder & Spawns -->
      <div class="side-col">
        {#if report.objectiveFairness.length > 0}
          <div class="sub-card">
            <strong>Objective Distance Symmetry</strong>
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
                    {#each arena.keySpots as sp (sp.name)}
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
                    min="10"
                    max="3600"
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
                </div>
              {/if}
            {/each}
          </div>
        {/if}

        <div class="sub-card">
          <strong>Key Spots ({arena.keySpots.length})</strong>
          {#each arena.keySpots as sp (sp.name)}
            <div class="coord-row">
              <span class="row-lbl">{sp.name}</span>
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
            </div>
          {/each}
        </div>

        <div class="sub-card">
          <strong>Add Connected Waypoint</strong>
          <div class="wp-add-row">
            <input type="text" placeholder="id" bind:value={newWpId} />
            <input type="number" min="0" max={arena.cols - 1} bind:value={newWpX} />
            <input type="number" min="0" max={arena.rows - 1} bind:value={newWpY} />
            <select bind:value={connectFrom}>
              {#each arena.waypointNodes as node (node.id)}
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
        </div>

        <div class="sub-card">
          <strong>Team Spawns ({arena.tanks.length})</strong>
          <div class="spawn-list">
            {#each arena.tanks as tank (tank.id)}
              <div class="coord-row">
                <span class="row-lbl" class:red-txt={tank.team === "red"} class:blue-txt={tank.team === "blue"}>
                  {tank.id}
                </span>
                <input
                  type="number"
                  min="0"
                  max={arena.cols - 1}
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
                  value={tank.y}
                  onchange={(e) =>
                    onChange(
                      updateArenaTankSpawn(doc, tank.id, {
                        y: Number((e.currentTarget as HTMLInputElement).value) || 0,
                      }),
                    )}
                />
                <span class="muted unit-tag">{tank.unit.replace("tacsim.unit.", "")}</span>
              </div>
            {/each}
          </div>
        </div>
      </div>
    </div>
  </div>
{/if}

<style>
  .arena-studio {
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
  .arena-grid {
    display: grid;
    grid-template-columns: minmax(250px, 320px) 1fr;
    gap: 8px;
  }
  .map-card,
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
  .arena-svg {
    width: 100%;
    height: auto;
    display: block;
    border-radius: 4px;
  }
  .spot-lbl {
    font-size: 8.5px;
    fill: #fef08a;
    font-weight: 600;
  }
  .side-col {
    display: flex;
    flex-direction: column;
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
    min-width: 96px;
    font-weight: 600;
  }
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
  .wp-add-row input[type="text"] {
    width: 80px;
  }
  .wp-add-row select {
    width: 100px;
  }
  .spawn-list {
    max-height: 150px;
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
  .unit-tag {
    font-size: 10px;
  }
  .muted {
    color: #94a3b8;
  }
</style>
