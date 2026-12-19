<script lang="ts">
  // Visual Outer Bodies Orbital Ephemeris Orrery, Epoch Scrubber,
  // Brachistochrone Flip-Burn Transit Planner, and Cluster Ore Editor (PR 30).
  import type { JsonValue } from "../lib/proto";
  import {
    KNOWN_ORE_FAMILIES,
    KNOWN_SPECTRAL_CLASSES,
    analyzeOuterBodiesPack,
    bodyPositionAuAtDay,
    computeFlipBurnTransit,
    updateOuterBodyMetadata,
  } from "../lib/content/outer-bodies-studio";

  let {
    doc,
    activeBodyId,
    onSelectBody,
    onChange,
  }: {
    doc: JsonValue;
    activeBodyId: string;
    onSelectBody?: (id: string) => void;
    onChange: (nextDoc: JsonValue) => void;
  } = $props();

  let dayOffset = $state(0);
  let targetBodyId = $state("");
  let driveAccelMg = $state(500);

  const report = $derived.by(() => analyzeOuterBodiesPack(doc));
  const activeBody = $derived(
    report.bodies.find((b) => b.id === activeBodyId) ?? report.bodies[0] ?? null,
  );
  const destinationBody = $derived.by(() => {
    const explicit = report.bodies.find((b) => b.id === targetBodyId);
    if (explicit && explicit.id !== activeBody?.id) return explicit;
    return (
      report.bodies.find((b) => b.id !== activeBody?.id) ?? activeBody ?? null
    );
  });

  const transit = $derived.by(() => {
    if (!activeBody || !destinationBody || activeBody.id === destinationBody.id) {
      return null;
    }
    return computeFlipBurnTransit(
      activeBody,
      destinationBody,
      dayOffset,
      driveAccelMg,
    );
  });

  // Logarithmic radial mapping so Main Belt (2.5 AU) and Neptune (30 AU) both read clearly.
  function logRadiusPx(au: number): number {
    const clamped = Math.max(0.2, Math.min(35, au));
    return 18 + (Math.log10(clamped + 1) / Math.log10(36)) * 96;
  }

  function bodyColor(kind: string): string {
    if (kind === "planet") return "#38bdf8";
    if (kind === "moon") return "#a78bfa";
    return "#f59e0b";
  }

  function toggleOre(ore: string) {
    if (!activeBody) return;
    const set = new Set(activeBody.oreFamilies);
    if (set.has(ore)) set.delete(ore);
    else set.add(ore);
    onChange(
      updateOuterBodyMetadata(doc, activeBody.id, {
        oreFamilies: [...set],
      }),
    );
  }

  function toggleSpectral(cls: string) {
    if (!activeBody) return;
    const set = new Set(activeBody.spectralClasses);
    if (set.has(cls)) set.delete(cls);
    else set.add(cls);
    onChange(
      updateOuterBodyMetadata(doc, activeBody.id, {
        spectralClasses: [...set],
      }),
    );
  }
</script>

