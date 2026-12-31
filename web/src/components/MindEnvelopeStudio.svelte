<script lang="ts">
  // Inspector for a house doctrine's controls and manifest, and editor for the six-field stock
  // manifest. A house mind is read only here: its script, controls and manifest pin each other by
  // digest, so one of them changed alone is always refused.
  import type { JsonValue } from "../lib/proto";
  import type { StagedWorkspaceFile } from "../lib/content/workspace-pr";
  import { detectComponentDocShape } from "../lib/content/catalog-editor";
  import {
    analyzeDoctrineManifest,
    analyzeMindEnvelope,
    analyzeMindSuiteReadiness,
    auditMindDoctrineFleetMatrix,
    formatEnvelopeValue,
    type MindDoctrineBundleInput,
  } from "../lib/content/mind-envelope-studio";

  let {
    documentJson,
    shape,
    stagedFiles = [],
    onChange,
  }: {
    documentJson: JsonValue;
    shape: "mind_envelope" | "mind_manifest";
    stagedFiles?: readonly StagedWorkspaceFile[];
    onChange: (nextDoc: JsonValue) => void;
  } = $props();

  let selectedPreset = $state<string>("");
  let fleetCopyNote = $state<string>("");

  function normalizeMindStem(raw: string): string {
    const base = raw.replace(/\\/g, "/").split("/").pop() ?? raw;
    return base
      .replace(/\.manifest\.json$/i, "")
      .replace(/\.envelope\.json$/i, "")
      .replace(/\.rhai$/i, "")
      .replace(/\.json$/i, "")
      .trim() || "active_doctrine";
  }

  const envelope = $derived(
    shape === "mind_envelope" ? analyzeMindEnvelope(documentJson) : null,
  );
  const manifest = $derived(
    shape === "mind_manifest" ? analyzeDoctrineManifest(documentJson) : null,
  );
  const suiteReadiness = $derived(analyzeMindSuiteReadiness(documentJson, shape));
  const fleetMatrix = $derived.by(() => {
    const byStem = new Map<string, MindDoctrineBundleInput>();
    const activeStem =
      shape === "mind_manifest" && manifest?.contentId
        ? manifest.contentId
        : shape === "mind_manifest" && manifest?.name && manifest.name !== "Unnamed Doctrine"
          ? manifest.name.toLowerCase().replace(/[^a-z0-9]+/g, "_")
          : "active_doctrine";
    byStem.set(activeStem, {
      id: activeStem,
      manifestDoc: shape === "mind_manifest" ? documentJson : null,
      envelopeDoc: shape === "mind_envelope" ? documentJson : null,
    });
    for (const sf of stagedFiles) {
      const sShape = detectComponentDocShape(sf.currentDoc);
      if (sShape !== "mind_manifest" && sShape !== "mind_envelope" && sShape !== "mind_script") {
        continue;
      }
      const stem = normalizeMindStem(sf.repoPath || sf.id);
      const existing = byStem.get(stem) ?? { id: stem };
      if (sShape === "mind_manifest" && !existing.manifestDoc) {
        existing.manifestDoc = sf.currentDoc;
      } else if (sShape === "mind_envelope" && !existing.envelopeDoc) {
        existing.envelopeDoc = sf.currentDoc;
      } else if (sShape === "mind_script" && !existing.scriptSource) {
        const src = (sf.currentDoc as Record<string, unknown> | null)?.source;
        if (typeof src === "string") existing.scriptSource = src;
      }
      byStem.set(stem, existing);
    }
    return auditMindDoctrineFleetMatrix(Array.from(byStem.values()));
  });

  async function copyFleetMatrixMarkdown(): Promise<void> {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(fleetMatrix.markdownMatrix);
        fleetCopyNote = "Copied Fleet Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    fleetCopyNote = "Generated Fleet Matrix (.md)";
  }

  const activePreset = $derived(
    envelope
      ? envelope.presetNames.includes(selectedPreset)
        ? selectedPreset
        : (envelope.presetNames[0] ?? "")
      : "",
  );
</script>

