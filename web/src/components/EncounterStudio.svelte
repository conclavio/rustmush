<script lang="ts">
  // Visual Combat Scenarios, Frontier Raiders, and Space Picket Cast Studio
  // (Content Studio PR 24).
  import type { JsonValue } from "$lib/proto";
  import type { CatalogData } from "$lib/content/store";
  import type { ComponentDocShape } from "$lib/content/catalog-editor";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import {
    PICKET_ENGAGEMENT_PRESETS,
    PROVING_FORMATION_PRESETS,
    RAIDER_WAVE_PRESETS,
    RAMP_REACH_CELLS,
    type EncounterCatalogPackInput,
    type ProvingFormationPresetId,
    type RaiderWavePresetId,
    addProvingScenarioFromPreset,
    addRaiderWaveFromPreset,
    alignPicketInterceptVector,
    analyzeEncounterSuiteReadiness,
    analyzePicketCast,
    analyzeProvingScenarios,
    analyzeRaiderCampaignCurve,
    analyzeRaidersDoc,
    applyPicketEngagementPreset,
    auditEncounterCatalogMatrix,
    auditPicketCast,
    auditProvingScenarios,
    auditRaidersEncounter,
    autoTuneRaiderEscalation,
    detectEncounterSuiteKind,
    duplicateProvingScenario,
    duplicateRaiderParty,
    evaluateRaiderPartyBudget,
    healEncounterSuite,
    type EncounterSuiteKind,
    mutateRaiderUnits,
    mutateScenarioSpawn,
    removeProvingScenario,
    removeRaiderParty,
    repairProvingScenarios,
    repairRaidersEncounter,
    simulatePicketEngagement,
    updatePicketActor,
    updateProvingScenarioMeta,
    updateRaiderParty,
    updateScenarioSpawnCell,
  } from "$lib/content/encounter-studio";

  let {
    documentJson,
    shape,
    catalog = null,
    stagedFiles = [],
    onChange,
  }: {
    documentJson: JsonValue;
    shape: ComponentDocShape;
    catalog?: CatalogData | null;
    stagedFiles?: readonly StagedWorkspaceFile[];
    onChange: (nextDoc: JsonValue) => void;
  } = $props();

  let selectedPartyIdx = $state<number>(0);
  let selectedScenarioIdx = $state<number>(0);
  let selectedWavePreset = $state<RaiderWavePresetId>("armored_picket");
  let selectedFormationPreset = $state<ProvingFormationPresetId>("echelon_flank");
  let picketSimTarget = $state<"raider" | "interdictor">("raider");
  let newUnitId = $state<string>("tacsim.unit.line_tank");
  let newUnitName = $state<string>("Raider Three");
  let portfolioCopyNote = $state<string>("");

  const raidersReport = $derived(shape === "raiders_table" ? analyzeRaidersDoc(documentJson) : null);
  const activeParty = $derived(
    raidersReport?.parties[selectedPartyIdx] ?? raidersReport?.parties[0] ?? null,
  );
  const activePartyBudget = $derived(
    activeParty ? evaluateRaiderPartyBudget(activeParty, catalog) : null,
  );
  const raiderCampaignCurve = $derived(
    shape === "raiders_table" ? analyzeRaiderCampaignCurve(documentJson, catalog) : null,
  );

  const scenariosReport = $derived(
    shape === "proving_scenarios" ? analyzeProvingScenarios(documentJson) : null,
  );
  const activeScenario = $derived(
    scenariosReport?.scenarios[selectedScenarioIdx] ?? scenariosReport?.scenarios[0] ?? null,
  );

  const picketReport = $derived(shape === "picket_cast" ? analyzePicketCast(documentJson) : null);
  const raidersAudit = $derived(
    shape === "raiders_table" ? auditRaidersEncounter(documentJson, catalog) : null,
  );
  const scenariosAudit = $derived(
    shape === "proving_scenarios" ? auditProvingScenarios(documentJson, catalog) : null,
  );
  const picketAudit = $derived(
    shape === "picket_cast" ? auditPicketCast(documentJson, catalog) : null,
  );
  const picketSim = $derived(
    shape === "picket_cast" ? simulatePicketEngagement(documentJson, picketSimTarget) : null,
  );
  const suiteKind = $derived<EncounterSuiteKind>(
    shape === "raiders_table" || shape === "proving_scenarios" || shape === "picket_cast"
      ? shape
      : "unknown",
  );
  const suiteReadiness = $derived(
    suiteKind !== "unknown"
      ? analyzeEncounterSuiteReadiness(documentJson, suiteKind, catalog)
      : null,
  );
  const portfolioMatrix = $derived.by(() => {
    const packs: EncounterCatalogPackInput[] = [];
    if (suiteKind !== "unknown") {
      packs.push({
        packId:
          suiteKind === "raiders_table"
            ? "field/raiders.json"
            : suiteKind === "proving_scenarios"
              ? "proving/scenarios.json"
              : "space/picket_cast.json",
        doc: documentJson,
        suiteKind,
      });
    }
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || sf.currentDoc === documentJson) continue;
      const sfKind = detectEncounterSuiteKind(sf.currentDoc);
      if (sfKind === "unknown") continue;
      packs.push({
        packId: sf.repoPath || sf.id || sfKind,
        doc: sf.currentDoc,
        suiteKind: sfKind,
      });
    }
    return auditEncounterCatalogMatrix(packs, catalog);
  });

  async function copyPortfolioMarkdown(): Promise<void> {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(portfolioMatrix.markdownReport);
        portfolioCopyNote = "Copied Encounter Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    portfolioCopyNote = "Generated Encounter Matrix (.md)";
  }

  function handleHealEncounterSuite(): void {
    if (suiteKind === "unknown") return;
    const healed = healEncounterSuite(documentJson, suiteKind, catalog);
    if (healed.changed) onChange(healed.doc);
  }

  function handleRepairRaiders(): void {
    const res = repairRaidersEncounter(documentJson);
    if (res.fixedCount > 0) onChange(res.doc);
  }

  function handleAutoTuneRaiderCurve(): void {
    const res = autoTuneRaiderEscalation(documentJson, catalog);
    if (res.tunedPartyCount > 0) onChange(res.doc);
  }

  function handleRepairScenarios(): void {
    const res = repairProvingScenarios(documentJson);
    if (res.fixedCount > 0) onChange(res.doc);
  }

  function handleAlignPicket(): void {
    const res = alignPicketInterceptVector(documentJson);
    if (res.fixedCount > 0) onChange(res.doc);
  }