{#if report.bodies.length > 0 && activeBody}
  <div class="ephem-studio">
    <div class="ephem-summary">
      <span class="pill">
        Catalog: <strong>{report.planetCount} planets · {report.moonCount} moons · {report.clusterCount} clusters</strong>
      </span>
      <span class="pill">
        Body: <strong>{activeBody.id} ({activeBody.outerKind})</strong>
      </span>
      <span class="pill">
        Orbit: <strong>{activeBody.heliocentricAu} AU · {activeBody.periodDays.toFixed(1)}d</strong>
      </span>
      <span class="pill">
        Ephemeris: <strong>{activeBody.elementCount} epochs (e={activeBody.maxEccentricity}, i={activeBody.maxInclinationDeg}°)</strong>
      </span>
    </div>

    <div class="ephem-grid">
      <!-- Logarithmic Solar System Orrery SVG -->
      <div class="orrery-card">
        <div class="card-head">
          <strong>Orbital Ephemeris Orrery (Log AU)</strong>
          <span class="muted">Epoch +{dayOffset}d</span>
        </div>
        <svg
          class="orrery-svg"
          viewBox="0 0 260 240"
          role="img"
          aria-label="Outer bodies orbital ephemeris orrery"
        >
          <rect x="0" y="0" width="260" height="240" rx="6" fill="#060b14" />
          <circle cx="130" cy="120" r="5" fill="#fde047" />

          {#each [1, 2.77, 5.2, 9.6, 20, 30] as ringAu (ringAu)}
            <circle
              cx="130"
              cy="120"
              r={logRadiusPx(ringAu)}
              fill="none"
              stroke="rgba(148,163,184,0.16)"
              stroke-dasharray="2 3"
            />
          {/each}

          {#each report.bodies as b (b.id)}
            {@const pos = bodyPositionAuAtDay(b, dayOffset)}
            {@const rPx = logRadiusPx(b.heliocentricAu)}
            {@const rad = (pos.angleDeg * Math.PI) / 180}
            {@const cx = 130 + Math.cos(rad) * rPx}
            {@const cy = 120 + Math.sin(rad) * rPx}
            {@const selected = b.id === activeBody.id}
            <!-- svelte-ignore a11y_click_events_have_key_events -->
            <!-- svelte-ignore a11y_no_static_element_interactions -->
            <g class="body-dot" onclick={() => onSelectBody?.(b.id)}>
              <circle
                {cx}
                {cy}
                r={selected ? 5.5 : 3.6}
                fill={bodyColor(b.outerKind)}
                stroke={selected ? "#fef08a" : "#0f172a"}
                stroke-width={selected ? 1.8 : 0.8}
              >
                <title>{b.id}: {b.heliocentricAu} AU, period {b.periodDays}d</title>
              </circle>
              {#if selected || b.outerKind !== "moon"}
                <text x={cx + 6} y={cy + 3} class="body-lbl" class:sel={selected}>
                  {b.id}
                </text>
              {/if}
            </g>
          {/each}
        </svg>

        <label class="scrubber">
          <span>Epoch Day Offset: <strong>+{dayOffset} days</strong></span>
          <input type="range" min="0" max="3650" step="15" bind:value={dayOffset} />
        </label>
      </div>

      <!-- Right Column: Brachistochrone Transit Planner & Cluster Ore Metadata -->
      <div class="side-col">
        <div class="sub-card">
          <strong>Flip-Burn Transit Planner</strong>
          <div class="planner-controls">
            <label>
              <span>Destination</span>
              <select bind:value={targetBodyId}>
                {#each report.bodies as b (b.id)}
                  {#if b.id !== activeBody.id}
                    <option value={b.id}>{b.id} ({b.heliocentricAu} AU)</option>
                  {/if}
                {/each}
              </select>
            </label>
            <label>
              <span>Drive Accel</span>
              <select bind:value={driveAccelMg}>
                <option value={100}>100 mg (Dray Freighter)</option>
                <option value={500}>500 mg (Dray-P Fast)</option>
                <option value={3000}>3000 mg (Corvette Picket)</option>
              </select>
            </label>
          </div>
          {#if transit}
            <div class="transit-stats">
              <span>Range: <strong>{transit.distanceAu} AU ({transit.distanceMkm} Mkm)</strong></span>
              <span>Transit: <strong>{transit.durationDays} days</strong></span>
              <span>Peak Speed: <strong>{transit.peakVelocityKms} km/s</strong></span>
              <span>Delta-V: <strong>{transit.totalDeltaVKms} km/s</strong></span>
              {#if transit.synodicPeriodDays !== null}
                <span>Synodic Window: <strong>every {transit.synodicPeriodDays}d</strong></span>
              {/if}
            </div>
          {/if}
        </div>

        <div class="sub-card">
          <strong>Physical &amp; Mining Profile — {activeBody.id}</strong>
          <div class="phys-strip">
            <span>Radius: <strong>{activeBody.radiusKm.toLocaleString()} km</strong></span>
            <span>Gravity: <strong>{activeBody.surfaceMg} mg</strong></span>
            {#if activeBody.parent}
              <span>Parent: <strong>{activeBody.parent}</strong></span>
            {/if}
            <span class="muted">
              {activeBody.isStaticElement ? "Single-epoch elements" : "Multi-epoch Horizons table (read-only)"}
            </span>
          </div>

          {#if activeBody.outerKind === "asteroid_cluster"}
            <div class="meta-editor">
              <label class="zone-field">
                <span>Mining Zone</span>
                <select
                  value={activeBody.zone ?? "frontier"}
                  onchange={(e) =>
                    onChange(
                      updateOuterBodyMetadata(doc, activeBody.id, {
                        zone: (e.currentTarget as HTMLSelectElement).value,
                      }),
                    )}
                >
                  <option value="core">core</option>
                  <option value="frontier">frontier</option>
                </select>
              </label>

              <div class="chip-group">
                <span class="muted">Ore Families:</span>
                {#each KNOWN_ORE_FAMILIES as ore (ore)}
                  <button
                    type="button"
                    class="toggle-chip"
                    class:on={activeBody.oreFamilies.includes(ore)}
                    onclick={() => toggleOre(ore)}
                  >
                    {ore}
                  </button>
                {/each}
              </div>

              <div class="chip-group">
                <span class="muted">Spectral Classes:</span>
                {#each KNOWN_SPECTRAL_CLASSES as cls (cls)}
                  <button
                    type="button"
                    class="toggle-chip"
                    class:on={activeBody.spectralClasses.includes(cls)}
                    onclick={() => toggleSpectral(cls)}
                  >
                    {cls}
                  </button>
                {/each}
              </div>
            </div>
          {/if}
        </div>
      </div>
    </div>
  </div>
{/if}

<style>
  .ephem-studio {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .ephem-summary,
  .planner-controls,
  .transit-stats,
  .phys-strip,
  .chip-group {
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
    border: 1px solid rgba(148, 163, 184, 0.25);
    color: #e2e8f0;
  }
  .ephem-grid {
    display: grid;
    grid-template-columns: 268px 1fr;
    gap: 8px;
  }
  .orrery-card,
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
  }
  .orrery-svg {
    width: 100%;
    height: auto;
    display: block;
  }
  .body-dot {
    cursor: pointer;
  }
  .body-lbl {
    font-size: 7.5px;
    fill: #94a3b8;
  }
  .body-lbl.sel {
    fill: #fef08a;
    font-weight: 700;
  }
  .scrubber {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .side-col,
  .meta-editor {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .planner-controls label,
  .zone-field {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  select {
    background: rgba(2, 6, 23, 0.9);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #f8fafc;
    border-radius: 4px;
    padding: 3px 6px;
    font-size: 11px;
  }
  .toggle-chip {
    background: rgba(30, 41, 59, 0.8);
    border: 1px solid rgba(148, 163, 184, 0.3);
    color: #cbd5e1;
    border-radius: 4px;
    padding: 2px 7px;
    font-size: 11px;
    cursor: pointer;
  }
  .toggle-chip.on {
    background: rgba(245, 158, 11, 0.25);
    border-color: #f59e0b;
    color: #fde68a;
  }
  .muted {
    color: #94a3b8;
  }
</style>
