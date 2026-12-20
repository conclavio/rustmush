<script lang="ts">
  // Visual Relay Service SLA / Tariff Simulator (`relays/service-v1.json`) and
  // Safe-Conduct Convoy Escort & Transit Matrix Studio (`proving/conduct.json`)
  // (Content Studio PR 32).
  import type { JsonValue } from "../lib/proto";
  import type { CatalogData } from "../lib/content/store";
  import {
    PROVING_CONDUCT_PRESETS,
    RELAY_SERVICE_PRESETS,
    addProvingConductCase,
    addRelayGovernment,
    analyzeProvingConduct,
    analyzeRelayConductSuiteReadiness,
    analyzeRelayService,
    applyProvingConductPreset,
    applyRelayServicePreset,
    auditProvingConduct,
    auditRelayServiceSla,
    estimateRelayDailyThroughput,
    healRelayConductSuite,
    removeProvingConductCase,
    removeRelayGovernment,
    repairProvingConduct,
    repairRelayServiceSla,
    toggleConductRoleCase,
    updateRelayServiceField,
  } from "../lib/content/relay-conduct-studio";

  let {
    documentJson,
    shape,
    catalog = null,
    onChange,
  }: {
    documentJson: JsonValue;
    shape: "relay_service" | "proving_conduct";
    catalog?: CatalogData | null;
    onChange: (nextDoc: JsonValue) => void;
  } = $props();

  let sampleBytes = $state(1024);
  let simDailyMessages = $state(100);
  let simPriorityPct = $state(25);
  let newGovPort = $state("");
  let newGovName = $state("Freeport Authority");
  let newGovInstitution = $state("relay_desk");
  let newConductCase = $state("");

  const relayReport = $derived(
    shape === "relay_service" ? analyzeRelayService(documentJson, sampleBytes) : null,
  );
  const relayAudit = $derived(
    shape === "relay_service" ? auditRelayServiceSla(documentJson, catalog) : null,
  );
  const relayThroughput = $derived(
    shape === "relay_service"
      ? estimateRelayDailyThroughput(documentJson, simDailyMessages, sampleBytes, simPriorityPct)
      : null,
  );
  const conductReport = $derived(
    shape === "proving_conduct" ? analyzeProvingConduct(documentJson) : null,
  );
  const conductAudit = $derived(
    shape === "proving_conduct" ? auditProvingConduct(documentJson, catalog) : null,
  );
  const suiteReadiness = $derived(
    analyzeRelayConductSuiteReadiness(documentJson, shape, catalog),
  );

  function handleHealSuite(): void {
    const res = healRelayConductSuite(documentJson, shape, catalog);
    if (res.changed) onChange(res.doc);
  }

  function handleRepairRelaySla(): void {
    const res = repairRelayServiceSla(documentJson);
    if (res.fixedCount > 0) onChange(res.doc);
  }

  function handleRepairConduct(): void {
    const res = repairProvingConduct(documentJson, catalog);
    if (res.fixedCount > 0) onChange(res.doc);
  }
</script>