</script>

<div class="enc-studio">
  {#if suiteReadiness}
    <div
      class="enc-audit"
      class:warn={!suiteReadiness.readyForRelease}
      data-testid="encounter-suite-readiness-bar"
    >
      <div class="card-head">
        <span>
          Encounter Suite Readiness:
          <strong>Grade {suiteReadiness.grade} ({suiteReadiness.readinessScore}%)</strong>
          · {suiteReadiness.itemCount} items · {suiteReadiness.totalErrors} err / {suiteReadiness.totalWarnings} warn
          {#if suiteKind === "raiders_table"}
            · Curve {suiteReadiness.campaignCurveScore}%
          {:else if suiteKind === "proving_scenarios"}
            · Modes {suiteReadiness.coveredModes.length}/2
          {:else if suiteKind === "picket_cast" && suiteReadiness.picketEngagementVerdict}
            · {suiteReadiness.picketEngagementVerdict}
          {/if}
        </span>
        {#if suiteReadiness.autoFixableCount > 0}
          <button
            type="button"
            class="fix-btn"
            data-testid="encounter-suite-heal-btn"
            onclick={handleHealEncounterSuite}
          >
            Heal Encounter Suite ({suiteReadiness.autoFixableCount})
          </button>
        {/if}
      </div>
    </div>
  {/if}
  {#if portfolioMatrix.totalPacks > 0}
    <div
      class="enc-audit"
      class:warn={portfolioMatrix.errorCount > 0 || portfolioMatrix.warningCount > 0}
      data-testid="encounter-portfolio-matrix-bar"
    >
      <div class="card-head">
        <span>
          Encounter Portfolio:
          <strong>Grade {portfolioMatrix.grade} ({portfolioMatrix.portfolioScore}%)</strong>
          · {portfolioMatrix.totalPacks} pack(s) · {portfolioMatrix.coveredKinds.length}/3 pillars · {portfolioMatrix.distinctUnitHulls.length} hull(s) · {portfolioMatrix.errorCount}e/{portfolioMatrix.warningCount}w
        </span>
        <button
          type="button"
          class="fix-btn"
          data-testid="copy-encounter-portfolio-md-btn"
          onclick={copyPortfolioMarkdown}
        >
          Copy Encounter Matrix (.md)
        </button>
      </div>
      {#if portfolioCopyNote}
        <span class="enc-copy-note" data-testid="encounter-portfolio-copy-note">{portfolioCopyNote}</span>
      {/if}
    </div>
  {/if}
  {#if shape === "raiders_table" && raidersReport}
    <div class="enc-head">
      <h4>Frontier Raider Parties (<code>field/raiders.json</code> · Schema {raidersReport.schema})</h4>
      <div class="pill-row">
        {#each raidersReport.parties as p (p.id)}
          <button
            type="button"
            class="pill-btn"
            class:active={activeParty?.index === p.index}
            onclick={() => (selectedPartyIdx = p.index)}
          >
            {p.label || p.id} ({p.units.length})
          </button>
        {/each}
        {#if activeParty}
          <button
            type="button"
            onclick={() => {
              const res = duplicateRaiderParty(documentJson, activeParty.index);
              if (res.partyIndex >= 0) {
                selectedPartyIdx = res.partyIndex;
                onChange(res.doc);
              }
            }}
          >
            Duplicate Party
          </button>
          <button
            type="button"
            class="danger-btn"
            disabled={raidersReport.parties.length <= 1}
            onclick={() => {
              const res = removeRaiderParty(documentJson, activeParty.index);
              if (res.removed) {
                selectedPartyIdx = res.nextIndex;
                onChange(res.doc);
              }
            }}
          >
            Remove Party
          </button>
        {/if}
        <select aria-label="Raider wave preset" bind:value={selectedWavePreset}>
          {#each RAIDER_WAVE_PRESETS as preset (preset.id)}
            <option value={preset.id}>{preset.label}</option>
          {/each}
        </select>
        <button
          type="button"
          class="fix-btn"
          onclick={() => {
            const res = addRaiderWaveFromPreset(documentJson, selectedWavePreset, catalog);
            if (res.partyIndex >= 0) {
              selectedPartyIdx = res.partyIndex;
              onChange(res.doc);
            }
          }}
        >
          Stamp Raider Wave
        </button>
      </div>
    </div>

    {#if activePartyBudget}
      <div class="enc-audit" data-testid="raider-budget-bar">
        <div class="card-head">
          <span>
            Threat Budget: <strong>{activePartyBudget.threatBudgetScore}</strong> ({activePartyBudget.difficultyTier}) ·
            Armor {activePartyBudget.estimatedTotalArmor} · Internals {activePartyBudget.estimatedTotalInternals} ·
            Heavy {activePartyBudget.heavyHullCount}/{activePartyBudget.hullCount} · Morale {activePartyBudget.moraleFactorPct}%
          </span>
        </div>
      </div>
    {/if}

    {#if raiderCampaignCurve && raiderCampaignCurve.waveCount > 0}
      <div
        class="enc-audit"
        class:warn={raiderCampaignCurve.findings.length > 0}
        data-testid="raider-campaign-curve"
      >
        <div class="card-head">
          <span>
            Campaign Escalation Curve: <strong>{raiderCampaignCurve.campaignCurveScore}% (Grade {raiderCampaignCurve.curveGrade})</strong> ·
            {raiderCampaignCurve.waveCount} waves ({raiderCampaignCurve.minBudgetScore}–{raiderCampaignCurve.maxBudgetScore}) ·
            Max Step {raiderCampaignCurve.maxStepRatio}x
          </span>
          <button type="button" class="fix-btn" onclick={handleAutoTuneRaiderCurve}>
            Auto-Tune Director Curve
          </button>
        </div>
        <div class="pill-row">
          {#each raiderCampaignCurve.orderedWaves as w, wIdx (w.id)}
            <span class="meta-badge" title={`${w.presenceFlights} flights / ${w.oreKg} kg / ${w.cooldownIcS}s cd`}>
              #{wIdx + 1} {w.label}: {w.threatBudgetScore}{#if wIdx > 0} ({w.stepRatio}x){/if}
            </span>
          {/each}
        </div>
        {#if raiderCampaignCurve.findings.length > 0}
          <ul class="audit-list">
            {#each raiderCampaignCurve.findings as f, idx (idx)}
              <li class:err={f.severity === "error"}>[{f.code}] {f.message}</li>
            {/each}
          </ul>
        {/if}
      </div>
    {/if}

    {#if raidersAudit}
      <div class="enc-audit" class:warn={raidersAudit.findings.length > 0} data-testid="raiders-audit">
        <div class="card-head">
          <span>
            Raider Cross-Pack Health: <strong>{raidersAudit.encounterScore}%</strong>
            ({raidersAudit.errorCount} errors, {raidersAudit.warningCount} warnings)
          </span>
          {#if raidersAudit.findings.length > 0}
            <button type="button" class="fix-btn" onclick={handleRepairRaiders}>
              Normalize Raider Party Bounds
            </button>
          {/if}
        </div>
        {#if raidersAudit.findings.length > 0}
          <ul class="audit-list">
            {#each raidersAudit.findings as f, idx (idx)}
              <li class:err={f.severity === "error"}>[{f.code}] {f.message}</li>
            {/each}
          </ul>
        {/if}
      </div>
    {/if}

    {#if activeParty}
      {@const maxOff = Math.max(
        45,
        Math.abs(activeParty.carrierCell[0]) + 8,
        Math.abs(activeParty.carrierCell[1]) + 8,
        Math.abs(activeParty.rampCell[0]) + 8,
        Math.abs(activeParty.rampCell[1]) + 8,
      )}
      {@const mapX = (cx: number) => 160 + (cx / maxOff) * 135}
      {@const mapY = (cy: number) => 95 - (cy / maxOff) * 75}
      <div class="enc-grid">
        <div class="svg-card">
          <div class="card-head">
            <strong>Drop-Zone &amp; Ramp Offset Map (10 m/cell)</strong>
            <span class="meta-badge" class:err={!activeParty.rampValid}>
              Ramp Reach: {activeParty.rampChebyshevDist}/{RAMP_REACH_CELLS} cells
            </span>
          </div>
          <svg viewBox="0 0 320 190" class="enc-svg" aria-label="Raider carrier drop zone map">
            <line x1="160" y1="10" x2="160" y2="180" stroke="#222b38" stroke-dasharray="3 3" />
            <line x1="10" y1="95" x2="310" y2="95" stroke="#222b38" stroke-dasharray="3 3" />
            <circle cx="160" cy="95" r="5" fill="#3fb950" />
            <text x="167" y="98" fill="#7ee787" font-size="8.5">Site Pad (0,0)</text>
            <line
              x1={mapX(activeParty.carrierCell[0])}
              y1={mapY(activeParty.carrierCell[1])}
              x2={mapX(activeParty.rampCell[0])}
              y2={mapY(activeParty.rampCell[1])}
              stroke={activeParty.rampValid ? "#58a6ff" : "#f85149"}
              stroke-width="2"
            />
            <rect
              x={mapX(activeParty.carrierCell[0]) - 6}
              y={mapY(activeParty.carrierCell[1]) - 6}
              width="12"
              height="12"
              fill="#d29922"
              stroke="#fff"
              stroke-width="1"
            />
            <circle
              cx={mapX(activeParty.rampCell[0])}
              cy={mapY(activeParty.rampCell[1])}
              r="4.5"
              fill={activeParty.rampValid ? "#58a6ff" : "#f85149"}
            />
            <text
              x={mapX(activeParty.carrierCell[0])}
              y={mapY(activeParty.carrierCell[1]) - 10}
              text-anchor="middle"
              fill="#fde68a"
              font-size="8.5"
            >
              {activeParty.carrierName} [{activeParty.carrierCell[0]},{activeParty.carrierCell[1]}]
            </text>
          </svg>
          {#if activeParty.warnings.length > 0}
            {#each activeParty.warnings as w, idx (idx)}
              <div class="warn-line">Warning: {w}</div>
            {/each}
          {/if}
        </div>

        <div class="form-card">
          <div class="field-grid">
            <label class="field">
              <span>Party Label</span>
              <input
                type="text"
                value={activeParty.label}
                oninput={(e) =>
                  onChange(
                    updateRaiderParty(documentJson, activeParty.index, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
            <label class="field">
              <span>Leader NPC</span>
              <input
                type="text"
                value={activeParty.leader}
                oninput={(e) =>
                  onChange(
                    updateRaiderParty(documentJson, activeParty.index, {
                      leader: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
            <label class="field">
              <span>Organization</span>
              <input
                type="text"
                value={activeParty.organization}
                oninput={(e) =>
                  onChange(
                    updateRaiderParty(documentJson, activeParty.index, {
                      organization: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
            <label class="field">
              <span>Resolve ({activeParty.resolvePermille}/1000)</span>
              <input
                type="number"
                min="0"
                max="1000"
                step="50"
                value={activeParty.resolvePermille}
                oninput={(e) =>
                  onChange(
                    updateRaiderParty(documentJson, activeParty.index, {
                      resolve_permille: Number((e.currentTarget as HTMLInputElement).value) || 0,
                    }),
                  )}
              />
            </label>
            <label class="field">
              <span>Director Presence Flights</span>
              <input
                type="number"
                min="1"
                value={activeParty.director.presenceFlights}
                oninput={(e) =>
                  onChange(
                    updateRaiderParty(documentJson, activeParty.index, {
                      director: { presence_flights: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1) },
                    }),
                  )}
              />
            </label>
            <label class="field">
              <span>Director Ore Trigger (kg)</span>
              <input
                type="number"
                min="0"
                step="100"
                value={activeParty.director.oreKg}
                oninput={(e) =>
                  onChange(
                    updateRaiderParty(documentJson, activeParty.index, {
                      director: { ore_kg: Math.max(0, Number((e.currentTarget as HTMLInputElement).value) || 0) },
                    }),
                  )}
              />
            </label>
            <label class="field">
              <span>Target Port / Site</span>
              <input
                type="text"
                value={activeParty.site}
                oninput={(e) =>
                  onChange(
                    updateRaiderParty(documentJson, activeParty.index, {
                      site: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
            <label class="field">
              <span>Carrier Cell X / Y</span>
              <div class="pair-row">
                <input
                  type="number"
                  aria-label="Carrier cell X"
                  value={activeParty.carrierCell[0]}
                  oninput={(e) =>
                    onChange(
                      updateRaiderParty(documentJson, activeParty.index, {
                        carrierCell: [
                          Number((e.currentTarget as HTMLInputElement).value) || 0,
                          activeParty.carrierCell[1],
                        ],
                      }),
                    )}
                />
                <input
                  type="number"
                  aria-label="Carrier cell Y"
                  value={activeParty.carrierCell[1]}
                  oninput={(e) =>
                    onChange(
                      updateRaiderParty(documentJson, activeParty.index, {
                        carrierCell: [
                          activeParty.carrierCell[0],
                          Number((e.currentTarget as HTMLInputElement).value) || 0,
                        ],
                      }),
                    )}
                />
              </div>
            </label>
            <label class="field">
              <span>Ramp Cell X / Y</span>
              <div class="pair-row">
                <input
                  type="number"
                  aria-label="Ramp cell X"
                  value={activeParty.rampCell[0]}
                  oninput={(e) =>
                    onChange(
                      updateRaiderParty(documentJson, activeParty.index, {
                        rampCell: [
                          Number((e.currentTarget as HTMLInputElement).value) || 0,
                          activeParty.rampCell[1],
                        ],
                      }),
                    )}
                />
                <input
                  type="number"
                  aria-label="Ramp cell Y"
                  value={activeParty.rampCell[1]}
                  oninput={(e) =>
                    onChange(
                      updateRaiderParty(documentJson, activeParty.index, {
                        rampCell: [
                          activeParty.rampCell[0],
                          Number((e.currentTarget as HTMLInputElement).value) || 0,
                        ],
                      }),
                    )}
                />
              </div>
            </label>
          </div>

          <div class="roster-block">
            <div class="card-head">
              <strong>Armed Raider Hulls ({activeParty.units.length})</strong>
            </div>
            <div class="add-row">
              <input type="text" placeholder="unit id" bind:value={newUnitId} />
              <input type="text" placeholder="hull name" bind:value={newUnitName} />
              <button
                type="button"
                onclick={() =>
                  onChange(
                    mutateRaiderUnits(documentJson, activeParty.index, {
                      type: "add",
                      unit: newUnitId.trim() || "tacsim.unit.line_tank",
                      name: newUnitName.trim() || "Raider Hull",
                    }),
                  )}
              >
                Add Hull
              </button>
            </div>
            {#each activeParty.units as u, uIdx (uIdx)}
              <div class="roster-row">
                <code>{u.name}</code>
                <span>{u.unit}</span>
                <button
                  type="button"
                  disabled={activeParty.units.length <= 1}
                  onclick={() =>
                    onChange(mutateRaiderUnits(documentJson, activeParty.index, { type: "remove", unitIndex: uIdx }))}
                >
                  Remove
                </button>
              </div>
            {/each}
          </div>
        </div>
      </div>
    {/if}
  {:else if shape === "proving_scenarios" && scenariosReport}
    <div class="enc-head">
      <h4>Proving Ground Scenarios (<code>proving/scenarios.json</code> · {scenariosReport.ground})</h4>
      <div class="pill-row">
        {#each scenariosReport.scenarios as sc (sc.name)}
          <button
            type="button"
            class="pill-btn"
            class:active={activeScenario?.index === sc.index}
            onclick={() => (selectedScenarioIdx = sc.index)}
          >
            {sc.name} ({sc.red.length}v{sc.blue.length})
          </button>
        {/each}
        {#if activeScenario}
          <button
            type="button"
            onclick={() => {
              const res = duplicateProvingScenario(documentJson, activeScenario.index);
              if (res.scenarioIndex >= 0) {
                selectedScenarioIdx = res.scenarioIndex;
                onChange(res.doc);
              }
            }}
          >
            Duplicate Scenario
          </button>
          <button
            type="button"
            class="danger-btn"
            disabled={scenariosReport.scenarios.length <= 1}
            onclick={() => {
              const res = removeProvingScenario(documentJson, activeScenario.index);
              if (res.removed) {
                selectedScenarioIdx = res.nextIndex;
                onChange(res.doc);
              }
            }}
          >
            Remove Scenario
          </button>
        {/if}
        <select aria-label="Proving formation preset" bind:value={selectedFormationPreset}>
          {#each PROVING_FORMATION_PRESETS as preset (preset.id)}
            <option value={preset.id}>{preset.label}</option>
          {/each}
        </select>
        <button
          type="button"
          class="fix-btn"
          onclick={() => {
            const res = addProvingScenarioFromPreset(documentJson, selectedFormationPreset);
            if (res.scenarioIndex >= 0) {
              selectedScenarioIdx = res.scenarioIndex;
              onChange(res.doc);
            }
          }}
        >
          Add Formation Preset
        </button>
      </div>
    </div>

    {#if scenariosAudit}
      <div class="enc-audit" class:warn={scenariosAudit.findings.length > 0} data-testid="scenarios-audit">
        <div class="card-head">
          <span>
            Scenario Cross-Pack Health: <strong>{scenariosAudit.encounterScore}%</strong>
            ({scenariosAudit.errorCount} errors, {scenariosAudit.warningCount} warnings)
          </span>
          {#if scenariosAudit.findings.length > 0}
            <button type="button" class="fix-btn" onclick={handleRepairScenarios}>
              Mirror &amp; Clamp Scenario Spawns
            </button>
          {/if}
        </div>
        {#if scenariosAudit.findings.length > 0}
          <ul class="audit-list">
            {#each scenariosAudit.findings as f, idx (idx)}
              <li class:err={f.severity === "error"}>[{f.code}] {f.message}</li>
            {/each}
          </ul>
        {/if}
      </div>
    {/if}

    {#if activeScenario}
      {@const allPts = [...activeScenario.red, ...activeScenario.blue]}
      {@const minX = allPts.length > 0 ? Math.min(...allPts.map((p) => p[0])) - 5 : 90}
      {@const maxX = allPts.length > 0 ? Math.max(...allPts.map((p) => p[0])) + 5 : 165}
      {@const minY = allPts.length > 0 ? Math.min(...allPts.map((p) => p[1])) - 5 : 85}
      {@const maxY = allPts.length > 0 ? Math.max(...allPts.map((p) => p[1])) + 5 : 110}
      {@const sx = (x: number) => 20 + ((x - minX) / Math.max(1, maxX - minX)) * 280}
      {@const sy = (y: number) => 150 - ((y - minY) / Math.max(1, maxY - minY)) * 120}
      <div class="svg-card">
        <div class="card-head">
          <strong>
            Red vs Blue Spawn Plot — Mode: {activeScenario.mode} · Engagement Range: {activeScenario.engagementDistanceM} m
          </strong>
          <div class="pill-row">
            <button
              type="button"
              disabled={activeScenario.red.length >= 6}
              title="Proving scenarios require either 0 (muster) or exactly 6 spawn cells per side"
              onclick={() =>
                onChange(
                  mutateScenarioSpawn(documentJson, activeScenario.index, "red", {
                    type: "add",
                    cell: [104, 97 + activeScenario.red.length],
                  }),
                )}
            >
              Add Red Spawn ({activeScenario.red.length}/6)
            </button>
            <button
              type="button"
              disabled={activeScenario.blue.length >= 6}
              title="Proving scenarios require either 0 (muster) or exactly 6 spawn cells per side"
              onclick={() =>
                onChange(
                  mutateScenarioSpawn(documentJson, activeScenario.index, "blue", {
                    type: "add",
                    cell: [152, 97 + activeScenario.blue.length],
                  }),
                )}
            >
              Add Blue Spawn ({activeScenario.blue.length}/6)
            </button>
          </div>
        </div>
        <svg viewBox="0 0 320 170" class="enc-svg" aria-label="Proving ground spawn map">
          {#each activeScenario.red as pt, idx (`r-${idx}`)}
            <circle cx={sx(pt[0])} cy={sy(pt[1])} r="4.5" fill="#f85149" stroke="#fff" stroke-width="0.8" />
          {/each}
          {#each activeScenario.blue as pt, idx (`b-${idx}`)}
            <circle cx={sx(pt[0])} cy={sy(pt[1])} r="4.5" fill="#58a6ff" stroke="#fff" stroke-width="0.8" />
          {/each}
        </svg>
        <div class="field-grid">
          <label class="field">
            <span>Scenario Name</span>
            <input
              type="text"
              aria-label="Scenario Name"
              value={activeScenario.name}
              oninput={(e) =>
                onChange(
                  updateProvingScenarioMeta(documentJson, activeScenario.index, {
                    name: (e.currentTarget as HTMLInputElement).value,
                  }),
                )}
            />
          </label>
          <label class="field">
            <span>Scenario Mode</span>
            <select
              aria-label="Scenario Mode"
              value={activeScenario.mode}
              onchange={(e) =>
                onChange(
                  updateProvingScenarioMeta(documentJson, activeScenario.index, {
                    mode: (e.currentTarget as HTMLSelectElement).value === "hold" ? "hold" : "skirmish",
                  }),
                )}
            >
              <option value="skirmish">skirmish</option>
              <option value="hold">hold</option>
            </select>
          </label>
        </div>
        <div class="enc-grid">
          <div class="roster-block">
            <strong>Red Spawns ({activeScenario.red.length})</strong>
            {#each activeScenario.red as pt, rIdx (`red-row-${rIdx}`)}
              <div class="roster-row">
                <span class="meta-line">R{rIdx + 1}</span>
                <div class="pair-row">
                  <input
                    type="number"
                    min="0"
                    max="255"
                    aria-label="Red spawn {rIdx + 1} X"
                    value={pt[0]}
                    onchange={(e) =>
                      onChange(
                        updateScenarioSpawnCell(documentJson, activeScenario.index, "red", rIdx, [
                          Number((e.currentTarget as HTMLInputElement).value) || 0,
                          pt[1],
                        ]),
                      )}
                  />
                  <input
                    type="number"
                    min="0"
                    max="255"
                    aria-label="Red spawn {rIdx + 1} Y"
                    value={pt[1]}
                    onchange={(e) =>
                      onChange(
                        updateScenarioSpawnCell(documentJson, activeScenario.index, "red", rIdx, [
                          pt[0],
                          Number((e.currentTarget as HTMLInputElement).value) || 0,
                        ]),
                      )}
                  />
                </div>
                <button
                  type="button"
                  class="danger-btn"
                  aria-label="Remove Red spawn {rIdx + 1}"
                  disabled={activeScenario.red.length <= 1}
                  onclick={() =>
                    onChange(
                      mutateScenarioSpawn(documentJson, activeScenario.index, "red", {
                        type: "remove",
                        cellIndex: rIdx,
                      }),
                    )}
                >
                  ×
                </button>
              </div>
            {/each}
          </div>
          <div class="roster-block">
            <strong>Blue Spawns ({activeScenario.blue.length})</strong>
            {#each activeScenario.blue as pt, bIdx (`blue-row-${bIdx}`)}
              <div class="roster-row">
                <span class="meta-line">B{bIdx + 1}</span>
                <div class="pair-row">
                  <input
                    type="number"
                    min="0"
                    max="255"
                    aria-label="Blue spawn {bIdx + 1} X"
                    value={pt[0]}
                    onchange={(e) =>
                      onChange(
                        updateScenarioSpawnCell(documentJson, activeScenario.index, "blue", bIdx, [
                          Number((e.currentTarget as HTMLInputElement).value) || 0,
                          pt[1],
                        ]),
                      )}
                  />
                  <input
                    type="number"
                    min="0"
                    max="255"
                    aria-label="Blue spawn {bIdx + 1} Y"
                    value={pt[1]}
                    onchange={(e) =>
                      onChange(
                        updateScenarioSpawnCell(documentJson, activeScenario.index, "blue", bIdx, [
                          pt[0],
                          Number((e.currentTarget as HTMLInputElement).value) || 0,
                        ]),
                      )}
                  />
                </div>
                <button
                  type="button"
                  class="danger-btn"
                  aria-label="Remove Blue spawn {bIdx + 1}"
                  disabled={activeScenario.blue.length <= 1}
                  onclick={() =>
                    onChange(
                      mutateScenarioSpawn(documentJson, activeScenario.index, "blue", {
                        type: "remove",
                        cellIndex: bIdx,
                      }),
                    )}
                >
                  ×
                </button>
              </div>
            {/each}
          </div>
        </div>
        <div class="meta-line">
          Chassis Tiers: I={scenariosReport.chassis.I} · II={scenariosReport.chassis.II} · III={scenariosReport.chassis.III}
        </div>
      </div>
    {/if}
  {:else if shape === "picket_cast" && picketReport}
    {@const maxR = Math.max(
      20_000,
      ...picketReport.actors.map((a) => Math.max(Math.abs(a.posM[0]), Math.abs(a.posM[1])) + 10_000),
    )}
    {@const px = (m: number) => 160 + (m / maxR) * 135}
    {@const py = (m: number) => 95 - (m / maxR) * 75}
    <div class="enc-head">
      <h4>Space Picket &amp; Raider Cast (<code>space/picket_cast.json</code>)</h4>
      {#if picketReport.intercept}
        <span class="meta-badge">
          Raider Range: {picketReport.intercept.initialRangeKm} km · Closing: {picketReport.intercept.closingSpeedMs} m/s · Closest: {picketReport.intercept.closestApproachKm} km in {picketReport.intercept.timeToClosestApproachS}s
        </span>
      {/if}
      {#if picketReport.interdictorIntercept}
        <span class="meta-badge">
          Interdictor: {picketReport.interdictorIntercept.initialRangeKm} km · {picketReport.interdictorIntercept.closingSpeedMs} m/s · Closest {picketReport.interdictorIntercept.closestApproachKm} km
        </span>
      {/if}
    </div>

    <div class="enc-head" data-testid="picket-engagement-presets">
      <span class="meta-line">Engagement Vector Presets:</span>
      {#each PICKET_ENGAGEMENT_PRESETS as preset (preset.id)}
        <button
          type="button"
          class="fix-btn"
          title={preset.summary}
          onclick={() => onChange(applyPicketEngagementPreset(documentJson, preset.id))}
        >
          {preset.shortLabel}
        </button>
      {/each}
    </div>

    {#if picketSim}
      <div class="enc-audit" data-testid="picket-engagement-sim">
        <div class="card-head">
          <span>
            Weapon-Range Intercept Envelope ({picketSim.targetKey}):
            <strong>{picketSim.verdict.replace(/_/g, " ")}</strong> ·
            Torpedo (250 km): {picketSim.entersTorpedoRange ? `${picketSim.timeToTorpedoS}s` : "none"} ·
            Laser (150 km): {picketSim.entersLaserRange ? `${picketSim.timeToLaserS}s` : "none"} ·
            PD (4 km): {picketSim.entersPdRange ? `${picketSim.timeToPdS}s` : "none"}
          </span>
          <div class="pair-row">
            <button type="button" class="fix-btn" onclick={() => (picketSimTarget = "raider")}>
              Target Raider
            </button>
            <button type="button" class="fix-btn" onclick={() => (picketSimTarget = "interdictor")}>
              Target Interdictor
            </button>
          </div>
        </div>
      </div>
    {/if}

    {#if picketAudit}
      <div class="enc-audit" class:warn={picketAudit.findings.length > 0} data-testid="picket-audit">
        <div class="card-head">
          <span>
            Picket Intercept &amp; Hash Health: <strong>{picketAudit.encounterScore}%</strong>
            ({picketAudit.errorCount} errors, {picketAudit.warningCount} warnings)
          </span>
          {#if picketAudit.findings.some((f) => f.code === "DIVERGING_INTERCEPT_VECTOR" || f.code === "WIDE_MISS_CPA" || f.code === "INVALID_DOCTRINE_SHA256")}
            <button type="button" class="fix-btn" onclick={handleAlignPicket}>
              Align Raider Intercept Vector
            </button>
          {/if}
        </div>
        {#if picketAudit.findings.length > 0}
          <ul class="audit-list">
            {#each picketAudit.findings as f, idx (idx)}
              <li class:err={f.severity === "error"}>[{f.code}] {f.message}</li>
            {/each}
          </ul>
        {/if}
      </div>
    {/if}

    <div class="svg-card">
      <svg viewBox="0 0 320 190" class="enc-svg" aria-label="Orbital picket intercept radar">
        <line x1="160" y1="10" x2="160" y2="180" stroke="#222b38" stroke-dasharray="3 3" />
        <line x1="10" y1="95" x2="310" y2="95" stroke="#222b38" stroke-dasharray="3 3" />
        {#each picketReport.actors as a (a.key)}
          {@const x0 = px(a.posM[0])}
          {@const y0 = py(a.posM[1])}
          {@const vx = (a.velMmps[0] / 1000) * 0.9}
          {@const vy = -(a.velMmps[1] / 1000) * 0.9}
          <line
            x1={x0}
            y1={y0}
            x2={x0 + vx}
            y2={y0 + vy}
            stroke={a.key === "raider" ? "#f85149" : "#58a6ff"}
            stroke-width="2"
          />
          <circle
            cx={x0}
            cy={y0}
            r="5"
            fill={a.key === "raider" ? "#f85149" : a.key === "interdictor" ? "#d29922" : "#58a6ff"}
          />
          <text x={x0} y={y0 - 8} text-anchor="middle" fill="#e6edf3" font-size="8.5">
            {a.key} ({a.speedMs} m/s)
          </text>
        {/each}
      </svg>
      {#if picketReport.warnings.length > 0}
        {#each picketReport.warnings as w, idx (idx)}
          <div class="warn-line">Warning: {w}</div>
        {/each}
      {/if}
    </div>

    <div class="actor-grid">
      {#each picketReport.actors as a (a.key)}
        <div class="form-card">
          <div class="card-head">
            <strong>{a.key} — {a.hullName}</strong>
            <span class="meta-badge" class:err={!a.digestValid}>
              {a.digestValid ? "SHA-256 Valid" : "Invalid Digest"}
            </span>
          </div>
          <div class="field-grid">
            <label class="field">
              <span>Commander</span>
              <input
                type="text"
                value={a.commander}
                oninput={(e) =>
                  onChange(
                    updatePicketActor(documentJson, a.key, {
                      commander: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
            <label class="field">
              <span>Doctrine</span>
              <input
                type="text"
                value={a.doctrine}
                oninput={(e) =>
                  onChange(
                    updatePicketActor(documentJson, a.key, {
                      doctrine: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
          </div>
        </div>
      {/each}
    </div>
  {/if}
</div>

<style>
  .enc-studio {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .enc-audit {
    padding: 6px 8px;
    border-radius: 5px;
    background: rgba(63, 185, 80, 0.08);
    border: 1px solid rgba(63, 185, 80, 0.3);
    font-size: 11px;
    color: #c9d1d9;
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .enc-audit.warn {
    background: rgba(210, 153, 34, 0.1);
    border-color: rgba(210, 153, 34, 0.45);
  }
  .audit-list {
    margin: 0;
    padding-left: 16px;
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .audit-list li.err {
    color: #ff7b72;
  }
  .fix-btn {
    background: rgba(56, 139, 253, 0.18);
    border: 1px solid rgba(88, 166, 255, 0.55);
    color: #79c0ff;
    border-radius: 4px;
    padding: 2px 8px;
    font: inherit;
    font-size: 11px;
    font-weight: 600;
    cursor: pointer;
  }
  .enc-head,
  .card-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
  }
  .enc-head h4 {
    margin: 0;
  }
  .pill-row,
  .add-row,
  .roster-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
  .enc-studio button {
    background: #161b22;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 3px 8px;
    font: inherit;
    font-size: 11.5px;
    cursor: pointer;
  }
  .pill-btn.active {
    border-color: #58a6ff;
    background: rgba(88, 166, 255, 0.2);
  }
  .enc-grid,
  .actor-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
    gap: 8px;
  }
  .svg-card,
  .form-card {
    background: #0d1117;
    border: 1px solid #2b3240;
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .enc-svg {
    width: 100%;
    max-height: 200px;
    background: #080b10;
    border: 1px solid #21262d;
    border-radius: 4px;
  }
  .meta-badge {
    padding: 2px 7px;
    border-radius: 999px;
    background: rgba(63, 185, 80, 0.18);
    color: #7ee787;
    font-size: 11px;
  }
  .meta-badge.err {
    background: rgba(248, 81, 73, 0.2);
    color: #ffa198;
  }
  .warn-line {
    color: #ff7b72;
    font-size: 11px;
  }
  .meta-line {
    color: #8b949e;
    font-size: 11px;
  }
  .field-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
    gap: 6px;
  }
  .field {
    display: flex;
    flex-direction: column;
    gap: 2px;
    font-size: 11px;
    color: #c9d1d9;
  }
  .field input,
  .field select,
  .add-row input,
  .pair-row input {
    background: #090c10;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font: inherit;
  }
  .pair-row {
    display: flex;
    gap: 4px;
  }
  .pair-row input {
    width: 64px;
  }
  .danger-btn {
    border-color: rgba(248, 81, 73, 0.5) !important;
    color: #ff7b72 !important;
  }
  .enc-studio button:disabled {
    opacity: 0.42;
    cursor: not-allowed;
  }
  .roster-block {
    display: flex;
    flex-direction: column;
    gap: 4px;
    border-top: 1px solid #21262d;
    padding-top: 6px;
  }
  .roster-row {
    font-size: 11.5px;
    justify-content: space-between;
  }
</style>
