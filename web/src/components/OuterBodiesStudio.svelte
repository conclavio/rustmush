<script lang="ts">
  // Visual Outer Bodies Orbital Ephemeris Orrery, Parent-Relative Moon/Ring Layout,
  // Brachistochrone Flip-Burn & Tsiolkovsky Transit Planner, Optimal Launch Window,
  // the server's orbit rules with a heal for what they refuse, and Cluster Ore Editor.
  import type { JsonValue } from "../lib/proto";
  import HealPreview from "./HealPreview.svelte";
  import {
    KNOWN_ORE_FAMILIES,
    KNOWN_OUTER_KINDS,
    KNOWN_SPECTRAL_CLASSES,
    OUTER_BODY_PRESETS,
    PARENTS_OUTSIDE_THE_PACK,
    addOuterBody,
    analyzeOuterBodiesPack,
    analyzeOuterBodiesReadiness,
    auditOuterBodiesPack,
    bodyPositionAuAtDay,
    computeFlipBurnTransit,
    computeOuterTransferMatrix,
    duplicateOuterBody,
    findOptimalTransitWindow,
    healOuterBodiesPack,
    indexBodiesById,
    planFrontierMiningCircuit,
    removeOuterBody,
    resolveParentOrbitSpec,
    stampOuterBodyPreset,
    updateOuterBodyMetadata,
    type EphemerisBodySummary,
    type OuterBodyPresetId,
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
  let driveAccelMg = $state(1000);
  let newBodyId = $state("");
  let newBodyKind = $state<"asteroid_cluster" | "moon" | "planet">("asteroid_cluster");
  let selectedPresetId = $state<OuterBodyPresetId>("main_belt_metallic");
  let removeError = $state("");

  const report = $derived.by(() => analyzeOuterBodiesPack(doc));
  const audit = $derived.by(() => auditOuterBodiesPack(doc));
  const readiness = $derived.by(() => analyzeOuterBodiesReadiness(doc));
  const bodiesById = $derived.by(() => indexBodiesById(report.bodies));

  const activeBody = $derived(
    report.bodies.find((b) => b.id === activeBodyId) ?? report.bodies[0] ?? null,
  );
  const parentOptions = $derived.by(() => {
    const names = new Set<string>(PARENTS_OUTSIDE_THE_PACK);
    for (const b of report.bodies) {
      if (!b.parent && b.id !== activeBody?.id) names.add(b.id);
    }
    return [...names].sort();
  });
  const activeBodyHasDependents = $derived(
    activeBody ? report.bodies.some((b) => b.id !== activeBody.id && b.parent === activeBody.id) : false,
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
      bodiesById,
    );
  });

  const optimalWindow = $derived.by(() => {
    if (!activeBody || !destinationBody || activeBody.id === destinationBody.id) {
      return null;
    }
    return findOptimalTransitWindow(
      activeBody,
      destinationBody,
      dayOffset,
      0,
      driveAccelMg,
      bodiesById,
    );
  });

  const transferMatrix = $derived.by(() => {
    if (!activeBody || report.bodies.length < 2) return null;
    return computeOuterTransferMatrix(doc, activeBody.id, dayOffset, driveAccelMg);
  });

  const miningCircuit = $derived.by(() => {
    if (!activeBody || report.bodies.length < 2) return null;
    const plan = planFrontierMiningCircuit(doc, activeBody.id, dayOffset, driveAccelMg, 3);
    return plan.legs.length > 0 ? plan : null;
  });

  // Logarithmic radial mapping so Main Belt (2.5 AU) and Neptune (30 AU) both read clearly.
  function logRadiusPx(au: number): number {
    const clamped = Math.max(0.2, Math.min(35, au));
    return 18 + (Math.log10(clamped + 1) / Math.log10(36)) * 96;
  }

  function bodySvgCoords(b: EphemerisBodySummary): { cx: number; cy: number } {
    const pos = bodyPositionAuAtDay(b, dayOffset, bodiesById);
    if (b.parent && pos.parentAngleDeg !== null && pos.localAngleDeg !== null) {
      const pSpec = resolveParentOrbitSpec(b.parent, bodiesById);
      const pAu = pSpec ? pSpec.au : Math.max(0.2, b.heliocentricAu - b.orbitAu);
      const pRad = (pos.parentAngleDeg * Math.PI) / 180;
      const pR = logRadiusPx(pAu);
      const px = 130 + Math.cos(pRad) * pR;
      const py = 120 + Math.sin(pRad) * pR;
      const localPx = Math.max(7, Math.min(18, 7 + (b.orbitAu / 0.015) * 11));
      const mRad = (pos.localAngleDeg * Math.PI) / 180;
      return {
        cx: px + Math.cos(mRad) * localPx,
        cy: py + Math.sin(mRad) * localPx,
      };
    }
    const rPx = logRadiusPx(b.heliocentricAu);
    const rad = (pos.angleDeg * Math.PI) / 180;
    return {
      cx: 130 + Math.cos(rad) * rPx,
      cy: 120 + Math.sin(rad) * rPx,
    };
  }

  // External parent anchors (e.g. Jupiter, Saturn) that host moons or ring clusters in this pack.
  const externalParentAnchors = $derived.by(() => {
    const seen = new Set<string>();
    const anchors: Array<{ id: string; cx: number; cy: number }> = [];
    for (const b of report.bodies) {
      if (!b.parent || seen.has(b.parent) || bodiesById[b.parent]) continue;
      const pSpec = resolveParentOrbitSpec(b.parent, bodiesById);
      if (!pSpec) continue;
      seen.add(b.parent);
      const motion = pSpec.periodDays > 0 ? 360 / pSpec.periodDays : 0;
      const angleDeg = (((pSpec.phaseDegAtEpoch + motion * dayOffset) % 360) + 360) % 360;
      const rad = (angleDeg * Math.PI) / 180;
      const rPx = logRadiusPx(pSpec.au);
      anchors.push({
        id: b.parent,
        cx: 130 + Math.cos(rad) * rPx,
        cy: 120 + Math.sin(rad) * rPx,
      });
    }
    return anchors;
  });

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

  let showHeal = $state(false);
  const healed = $derived(showHeal ? healOuterBodiesPack(doc).doc : null);

  function handleAddBody() {
    removeError = "";
    const res = addOuterBody(doc, {
      id: newBodyId.trim() || undefined,
      outerKind: newBodyKind,
    });
    if (!res.bodyId) return;
    newBodyId = "";
    onChange(res.doc);
    onSelectBody?.(res.bodyId);
  }

  function handleStampPreset() {
    removeError = "";
    const res = stampOuterBodyPreset(doc, selectedPresetId);
    if (!res.bodyId) return;
    onChange(res.doc);
    onSelectBody?.(res.bodyId);
  }

  function handleDuplicateBody() {
    if (!activeBody) return;
    removeError = "";
    const res = duplicateOuterBody(doc, activeBody.id);
    if (!res.bodyId) return;
    onChange(res.doc);
    onSelectBody?.(res.bodyId);
  }

  function handleRemoveBody() {
    if (!activeBody) return;
    const res = removeOuterBody(doc, activeBody.id);
    if (!res.removed) {
      removeError = res.error ?? "Cannot remove outer body.";
      return;
    }
    removeError = "";
    const nextFocus = report.bodies.find((b) => b.id !== activeBody.id);
    onChange(res.doc);
    if (nextFocus) onSelectBody?.(nextFocus.id);
  }