{#if shape === "relay_service" && relayReport}
  <div class="rc-studio">
    <div class="rc-summary">
      <span class="pill">
        Unit Size: <strong>{relayReport.bytesPerUnit} B</strong>
      </span>
      <span class="pill">
        Burst Cap: <strong>{relayReport.burstUnits} units</strong>
      </span>
      <span class="pill">
        Window Duty: <strong>{relayReport.windowDutyCyclePct}% ({Math.round(relayReport.windowDurationS / 60)}m / 24h)</strong>
      </span>
      <span class="pill">
        Governments: <strong>{relayReport.governments.length}</strong>
      </span>
    </div>

    <div class="rc-summary" data-testid="relay-sla-presets">
      <span class="muted">SLA Schedule Presets:</span>
      {#each RELAY_SERVICE_PRESETS as preset (preset.id)}
        <button
          type="button"
          class="fix-btn"
          title={preset.summary}
          onclick={() => onChange(applyRelayServicePreset(documentJson, preset.id))}
        >
          {preset.label}
        </button>
      {/each}
    </div>

    <div class="rc-audit" class:warn={!suiteReadiness.readyForRelease} data-testid="relay-conduct-readiness-bar">
      <div class="rc-audit-head">
        <span>
          Relay Service Readiness: <strong>Grade {suiteReadiness.grade} ({suiteReadiness.readinessScore}%)</strong>
          · {suiteReadiness.totalErrors} err / {suiteReadiness.totalWarnings} warn · Baseline Load: {suiteReadiness.baselineUtilizationPct}%
        </span>
        {#if suiteReadiness.autoFixableCount > 0}
          <button
            type="button"
            class="fix-btn"
            data-testid="relay-conduct-heal-btn"
            onclick={handleHealSuite}
          >
            Heal Relay Service ({suiteReadiness.autoFixableCount})
          </button>
        {/if}
      </div>
    </div>

    {#if relayAudit}
      <div class="rc-audit" class:warn={relayAudit.findings.length > 0} data-testid="relay-service-audit">
        <div class="rc-audit-head">
          <span>
            SLA &amp; Concession Health: <strong>{relayAudit.slaScore}%</strong>
            ({relayAudit.errorCount} errors, {relayAudit.warningCount} warnings · Burst cap: {relayAudit.burstBytesCap} B)
          </span>
          {#if relayAudit.findings.length > 0}
            <button type="button" class="fix-btn" onclick={handleRepairRelaySla}>
              Normalize Relay SLA &amp; Tariffs
            </button>
          {/if}
        </div>
        {#if relayAudit.findings.length > 0}
          <ul class="audit-list">
            {#each relayAudit.findings as f, idx (idx)}
              <li class:err={f.severity === "error"}>[{f.code}] {f.message}</li>
            {/each}
          </ul>
        {/if}
      </div>
    {/if}

    {#if relayReport.warnings.length > 0}
      <div class="rc-warn" role="status">
        {#each relayReport.warnings as w, idx (idx)}
          <span>Warning: {w}</span>
        {/each}
      </div>
    {/if}

    <div class="rc-grid">
      <div class="rc-card">
        <strong>Payload Billing &amp; Burst Simulator</strong>
        <label class="slider-lbl">
          <span>Sample Message: <strong>{relayReport.sampleBytes} B</strong> ({relayReport.sampleUnits} units)</span>
          <input type="range" min="128" max="4096" step="128" bind:value={sampleBytes} />
        </label>
        <div class="sim-strip">
          <span class="pill" class:ok={relayReport.sampleFitsBurst} class:err={!relayReport.sampleFitsBurst}>
            {relayReport.sampleFitsBurst ? "Fits Burst Cap" : "Exceeds Burst Cap"}
          </span>
          <span>Retail Standard: <strong>{relayReport.sampleRetailStandardCr} cr</strong></span>
          <span>Retail Priority: <strong>{relayReport.sampleRetailPriorityCr} cr</strong></span>
        </div>

        <svg class="win-svg" viewBox="0 0 280 42" role="img" aria-label="24-hour relay transmission window timeline">
          <rect x="4" y="12" width="272" height="16" rx="4" fill="#0f172a" stroke="#334155" />
          <rect
            x={4 + (relayReport.windowStartS / relayReport.windowPeriodS) * 272}
            y="12"
            width={Math.max(8, (relayReport.windowDurationS / relayReport.windowPeriodS) * 272)}
            height="16"
            rx="3"
            fill="rgba(56,189,248,0.45)"
            stroke="#38bdf8"
          />
          <text x="6" y="38" class="axis-lbl">00:00</text>
          <text x="132" y="38" class="axis-lbl">12:00</text>
          <text x="252" y="38" class="axis-lbl">24:00</text>
        </svg>

        {#if relayThroughput}
          <div class="sim-strip" data-testid="relay-congestion-sim">
            <span class="muted">Daily Load:</span>
            {#each [100, 500, 2000] as load (load)}
              <button
                type="button"
                class="fix-btn"
                onclick={() => (simDailyMessages = load)}
              >
                {load} msgs/d
              </button>
            {/each}
            <span class="muted">Priority:</span>
            {#each [10, 25, 50] as pct (pct)}
              <button
                type="button"
                class="fix-btn"
                onclick={() => (simPriorityPct = pct)}
              >
                {pct}%
              </button>
            {/each}
          </div>
          <div class="sim-strip" data-testid="relay-congestion-result">
            <span class="pill" class:ok={!relayThroughput.congested} class:err={relayThroughput.congested}>
              {relayThroughput.congested ? `Congested (+${relayThroughput.backlogUnits}u backlog)` : "Clear Queue"}
            </span>
            <span>Util: <strong>{relayThroughput.utilizationPct}%</strong> ({relayThroughput.totalDailyUnits}/{relayThroughput.windowCapacityUnits} u/d)</span>
            <span>Daily Retail Rev: <strong>{relayThroughput.dailyRetailRevenueCr} cr</strong></span>
          </div>
        {/if}
      </div>

      <div class="rc-card">
        <strong>Retail &amp; Sovereign Tariff Schedule</strong>
        <div class="field-grid">
          <label>
            <span>Bytes / Unit (Fixed)</span>
            <input
              type="number"
              value={relayReport.bytesPerUnit}
              readonly
              aria-readonly="true"
              title="Fixed at 128 bytes per relay billing unit by runtime policy."
            />
          </label>
          <label>
            <span>Burst Units (8–1,000,000)</span>
            <input
              type="number"
              min="8"
              max="1000000"
              value={relayReport.burstUnits}
              onchange={(e) =>
                onChange(
                  updateRelayServiceField(
                    documentJson,
                    "policy",
                    "burst_units",
                    Number((e.currentTarget as HTMLInputElement).value) || 8,
                  ),
                )}
            />
          </label>
          <label>
            <span>Retail Std (minor)</span>
            <input
              type="number"
              min="1"
              value={Math.round(relayReport.retailStandardCr * 100)}
              onchange={(e) =>
                onChange(
                  updateRelayServiceField(
                    documentJson,
                    "retail",
                    "standard_minor",
                    Number((e.currentTarget as HTMLInputElement).value) || 100,
                  ),
                )}
            />
          </label>
          <label>
            <span>Retail Priority (minor)</span>
            <input
              type="number"
              min="1"
              value={Math.round(relayReport.retailPriorityCr * 100)}
              onchange={(e) =>
                onChange(
                  updateRelayServiceField(
                    documentJson,
                    "retail",
                    "priority_minor",
                    Number((e.currentTarget as HTMLInputElement).value) || 500,
                  ),
                )}
            />
          </label>
          <label>
            <span>Billing Sovereign (minor)</span>
            <input
              type="number"
              min="1"
              value={Math.round(relayReport.billingSovereignCr * 100)}
              onchange={(e) =>
                onChange(
                  updateRelayServiceField(
                    documentJson,
                    "billing_tariff",
                    "sovereign_minor",
                    Number((e.currentTarget as HTMLInputElement).value) || 50000,
                  ),
                )}
            />
          </label>
          <label>
            <span>Window Start (s)</span>
            <input
              type="number"
              min="0"
              step="300"
              aria-label="Relay window start seconds"
              value={relayReport.windowStartS}
              onchange={(e) =>
                onChange(
                  updateRelayServiceField(
                    documentJson,
                    "policy",
                    "window_start_s",
                    Math.max(0, Number((e.currentTarget as HTMLInputElement).value) || 0),
                  ),
                )}
            />
          </label>
          <label>
            <span>Window Duration (s)</span>
            <input
              type="number"
              min="60"
              step="300"
              aria-label="Relay window duration seconds"
              value={relayReport.windowDurationS}
              onchange={(e) =>
                onChange(
                  updateRelayServiceField(
                    documentJson,
                    "policy",
                    "window_duration_s",
                    Math.max(60, Number((e.currentTarget as HTMLInputElement).value) || 60),
                  ),
                )}
            />
          </label>
        </div>

        <div class="gov-list">
          <strong>Concession Governments ({relayReport.governments.length})</strong>
          <div class="inline-add-row">
            <input
              type="text"
              aria-label="New concession port"
              placeholder="port id (e.g. titan_port)"
              bind:value={newGovPort}
            />
            <input
              type="text"
              aria-label="New concession government"
              placeholder="Government"
              bind:value={newGovName}
            />
            <input
              type="text"
              aria-label="New concession institution"
              placeholder="Institution"
              bind:value={newGovInstitution}
            />
            <button
              type="button"
              class="fix-btn"
              disabled={!newGovPort.trim()}
              onclick={() => {
                const next = addRelayGovernment(
                  documentJson,
                  newGovPort,
                  newGovName,
                  newGovInstitution,
                );
                if (next !== documentJson) {
                  newGovPort = "";
                  onChange(next);
                }
              }}
            >
              + Add Concession
            </button>
          </div>
          {#each relayReport.governments as gov, idx (`${gov.port}-${idx}`)}
            <div class="gov-row">
              <code>{gov.port}</code>
              <span>{gov.government}</span>
              <span class="muted">({gov.institution})</span>
              <button
                type="button"
                class="del-btn"
                aria-label="Remove concession {gov.port}"
                onclick={() => onChange(removeRelayGovernment(documentJson, idx))}
              >
                ×
              </button>
            </div>
          {/each}
        </div>
      </div>
    </div>
  </div>
{:else if shape === "proving_conduct" && conductReport}
  <div class="rc-studio">
    <div class="rc-summary">
      <span class="pill">
        Conduct Suite: <strong>{conductReport.name}</strong>
      </span>
      <span class="pill">
        Convoy: <strong>{conductReport.escortUnit} + {conductReport.carrierUnit}</strong>
      </span>
      <span class="pill">
        Cargo: <strong>{conductReport.cargoQty}× {conductReport.cargoCommodity} (gr {conductReport.cargoGrade}, max {conductReport.cargoMaxMassKg} kg)</strong>
      </span>
      <span class="pill">
        Seeds: <strong>{conductReport.seeds.length} ({conductReport.maximumS}s cap)</strong>
      </span>
    </div>

    <div class="rc-summary" data-testid="proving-conduct-presets">
      <span class="muted">Convoy Doctrine Presets:</span>
      {#each PROVING_CONDUCT_PRESETS as preset (preset.id)}
        <button
          type="button"
          class="fix-btn"
          title={preset.summary}
          onclick={() => onChange(applyProvingConductPreset(documentJson, preset.id))}
        >
          {preset.shortLabel}
        </button>
      {/each}
    </div>

    <div class="rc-audit" class:warn={!suiteReadiness.readyForRelease} data-testid="relay-conduct-readiness-bar">
      <div class="rc-audit-head">
        <span>
          Proving Conduct Readiness: <strong>Grade {suiteReadiness.grade} ({suiteReadiness.readinessScore}%)</strong>
          · {suiteReadiness.totalErrors} err / {suiteReadiness.totalWarnings} warn · Escort {suiteReadiness.escortCaseCount} / Transit {suiteReadiness.transitCaseCount}
        </span>
        {#if suiteReadiness.autoFixableCount > 0}
          <button
            type="button"
            class="fix-btn"
            data-testid="relay-conduct-heal-btn"
            onclick={handleHealSuite}
          >
            Heal Proving Conduct ({suiteReadiness.autoFixableCount})
          </button>
        {/if}
      </div>
    </div>

    {#if conductAudit}
      <div class="rc-audit" class:warn={conductAudit.findings.length > 0} data-testid="proving-conduct-audit">
        <div class="rc-audit-head">
          <span>
            Cross-Pack Conduct Health: <strong>{conductAudit.conductScore}%</strong>
            ({conductAudit.errorCount} errors, {conductAudit.warningCount} warnings{#if conductAudit.cargoLotMassKg > 0} · Lot: {conductAudit.cargoLotMassKg}/{conductAudit.cargoLimitMassKg} kg, {conductAudit.cargoLotVolL}/{conductAudit.cargoLimitVolL} L{/if})
          </span>
          {#if conductAudit.findings.length > 0}
            <button type="button" class="fix-btn" onclick={handleRepairConduct}>
              Repair Conduct Matrix &amp; Cargo Bounds
            </button>
          {/if}
        </div>
        {#if conductAudit.findings.length > 0}
          <ul class="audit-list">
            {#each conductAudit.findings as f, idx (idx)}
              <li class:err={f.severity === "error"}>[{f.code}] {f.message}</li>
            {/each}
          </ul>
        {/if}
      </div>
    {/if}

    {#if conductReport.warnings.length > 0}
      <div class="rc-warn" role="status">
        {#each conductReport.warnings as w, idx (idx)}
          <span>Warning: {w}</span>
        {/each}
      </div>
    {/if}

    <div class="rc-card">
      <div class="rc-audit-head">
        <strong>Safe-Conduct Role Coverage Matrix (Escort {conductReport.escortCount} · Transit {conductReport.transitCount})</strong>
        <div class="inline-add-row">
          <input
            type="text"
            aria-label="New proving conduct case"
            placeholder="new_case_name"
            bind:value={newConductCase}
          />
          <button
            type="button"
            class="fix-btn"
            disabled={!newConductCase.trim()}
            onclick={() => {
              const next = addProvingConductCase(documentJson, newConductCase);
              if (next !== documentJson) {
                newConductCase = "";
                onChange(next);
              }
            }}
          >
            + Add Case
          </button>
        </div>
      </div>
      <table class="case-table">
        <thead>
          <tr>
            <th>Proving Case</th>
            <th>Escort Role</th>
            <th>Transit Role</th>
            <th>Action</th>
          </tr>
        </thead>
        <tbody>
          {#each conductReport.rows as row (row.name)}
            <tr class:uncov={row.uncovered}>
              <td><code>{row.name}</code></td>
              <td>
                <button
                  type="button"
                  class="role-btn"
                  class:on={row.inEscort}
                  aria-label="Toggle Escort case {row.name}"
                  onclick={() =>
                    onChange(toggleConductRoleCase(documentJson, "escort_cases", row.name))}
                >
                  {row.inEscort ? "Assigned" : "Off"}
                </button>
              </td>
              <td>
                <button
                  type="button"
                  class="role-btn"
                  class:on={row.inTransit}
                  aria-label="Toggle Transit case {row.name}"
                  onclick={() =>
                    onChange(toggleConductRoleCase(documentJson, "transit_cases", row.name))}
                >
                  {row.inTransit ? "Assigned" : "Off"}
                </button>
              </td>
              <td>
                <button
                  type="button"
                  class="del-btn"
                  aria-label="Remove conduct case {row.name}"
                  disabled={conductReport.rows.length <= 1}
                  onclick={() => onChange(removeProvingConductCase(documentJson, row.name))}
                >
                  ×
                </button>
              </td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  </div>
{/if}

<style>
  .rc-studio {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .rc-summary,
  .sim-strip,
  .rc-warn {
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
    border-color: rgba(52, 211, 153, 0.5);
    color: #a7f3d0;
  }
  .pill.err {
    border-color: rgba(248, 113, 113, 0.5);
    color: #fecaca;
  }
  .rc-warn {
    padding: 6px 8px;
    border-radius: 5px;
    background: rgba(127, 29, 29, 0.28);
    border: 1px solid rgba(248, 113, 113, 0.45);
    color: #fecaca;
    font-size: 11px;
  }
  .rc-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
    gap: 8px;
  }
  .rc-card {
    padding: 8px;
    border-radius: 6px;
    background: rgba(15, 23, 42, 0.82);
    border: 1px solid rgba(148, 163, 184, 0.22);
    display: flex;
    flex-direction: column;
    gap: 6px;
    font-size: 11px;
  }
  .slider-lbl {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .win-svg {
    width: 100%;
    height: auto;
    display: block;
  }
  .axis-lbl {
    font-size: 8px;
    fill: #94a3b8;
  }
  .field-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(120px, 1fr));
    gap: 6px;
  }
  .field-grid label {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .field-grid input,
  .inline-add-row input {
    background: rgba(2, 6, 23, 0.88);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #f8fafc;
    border-radius: 3px;
    padding: 3px 5px;
    font-size: 11px;
  }
  .inline-add-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 5px;
  }
  .inline-add-row input {
    width: 110px;
  }
  .del-btn {
    background: rgba(239, 68, 68, 0.16);
    border: 1px solid rgba(248, 113, 113, 0.45);
    color: #fca5a5;
    border-radius: 3px;
    padding: 1px 6px;
    font-size: 11px;
    cursor: pointer;
  }
  .del-btn:disabled {
    opacity: 0.4;
    cursor: not-allowed;
  }
  .gov-list {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .gov-row {
    display: flex;
    gap: 6px;
    align-items: center;
  }
  .case-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 11px;
  }
  .case-table th,
  .case-table td {
    text-align: left;
    padding: 4px 6px;
    border-bottom: 1px solid rgba(148, 163, 184, 0.14);
  }
  .case-table tr.uncov td {
    background: rgba(127, 29, 29, 0.22);
  }
  .role-btn {
    background: rgba(30, 41, 59, 0.82);
    border: 1px solid rgba(148, 163, 184, 0.3);
    color: #94a3b8;
    border-radius: 4px;
    padding: 2px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .role-btn.on {
    background: rgba(16, 185, 129, 0.22);
    border-color: #34d399;
    color: #a7f3d0;
  }
  .muted {
    color: #94a3b8;
  }
  .rc-audit {
    padding: 6px 8px;
    border-radius: 5px;
    background: rgba(16, 185, 129, 0.08);
    border: 1px solid rgba(52, 211, 153, 0.32);
    font-size: 11px;
    color: #e2e8f0;
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .rc-audit.warn {
    background: rgba(217, 119, 6, 0.12);
    border-color: rgba(251, 191, 36, 0.45);
  }
  .rc-audit-head {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    align-items: center;
    gap: 6px;
  }
  .audit-list {
    margin: 0;
    padding-left: 16px;
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .audit-list li.err {
    color: #fca5a5;
  }
  .fix-btn {
    background: rgba(56, 189, 248, 0.18);
    border: 1px solid rgba(56, 189, 248, 0.55);
    color: #7dd3fc;
    border-radius: 4px;
    padding: 2px 8px;
    font-size: 11px;
    font-weight: 600;
    cursor: pointer;
  }
</style>