{#snippet houseNote()}
  <div class="findings-box" role="note" data-testid="house-mind-note">
    <div class="finding-row">
      A house mind is read only here. Its script, controls and manifest pin each other by digest, so
      edit the three files together in the repository. The server compares the digests.
    </div>
  </div>
{/snippet}

{#if shape === "mind_envelope" && envelope}
  <div class="env-studio" aria-label="Mind doctrine envelope and preset studio">
    <div class="env-summary" data-testid="mind-suite-readiness-bar">
      <span class="pill">
        Advice score: <strong>{suiteReadiness.readinessScore}%</strong>
      </span>
      <span class="pill">
        {suiteReadiness.itemCount} control(s) · {suiteReadiness.presetCount} preset(s) · {suiteReadiness.totalErrors} err / {suiteReadiness.totalWarnings} warn
      </span>
    </div>
    <div class="env-summary" data-testid="mind-fleet-matrix-bar">
      <span class="pill">{fleetMatrix.summary}</span>
      <button
        type="button"
        class="toggle-btn"
        data-testid="copy-mind-fleet-md-btn"
        onclick={() => void copyFleetMatrixMarkdown()}
      >
        {fleetCopyNote || "Copy Fleet Matrix (.md)"}
      </button>
    </div>
    <div class="env-summary">
      <span class="pill accent">Class {envelope.declaredClass}</span>
      {#if envelope.mindAbi}
        <span class="pill">ABI: <code>{envelope.mindAbi}</code></span>
      {/if}
      <span class="pill">
        Controls: <strong>{envelope.fields.length}</strong> ({envelope.sections.length} section{envelope.sections.length === 1 ? "" : "s"})
      </span>
      <span class="pill">
        Presets: <strong>{envelope.presetNames.length}</strong>
      </span>
      <span class="pill" class:good={envelope.score === 100} class:warn={envelope.score < 100}>
        Envelope Integrity: <strong>{envelope.score}%</strong>
      </span>
    </div>

    {@render houseNote()}

    {#if envelope.findings.length > 0}
      <div class="findings-box" aria-label="Envelope validation findings">
        {#each envelope.findings as f, idx (idx)}
          <div class="finding-row" class:err={f.severity === "error"}>
            [{f.code}] {f.message}
          </div>
        {/each}
      </div>
    {/if}

    <div class="preset-bar">
      <span class="bar-label">Active Preset:</span>
      {#each envelope.presetNames as pName (pName)}
        <button
          type="button"
          class="preset-pill"
          class:active={activePreset === pName}
          onclick={() => (selectedPreset = pName)}
        >
          {pName}
        </button>
      {/each}
    </div>

    {#each envelope.sections as sec (sec.id)}
      <div class="sec-card">
        <div class="sec-head">
          <strong>{sec.label}</strong>
          <span class="station-tag">station: {sec.station}</span>
        </div>

        <div class="controls-grid">
          {#each sec.fields as field (field.id)}
            {@const pMap = activePreset ? envelope.presets[activePreset] : undefined}
            {@const curVal = pMap && field.id in pMap ? pMap[field.id] : field.defaultValue}
            <div class="ctrl-card">
              <div class="ctrl-top">
                <span class="ctrl-label">{field.label}</span>
                <span class="ctrl-val">{formatEnvelopeValue(field, curVal)}</span>
              </div>

              {#if field.kind === "slider"}
                <div class="range-meta">
                  <span>{formatEnvelopeValue(field, field.min)}</span>
                  <span>step {field.step} · default {formatEnvelopeValue(field, field.defaultValue)}</span>
                  <span>{formatEnvelopeValue(field, field.max)}</span>
                </div>
              {:else if field.kind === "choice"}
                <div class="range-meta"><span>{field.choices.join(" · ")}</span></div>
              {/if}

              {#if field.help}
                <div class="ctrl-help">{field.help}</div>
              {/if}
            </div>
          {/each}
        </div>
      </div>
    {/each}

    {#if envelope.presetNames.length > 1 && envelope.comparisonRows.length > 0}
      <div class="sec-card">
        <div class="sec-head">
          <strong>Preset Comparison Matrix</strong>
          <span class="station-tag">
            {envelope.comparisonRows.filter((r) => r.differsAcrossPresets).length} differing parameter(s)
          </span>
        </div>
        <table class="cmp-table">
          <thead>
            <tr>
              <th>Control</th>
              {#each envelope.presetNames as pName (pName)}
                <th>{pName}</th>
              {/each}
            </tr>
          </thead>
          <tbody>
            {#each envelope.comparisonRows as row (row.fieldId)}
              <tr class:diff={row.differsAcrossPresets}>
                <td>{row.label}</td>
                {#each envelope.presetNames as pName (pName)}
                  <td>{row.values[pName] ?? "—"}</td>
                {/each}
              </tr>
            {/each}
          </tbody>
        </table>
      </div>
    {/if}
  </div>
{:else if shape === "mind_manifest" && manifest}
  {@const man = documentJson as Record<string, unknown>}
  <div class="env-studio" aria-label="Mind doctrine manifest inspector">
    <div class="env-summary" data-testid="mind-suite-readiness-bar">
      <span class="pill">
        Advice score: <strong>{suiteReadiness.readinessScore}%</strong>
      </span>
      <span class="pill">
        {suiteReadiness.totalErrors} err / {suiteReadiness.totalWarnings} warn
      </span>
    </div>
    <div class="env-summary">
      <span class="pill accent">Class {manifest.declaredClass}</span>
      <span class="pill">Ops Ceiling: <strong>{manifest.opsCeiling}</strong></span>
      {#if manifest.contentId}
        <span class="pill">ID: <code>{manifest.contentId}</code> v{manifest.contentVersion ?? 1}</span>
      {/if}
      {#if manifest.mindAbi}
        <span class="pill">ABI: <code>{manifest.mindAbi}</code></span>
      {/if}
      {#if manifest.sourceBytes > 0}
        <span class="pill">Source: <strong>{manifest.sourceBytes} B</strong></span>
      {/if}
    </div>
    <div class="env-summary" data-testid="mind-fleet-matrix-bar">
      <span class="pill">{fleetMatrix.summary}</span>
      <button
        type="button"
        class="toggle-btn"
        data-testid="copy-mind-fleet-md-btn"
        onclick={() => void copyFleetMatrixMarkdown()}
      >
        {fleetCopyNote || "Copy Fleet Matrix (.md)"}
      </button>
    </div>

    {#if manifest.isHouseOrAcceptance}
      {@render houseNote()}
    {/if}

    {#if manifest.warnings.length > 0}
      <div class="findings-box">
        {#each manifest.warnings as w, idx (idx)}
          <div class="finding-row err">{w}</div>
        {/each}
      </div>
    {/if}

    <div class="sec-card">
      <div class="sec-head">
        <strong>Doctrine Manifest: {manifest.name}</strong>
        {#if manifest.status}
          <span class="station-tag">{manifest.status}</span>
        {/if}
      </div>
      {#if !manifest.isHouseOrAcceptance}
        <div class="manifest-grid">
          <label class="m-field">
            <span>Doctrine Name</span>
            <input
              type="text"
              value={manifest.name}
              oninput={(e) =>
                onChange({ ...man, name: (e.currentTarget as HTMLInputElement).value } as JsonValue)}
            />
          </label>
          <label class="m-field">
            <span>Role</span>
            <input
              type="text"
              value={manifest.role}
              oninput={(e) =>
                onChange({ ...man, role: (e.currentTarget as HTMLInputElement).value } as JsonValue)}
            />
          </label>
          <label class="m-field">
            <span>Declared Core Class</span>
            <select
              value={manifest.declaredClass}
              onchange={(e) => {
                const cls = (e.currentTarget as HTMLSelectElement).value;
                const ceiling = cls === "III" ? 4500 : cls === "II" ? 3000 : 1500;
                onChange({ ...man, rated_class: cls, ops_ceiling: ceiling } as JsonValue);
              }}
            >
              <option value="I">Class I (1,500 ops)</option>
              <option value="II">Class II (3,000 ops)</option>
              <option value="III">Class III (4,500 ops)</option>
            </select>
          </label>
          <label class="m-field">
            <span>Ops Ceiling</span>
            <input
              type="number"
              min="250"
              max="4500"
              step="250"
              value={manifest.opsCeiling}
              oninput={(e) => {
                const val = Math.max(250, Number((e.currentTarget as HTMLInputElement).value) || 250);
                onChange({ ...man, ops_ceiling: val } as JsonValue);
              }}
            />
          </label>
        </div>
      {/if}

      {#if manifest.sourceSha256}
        <div class="hash-row">
          <span>Source SHA-256:</span>
          <code>{manifest.sourceSha256}</code>
        </div>
      {/if}
      {#if manifest.envelopeSha256}
        <div class="hash-row">
          <span>Envelope SHA-256:</span>
          <code>{manifest.envelopeSha256}</code>
        </div>
      {/if}
    </div>

    {#if manifest.profiles.length > 0}
      <div class="sec-card">
        <div class="sec-head">
          <strong>Declared Profiles &amp; Roles ({manifest.profiles.length})</strong>
        </div>
        <div class="profile-list">
          {#each manifest.profiles as pr, idx (idx)}
            <div class="profile-item">
              <strong>{pr.name}{#if pr.order} ({pr.order}){/if}</strong>
              <span>{pr.behavior}</span>
            </div>
          {/each}
        </div>
      </div>
    {/if}

    {#if manifest.functions.length > 0 || manifest.memoryKeys.length > 0}
      <div class="sec-card">
        <div class="sec-head">
          <strong>Declared Entrypoints &amp; Memory Footprint</strong>
          <span class="station-tag">
            {manifest.functions.length} fn · {manifest.memoryKeys.length} keys
          </span>
        </div>
        {#if manifest.functions.length > 0}
          <div class="chip-row">
            {#each manifest.functions as fn (fn)}
              <span class="chip">{fn}()</span>
            {/each}
          </div>
        {/if}
        {#if manifest.memoryKeys.length > 0}
          <div class="chip-row">
            {#each manifest.memoryKeys as key (key)}
              <span class="chip mem">{key}</span>
            {/each}
          </div>
        {/if}
      </div>
    {/if}

    {#if manifest.authoringChoices || manifest.authority}
      <div class="sec-card">
        {#if manifest.authoringChoices}
          <div class="note-block">
            <strong>Authoring Choices:</strong> {manifest.authoringChoices}
          </div>
        {/if}
        {#if manifest.authority}
          <div class="note-block">
            <strong>Authority Scope:</strong> {manifest.authority}
          </div>
        {/if}
      </div>
    {/if}
  </div>
{/if}

<style>
  .env-studio {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
  .env-summary {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 8px 10px;
  }
  .pill {
    font-size: 11px;
    padding: 2px 8px;
    border-radius: 999px;
    background: #21262d;
    color: #c9d1d9;
  }
  .pill.accent {
    background: #1f3349;
    color: #79c0ff;
  }
  .pill.good {
    background: #1b3828;
    color: #56d364;
  }
  .pill.warn {
    background: #3d2c12;
    color: #f0b72f;
  }
  .toggle-btn {
    border-radius: 4px;
    padding: 3px 8px;
    font-size: 11px;
    cursor: pointer;
    border: 1px solid #30363d;
    background: #21262d;
    color: #c9d1d9;
  }
  .findings-box {
    display: flex;
    flex-direction: column;
    gap: 4px;
    background: #1b1414;
    border: 1px solid #6e2d2d;
    border-radius: 6px;
    padding: 8px;
  }
  .finding-row {
    font-size: 11px;
    color: #f0b72f;
  }
  .finding-row.err {
    color: #ff7b72;
  }
  .preset-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 8px 10px;
  }
  .bar-label {
    font-size: 11px;
    color: #8b949e;
  }
  .preset-pill {
    font-size: 11px;
    padding: 3px 10px;
    border-radius: 999px;
    border: 1px solid #30363d;
    background: #0d1117;
    color: #c9d1d9;
    cursor: pointer;
  }
  .preset-pill.active {
    background: #1f3349;
    border-color: #58a6ff;
    color: #79c0ff;
  }
  .sec-card {
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 10px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .sec-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 8px;
    font-size: 12px;
    color: #e6edf3;
  }
  .station-tag {
    font-size: 10px;
    padding: 2px 6px;
    border-radius: 4px;
    background: #21262d;
    color: #8b949e;
  }
  .controls-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(230px, 1fr));
    gap: 8px;
  }
  .ctrl-card {
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 5px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 5px;
  }
  .ctrl-top {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 6px;
    font-size: 11px;
  }
  .ctrl-label {
    color: #e6edf3;
    font-weight: 600;
  }
  .ctrl-val {
    color: #79c0ff;
    font-family: monospace;
  }
  .range-meta {
    display: flex;
    justify-content: space-between;
    font-size: 10px;
    color: #8b949e;
  }
  .ctrl-help {
    font-size: 10px;
    color: #8b949e;
    line-height: 1.35;
  }
  .cmp-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 11px;
  }
  .cmp-table th,
  .cmp-table td {
    text-align: left;
    padding: 4px 6px;
    border-bottom: 1px solid #21262d;
  }
  .cmp-table th {
    color: #8b949e;
  }
  .cmp-table tr.diff td {
    color: #79c0ff;
    background: rgba(56, 139, 253, 0.08);
  }
  .manifest-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(175px, 1fr));
    gap: 8px;
  }
  .m-field {
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 11px;
    color: #8b949e;
  }
  .m-field input,
  .m-field select {
    background: #0d1117;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 12px;
  }
  .hash-row {
    font-size: 11px;
    color: #8b949e;
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    word-break: break-all;
  }
  .profile-list {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .profile-item {
    background: #0d1117;
    border: 1px solid #21262d;
    border-radius: 4px;
    padding: 6px 8px;
    font-size: 11px;
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .chip-row {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
  .chip {
    font-size: 10px;
    padding: 2px 6px;
    border-radius: 4px;
    background: #1f3349;
    color: #79c0ff;
    font-family: monospace;
  }
  .chip.mem {
    background: #21262d;
    color: #c9d1d9;
  }
  .note-block {
    font-size: 11px;
    color: #8b949e;
    line-height: 1.4;
  }
</style>