</script>

{#if report.bodies.length > 0 && activeBody}
  {@const activeCoords = bodySvgCoords(activeBody)}
  {@const destCoords = destinationBody && destinationBody.id !== activeBody.id ? bodySvgCoords(destinationBody) : null}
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
      <span
        class="pill"
        class:health-warn={audit.warningCount > 0 && audit.errorCount === 0}
        class:health-err={audit.errorCount > 0}
      >
        Audit: <strong>{audit.errorCount} err / {audit.warningCount} warn</strong>
      </span>
    </div>

    <div
      class="ephem-summary"
      data-testid="outer-bodies-readiness-bar"
      aria-label="Advice on this pack; only the server says that it is ready"
    >
      <span
        class="pill"
        class:health-warn={!readiness.readyForRelease && readiness.totalErrorCount === 0}
        class:health-err={readiness.totalErrorCount > 0}
      >
        Advice score: <strong>{readiness.readinessScore}%</strong>
      </span>
      <span class="pill">
        Belt Coverage: <strong>{readiness.coveredOreFamilies.length}/4 ores · {readiness.coveredSpectralClasses.length}/3 spectrals · {readiness.coreClusterCount} core / {readiness.frontierClusterCount} frontier</strong>
      </span>
      {#if readiness.totalTransferDestinations > 0}
        <span class="pill">
          Economy Cruise: <strong>{readiness.reachableEconomyCount}/{readiness.totalTransferDestinations} on 80t Dray · Circuit {readiness.miningCircuitFeasibility} ({readiness.miningCircuitScore}%)</strong>
        </span>
      {/if}
      {#if readiness.autoFixableCount > 0}
        <button
          type="button"
          class="repair-btn"
          data-testid="outer-bodies-heal-btn"
          onclick={() => (showHeal = true)}
        >
          Heal Outer Bodies Pack ({readiness.autoFixableCount})
        </button>
      {/if}
      {#if healed}
        <HealPreview
          files={[{ id: "outer_bodies", before: doc, after: healed }]}
          onAccept={() => {
            const next = healed;
            showHeal = false;
            onChange(next);
          }}
          onCancel={() => (showHeal = false)}
        />
      {/if}
    </div>

    <div class="author-bar" aria-label="Outer body authoring controls">
      <input
        type="text"
        class="body-in"
        placeholder="New body id (e.g. vesta_ring)"
        aria-label="New outer body id"
        bind:value={newBodyId}
      />
      <select aria-label="New outer body kind" bind:value={newBodyKind}>
        <option value="asteroid_cluster">asteroid_cluster</option>
        <option value="moon">moon</option>
        <option value="planet">planet</option>
      </select>
      <button type="button" class="jump-btn" onclick={handleAddBody}>+ Add Body</button>
      <select aria-label="Outer body preset" bind:value={selectedPresetId}>
        {#each OUTER_BODY_PRESETS as p (p.id)}
          <option value={p.id}>{p.label}</option>
        {/each}
      </select>
      <button type="button" class="jump-btn" onclick={handleStampPreset}>Stamp Preset Body</button>
      <button type="button" class="jump-btn" onclick={handleDuplicateBody}>Duplicate Body</button>
      <button
        type="button"
        class="danger-btn"
        disabled={report.bodies.length <= 1 || activeBodyHasDependents}
        title={report.bodies.length <= 1
          ? "At least one outer body must remain"
          : activeBodyHasDependents
            ? "Another body orbits this parent"
            : `Remove ${activeBody.id}`}
        onclick={handleRemoveBody}
      >
        Remove Body
      </button>
      {#if removeError}
        <span class="tank-warn">{removeError}</span>
      {/if}
    </div>

    {#if audit.findings[0]}
      {@const topFinding = audit.findings[0]}
      <div class="audit-strip">
        <strong>[{topFinding.code}]</strong> {topFinding.message}
        {#if audit.findings.length > 1}
          <span class="muted">(+{audit.findings.length - 1} more)</span>
        {/if}
      </div>
    {/if}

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

          {#each externalParentAnchors as anchor (anchor.id)}
            <circle
              cx={anchor.cx}
              cy={anchor.cy}
              r="14"
              fill="none"
              stroke="rgba(167,139,250,0.22)"
              stroke-dasharray="2 2"
            />
            <circle
              cx={anchor.cx}
              cy={anchor.cy}
              r="3.2"
              fill="rgba(148,163,184,0.55)"
            >
              <title>{anchor.id} (parent anchor)</title>
            </circle>
          {/each}

          {#if destCoords}
            <line
              x1={activeCoords.cx}
              y1={activeCoords.cy}
              x2={destCoords.cx}
              y2={destCoords.cy}
              stroke="rgba(56,189,248,0.65)"
              stroke-width="1.2"
              stroke-dasharray="3 2"
            />
          {/if}

          {#each report.bodies as b (b.id)}
            {@const coords = bodySvgCoords(b)}
            {@const selected = b.id === activeBody.id}
            <!-- svelte-ignore a11y_click_events_have_key_events -->
            <!-- svelte-ignore a11y_no_static_element_interactions -->
            <g class="body-dot" onclick={() => onSelectBody?.(b.id)}>
              <circle
                cx={coords.cx}
                cy={coords.cy}
                r={selected ? 5.5 : 3.6}
                fill={bodyColor(b.outerKind)}
                stroke={selected ? "#fef08a" : "#0f172a"}
                stroke-width={selected ? 1.8 : 0.8}
              >
                <title>{b.id}: {b.heliocentricAu} AU, period {b.periodDays}d{b.parent ? ` (parent ${b.parent})` : ""}</title>
              </circle>
              {#if selected || b.outerKind !== "moon"}
                <text x={coords.cx + 6} y={coords.cy + 3} class="body-lbl" class:sel={selected}>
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
                <option value={100}>100 mg (10% Throttle Cruise)</option>
                <option value={500}>500 mg (50% Throttle)</option>
                <option value={1000}>1000 mg (Dray / Dray-P Full Burn)</option>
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
              <span class:tank-warn={transit.exceedsDrayTankage}>
                Propellant: <strong>{transit.propellantMassFractionPct}% · {transit.drayPropellantNeedT}t Dray{transit.exceedsDrayTankage ? " (>80t tank)" : ""}</strong>
              </span>
              {#if transit.synodicPeriodDays !== null}
                <span>Synodic Window: <strong>every {transit.synodicPeriodDays}d</strong></span>
              {/if}
            </div>
            {#if optimalWindow}
              <div class="window-row">
                <span>
                  Best Window ({optimalWindow.searchedHorizonDays}d scan):
                  <strong>Day +{optimalWindow.bestDayOffset}d · {optimalWindow.minDistanceAu} AU ({optimalWindow.minDurationDays}d{optimalWindow.savingsDays > 0 ? `, saves ${optimalWindow.savingsDays}d` : ""})</strong>
                </span>
                {#if optimalWindow.savingsDays > 0}
                  <button
                    type="button"
                    class="jump-btn"
                    onclick={() => (dayOffset = Math.round(optimalWindow.bestDayOffset))}
                  >
                    Jump to Window
                  </button>
                {/if}
              </div>
            {/if}
          {/if}
          {#if transferMatrix && transferMatrix.rows.length > 0}
            <div class="window-row" data-testid="outer-transfer-matrix">
              <span>
                Reachable on 80t Dray tank: <strong>{transferMatrix.withinDrayTankCount}/{transferMatrix.totalDestinations}</strong>
                (nearest: {transferMatrix.nearestBodyId} · {transferMatrix.nearestDurationDays}d)
              </span>
              <div class="pill-row">
                {#each transferMatrix.rows.slice(0, 6) as row (row.toId)}
                  <button
                    type="button"
                    class="jump-btn"
                    class:tank-warn={row.exceedsDrayTankage}
                    onclick={() => (targetBodyId = row.toId)}
                  >
                    {row.toId}: {row.durationDays}d ({row.drayPropellantNeedT}t)
                  </button>
                {/each}
              </div>
            </div>
          {/if}
          {#if miningCircuit}
            <div class="window-row" data-testid="outer-mining-circuit">
              <span>
                Mining Circuit ({miningCircuit.feasibilityVerdict} · Score {miningCircuit.expeditionScore}%):
                <strong>{miningCircuit.waypoints.join(" -> ")}</strong>
                · {miningCircuit.totalMissionDays}d · {miningCircuit.totalPropellantT}t Dray
                {#if miningCircuit.refuelStopCount > 0}
                  · {miningCircuit.refuelStopCount} refuel stop(s)
                {/if}
              </span>
              {#if miningCircuit.oresSampled.length > 0}
                <span class="muted">Ores: {miningCircuit.oresSampled.join(", ")}</span>
              {/if}
            </div>
          {/if}
        </div>

        <div class="sub-card">
          <div class="card-head">
            <strong>Physical &amp; Mining Profile — {activeBody.id}</strong>
            <span class="muted">
              {activeBody.elementCount > 1
                ? "Multi-epoch Horizons table: orbit, period and phase follow it"
                : "Single-epoch elements: a new orbit, period or phase makes one circular orbit"}
            </span>
          </div>
          <div class="phys-grid">
            <label class="zone-field">
              <span>Kind</span>
              <select
                aria-label="Body outer kind"
                value={activeBody.outerKind}
                onchange={(e) =>
                  onChange(
                    updateOuterBodyMetadata(doc, activeBody.id, {
                      outerKind: (e.currentTarget as HTMLSelectElement).value,
                    }),
                  )}
              >
                {#each KNOWN_OUTER_KINDS as k (k)}
                  <option value={k}>{k}</option>
                {/each}
              </select>
            </label>
            <label class="zone-field">
              <span>Parent Body</span>
              <select
                aria-label="Body parent"
                value={activeBody.parent ?? ""}
                onchange={(e) =>
                  onChange(
                    updateOuterBodyMetadata(doc, activeBody.id, {
                      parent: (e.currentTarget as HTMLSelectElement).value,
                    }),
                  )}
              >
                <option value="">Sun (Heliocentric)</option>
                {#each parentOptions as p (p)}
                  <option value={p}>{p}</option>
                {/each}
              </select>
            </label>
            <label class="zone-field">
              <span>Orbit (AU)</span>
              <input
                type="number"
                class="body-in"
                step="0.01"
                min="0.0001"
                aria-label="Orbit AU"
                disabled={activeBody.elementCount > 1}
                value={activeBody.orbitAu}
                onchange={(e) =>
                  onChange(
                    updateOuterBodyMetadata(doc, activeBody.id, {
                      orbitAu: Number((e.currentTarget as HTMLInputElement).value),
                    }),
                  )}
              />
            </label>
            <label class="zone-field">
              <span>Period (days)</span>
              <div class="period-row">
                <input
                  type="number"
                  class="body-in"
                  step="1"
                  min="0.1"
                  aria-label="Period days"
                  disabled={activeBody.elementCount > 1}
                  value={activeBody.periodDays}
                  onchange={(e) =>
                    onChange(
                      updateOuterBodyMetadata(doc, activeBody.id, {
                        periodDays: Number((e.currentTarget as HTMLInputElement).value),
                      }),
                    )}
                />
                {#if !activeBody.parent && activeBody.elementCount <= 1}
                  <button
                    type="button"
                    class="jump-btn"
                    title="Recompute heliocentric Keplerian period from Orbit AU"
                    onclick={() =>
                      onChange(
                        updateOuterBodyMetadata(doc, activeBody.id, {
                          recalcKeplerPeriod: true,
                        }),
                      )}
                  >
                    Kepler
                  </button>
                {/if}
              </div>
            </label>
            <label class="zone-field">
              <span>Phase (°)</span>
              <input
                type="number"
                class="body-in"
                step="5"
                aria-label="Epoch phase deg"
                disabled={activeBody.elementCount > 1}
                value={activeBody.phaseDegAtEpoch}
                onchange={(e) =>
                  onChange(
                    updateOuterBodyMetadata(doc, activeBody.id, {
                      phaseDegAtEpoch: Number((e.currentTarget as HTMLInputElement).value),
                    }),
                  )}
              />
            </label>
            <label class="zone-field">
              <span>Radius (km)</span>
              <input
                type="number"
                class="body-in"
                min="1"
                max="100000"
                step="50"
                aria-label="Radius km"
                value={activeBody.radiusKm}
                onchange={(e) =>
                  onChange(
                    updateOuterBodyMetadata(doc, activeBody.id, {
                      radiusKm: Number((e.currentTarget as HTMLInputElement).value),
                    }),
                  )}
              />
            </label>
            <label class="zone-field">
              <span>Gravity (mg)</span>
              <input
                type="number"
                class="body-in"
                min="1"
                max="10000"
                step="10"
                aria-label="Surface gravity mg"
                value={activeBody.surfaceMg}
                onchange={(e) =>
                  onChange(
                    updateOuterBodyMetadata(doc, activeBody.id, {
                      surfaceMg: Number((e.currentTarget as HTMLInputElement).value),
                    }),
                  )}
              />
            </label>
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
  .author-bar,
  .planner-controls,
  .transit-stats,
  .chip-group,
  .window-row,
  .period-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
  .phys-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(110px, 1fr));
    gap: 6px;
  }
  .body-in {
    background: rgba(2, 6, 23, 0.9);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #f8fafc;
    border-radius: 4px;
    padding: 3px 6px;
    font-size: 11px;
    min-width: 0;
  }
  .danger-btn {
    padding: 2px 8px;
    border-radius: 4px;
    font-size: 11px;
    background: rgba(248, 81, 73, 0.16);
    border: 1px solid rgba(248, 81, 73, 0.5);
    color: #fca5a5;
    cursor: pointer;
  }
  .danger-btn:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }
  .pill {
    padding: 3px 7px;
    border-radius: 4px;
    font-size: 11px;
    background: rgba(30, 41, 59, 0.85);
    border: 1px solid rgba(148, 163, 184, 0.25);
    color: #e2e8f0;
  }
  .pill.health-warn {
    border-color: rgba(245, 158, 11, 0.55);
    color: #fde68a;
  }
  .pill.health-err {
    border-color: rgba(248, 113, 113, 0.65);
    color: #fecaca;
  }
  .audit-strip {
    padding: 5px 8px;
    border-radius: 4px;
    font-size: 11px;
    background: rgba(127, 29, 29, 0.28);
    border: 1px solid rgba(248, 113, 113, 0.35);
    color: #fecaca;
  }
  .repair-btn,
  .jump-btn {
    padding: 2px 8px;
    border-radius: 4px;
    font-size: 11px;
    background: rgba(14, 165, 233, 0.22);
    border: 1px solid rgba(56, 189, 248, 0.5);
    color: #bae6fd;
    cursor: pointer;
  }
  .tank-warn {
    color: #fca5a5;
  }
  .window-row {
    padding-top: 4px;
    border-top: 1px solid rgba(148, 163, 184, 0.16);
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
