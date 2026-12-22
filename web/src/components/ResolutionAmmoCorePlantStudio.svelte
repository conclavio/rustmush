<script lang="ts">
  // Visual Direct-Fire Resolution Curve, Ammunition Breach Matrix, Compute Core
  // Capabilities, and Power Plant Lifecycle editors (Content Studio PR 25).
  import type { JsonValue } from "$lib/proto";
  import { SHIPPED_GUNS, SUITE_SCOPE_NOTE, type GunCatalog } from "$lib/content/shipped-guns";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import {
    AMMUNITION_PRESETS,
    COMPUTE_CORE_PRESETS,
    POWER_PLANT_PRESETS,
    RESOLUTION_CURVE_PRESETS,
    analyzeAmmunition,
    analyzeBallisticsPowerPackReadiness,
    analyzeComputeCore,
    analyzePowerPlant,
    analyzeResolution,
    auditCatalogBallisticsPowerSuite,
    buildAmmunitionPresetPatch,
    buildComputeCorePresetPatch,
    buildPowerPlantPresetPatch,
    buildResolutionPresetPatch,
    evaluateReferenceEngagements,
    evaluateResolutionShot,
    healBallisticsPowerPack,
    MAX_ERROR_WEIGHT,
    mergeErrorTerms,
    isBallisticsPowerPackDoc,
    normalizePowerPlant,
    normalizeResolutionCurve,
    type AmmunitionPresetId,
    type BallisticsPowerCatalogPackInput,
    type ComputeCorePresetId,
    type PowerPlantPresetId,
    type ResolutionCurvePresetId,
  } from "$lib/content/ballistics-power-studio";
  import { isGroundWeaponPackDoc } from "$lib/content/ground-weapon-audit";

  let {
    kind,
    def,
    documentJson = null,
    stagedFiles = [],
    guns = SHIPPED_GUNS,
    onPatch,
    onChangeDoc,
  }: {
    kind: string;
    def: Record<string, unknown>;
    documentJson?: JsonValue | null;
    stagedFiles?: readonly StagedWorkspaceFile[];
    guns?: GunCatalog;
    onPatch: (patch: Record<string, unknown>) => void;
    onChangeDoc?: (next: JsonValue) => void;
  } = $props();

  let probeWidthCm = $state<number>(350);
  let probeRangeM = $state<number>(1000);
  let probeErrorMrad = $state<number>(3.0);

  const resolution = $derived(kind === "resolution" ? analyzeResolution(def) : null);
  const shotProbe = $derived(
    resolution ? evaluateResolutionShot(resolution, probeWidthCm, probeRangeM, probeErrorMrad) : null,
  );
  const referenceRows = $derived(resolution ? evaluateReferenceEngagements(resolution) : []);
  const ammo = $derived(kind === "ammunition" ? analyzeAmmunition(def) : null);
  const core = $derived(kind === "core" ? analyzeComputeCore(def) : null);
  const plant = $derived(kind === "plant" ? analyzePowerPlant(def) : null);
  const packReadiness = $derived(
    documentJson ? analyzeBallisticsPowerPackReadiness(documentJson) : null,
  );
  let supportSuiteCopyNote = $state<string>("");
  const catalogSupportSuite = $derived.by(() => {
    const packs: BallisticsPowerCatalogPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && (isBallisticsPowerPackDoc(documentJson) || isGroundWeaponPackDoc(documentJson))) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_support", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || (!isBallisticsPowerPackDoc(sf.currentDoc) && !isGroundWeaponPackDoc(sf.currentDoc))) {
        continue;
      }
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogBallisticsPowerSuite(packs, guns) : null;
  });

  async function copySupportSuiteMarkdown(): Promise<void> {
    if (!catalogSupportSuite) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(`${catalogSupportSuite.markdownReport}\n\n${SUITE_SCOPE_NOTE}`);
        supportSuiteCopyNote = "Copied Support Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    supportSuiteCopyNote = "Generated Support Matrix (.md)";
  }

  function handleHealPack(): void {
    if (!documentJson || !onChangeDoc) return;
    const healed = healBallisticsPowerPack(documentJson);
    if (healed.changed) onChangeDoc(healed.doc);
  }

  function updateKnot(idx: number, field: 0 | 1, val: number): void {
    if (!resolution) return;
    const nextCurve = resolution.knots.map((k, i): [number, number] =>
      i === idx
        ? field === 0
          ? [Math.max(0, Math.round(val)), k.pPermille]
          : [k.x, Math.max(0, Math.min(1000, Math.round(val)))]
        : [k.x, k.pPermille],
    );
    onPatch({ hit_curve: nextCurve });
  }

  function addKnot(): void {
    if (!resolution) return;
    const last = resolution.knots[resolution.knots.length - 1];
    const nextX = last ? last.x + 2000 : 1000;
    const nextP = last ? Math.min(1000, last.pPermille + 20) : 350;
    onPatch({
      hit_curve: [...resolution.knots.map((k) => [k.x, k.pPermille]), [nextX, nextP]],
    });
  }

  function removeKnot(idx: number): void {
    if (!resolution || resolution.knots.length <= 2) return;
    onPatch({
      hit_curve: resolution.knots
        .filter((_, i) => i !== idx)
        .map((k) => [k.x, k.pPermille]),
    });
  }

  function patchErrorTerm(key: string, val: number): void {
    const weight = Math.max(0, Math.min(MAX_ERROR_WEIGHT, Math.round(val)));
    onPatch({ error_terms: mergeErrorTerms(def.error_terms, { [key]: weight }) });
  }

  function handleNormalizeResolution(): void {
    const res = normalizeResolutionCurve(def);
    if (res.fixedCount > 0) onPatch(res.patch);
  }

  function handleNormalizePlant(): void {
    const res = normalizePowerPlant(def);
    if (res.fixedCount > 0) onPatch(res.patch);
  }

  function handleApplyAmmoPreset(presetId: AmmunitionPresetId): void {
    onPatch(buildAmmunitionPresetPatch(presetId));
  }

  function handleApplyCorePreset(presetId: ComputeCorePresetId): void {
    onPatch(buildComputeCorePresetPatch(presetId));
  }

  function handleApplyPlantPreset(presetId: PowerPlantPresetId): void {
    onPatch(buildPowerPlantPresetPatch(presetId));
  }

  function handleApplyResolutionPreset(presetId: ResolutionCurvePresetId): void {
    onPatch(buildResolutionPresetPatch(presetId, def.error_terms));
  }
</script>

{#if packReadiness && packReadiness.isBallisticsPowerPack}
  <div class="bp-card" data-testid="ballistics-power-readiness-bar">
    <div class="bp-head">
      <strong>
        Pack Readiness: Grade {packReadiness.grade} ({packReadiness.readinessScore}%)
      </strong>
      <div class="bp-pills">
        <span class="bp-pill">
          {packReadiness.totalEntries} entries · {packReadiness.totalErrors} err / {packReadiness.totalWarnings} warn
        </span>
        {#if packReadiness.coreCount > 0}
          <span class="bp-pill">
            Cores: {packReadiness.coveredCoreClasses.length}/3 classes
          </span>
        {/if}
        {#if packReadiness.plantCount > 0}
          <span class="bp-pill">
            Plants: {packReadiness.coveredPlantTiers.length}/6 tiers
          </span>
        {/if}
        {#if onChangeDoc && packReadiness.autoFixableCount > 0}
          <button
            type="button"
            class="bp-fix-btn"
            data-testid="ballistics-power-heal-btn"
            onclick={handleHealPack}
          >
            Heal Pack ({packReadiness.autoFixableCount})
          </button>
        {/if}
      </div>
    </div>
  </div>
{/if}

{#if catalogSupportSuite && catalogSupportSuite.totalSupportPacks > 0}
  <div class="bp-card" data-testid="catalog-ballistics-power-suite-bar">
    <div class="bp-head">
      <strong>
        Ground Support Matrix: Grade {catalogSupportSuite.grade} ({catalogSupportSuite.suiteScore}%)
      </strong>
      <div class="bp-pills">
        <span class="bp-pill">
          {catalogSupportSuite.readyPackCount}/{catalogSupportSuite.totalSupportPacks} packs · {catalogSupportSuite.ammunitionCount} ammo ({catalogSupportSuite.coveredPenetrationClasses.length}/5 pen) · {catalogSupportSuite.coreCount} core ({catalogSupportSuite.coveredCoreClasses.length}/3) · {catalogSupportSuite.plantCount} plant ({catalogSupportSuite.coveredPlantTiers.length}/6)
        </span>
        {#if catalogSupportSuite.totalWeaponsChecked > 0}
          <span class="bp-pill">
            Weapons linked: {catalogSupportSuite.linkedWeaponAmmoCount}/{catalogSupportSuite.totalWeaponsChecked}
          </span>
        {/if}
        <span class="bp-pill">{SUITE_SCOPE_NOTE}</span>
        <button
          type="button"
          class="bp-fix-btn"
          data-testid="copy-ballistics-power-suite-md-btn"
          onclick={copySupportSuiteMarkdown}
        >
          Copy Support Matrix (.md)
        </button>
        {#if supportSuiteCopyNote}
          <span data-testid="ballistics-power-suite-copy-note">{supportSuiteCopyNote}</span>
        {/if}
      </div>
    </div>
  </div>
{/if}

{#if kind === "resolution" && resolution && shotProbe}
  {@const maxX = Math.max(2000, ...resolution.knots.map((k) => k.x))}
  {@const toX = (x: number) => 30 + (Math.min(x, maxX) / maxX) * 280}
  {@const toY = (p: number) => 150 - (Math.max(0, Math.min(1000, p)) / 1000) * 130}
  {@const polyPts = resolution.knots.map((k) => `${toX(k.x).toFixed(1)},${toY(k.pPermille).toFixed(1)}`).join(" ")}
  <div class="bp-card">
    <div class="bp-head">
      <strong>Direct-Fire Hit-Probability Curve</strong>
      <span class="bp-pill">
        Probe: {shotProbe.hitChancePct}% (x={shotProbe.xRatio}, {shotProbe.angularSizeMrad} mrad)
      </span>
    </div>
    <div class="preset-strip" data-testid="resolution-curve-presets" role="group" aria-label="Direct-fire resolution curve presets">
      <span class="preset-lbl">Presets:</span>
      {#each RESOLUTION_CURVE_PRESETS as preset (preset.id)}
        <button
          type="button"
          class="bp-small-btn"
          onclick={() => handleApplyResolutionPreset(preset.id)}
        >
          {preset.shortLabel}
        </button>
      {/each}
    </div>
    <svg viewBox="0 0 330 170" class="bp-svg" aria-label="Direct-fire hit probability curve">
      <rect x="30" y="20" width="280" height={toY(resolution.pMax) - 20} fill="rgba(248,81,73,0.12)" />
      <rect x="30" y={toY(resolution.pMin)} width="280" height={150 - toY(resolution.pMin)} fill="rgba(248,81,73,0.12)" />
      <line x1="30" y1="150" x2="310" y2="150" stroke="#30363d" />
      <line x1="30" y1="20" x2="30" y2="150" stroke="#30363d" />
      <line x1="30" y1={toY(resolution.pMax)} x2="310" y2={toY(resolution.pMax)} stroke="#f85149" stroke-dasharray="3 3" />
      <line x1="30" y1={toY(resolution.pMin)} x2="310" y2={toY(resolution.pMin)} stroke="#d29922" stroke-dasharray="3 3" />
      {#if polyPts}
        <polyline points={polyPts} fill="none" stroke="#58a6ff" stroke-width="2" />
      {/if}
      {#each resolution.knots as k, idx (idx)}
        <circle cx={toX(k.x)} cy={toY(k.pPermille)} r="3" fill="#79c0ff" />
      {/each}
      <circle
        cx={toX(shotProbe.xRatio)}
        cy={toY(shotProbe.clampedPermille)}
        r="5"
        fill="#3fb950"
        stroke="#ffffff"
        stroke-width="1.2"
      />
      <text x="26" y="24" text-anchor="end" fill="#8b949e" font-size="8">100%</text>
      <text x="26" y="88" text-anchor="end" fill="#8b949e" font-size="8">50%</text>
      <text x="26" y="152" text-anchor="end" fill="#8b949e" font-size="8">0%</text>
      <text x="170" y="166" text-anchor="middle" fill="#8b949e" font-size="8">
        x = angular_size_mrad * 1000 / error_mrad (0..{maxX})
      </text>
    </svg>

    <div class="bp-grid">
      <label class="bp-field">
        <span>Probe Target Width (cm)</span>
        <input type="number" min="20" step="25" bind:value={probeWidthCm} />
      </label>
      <label class="bp-field">
        <span>Probe Range (m)</span>
        <input type="number" min="50" step="100" bind:value={probeRangeM} />
      </label>
      <label class="bp-field">
        <span>Probe Error Cone (mrad)</span>
        <input type="number" min="0.2" step="0.5" bind:value={probeErrorMrad} />
      </label>
      <label class="bp-field">
        <span>Floor p_min (permille)</span>
        <input
          type="number"
          min="0"
          max="990"
          value={resolution.pMin}
          oninput={(e) => onPatch({ p_min: Number((e.currentTarget as HTMLInputElement).value) || 0 })}
        />
      </label>
      <label class="bp-field">
        <span>Ceiling p_max (permille)</span>
        <input
          type="number"
          min="10"
          max="1000"
          value={resolution.pMax}
          oninput={(e) => onPatch({ p_max: Number((e.currentTarget as HTMLInputElement).value) || 950 })}
        />
      </label>
    </div>
    {#if resolution.warnings.length > 0}
      <div class="bp-audit-warn" data-testid="resolution-curve-warnings">
        {#each resolution.warnings as w, idx (idx)}
          <div class="bp-warn">Warning: {w}</div>
        {/each}
        {#if normalizeResolutionCurve(def).fixedCount > 0}
          <button type="button" class="bp-fix-btn" onclick={handleNormalizeResolution}>
            Normalize Hit Curve &amp; Bounds
          </button>
        {/if}
      </div>
    {/if}

    <div class="bp-subbox" data-testid="resolution-error-terms">
      <div class="bp-head">
        <strong>Error-Cone Weight Multipliers (permille)</strong>
      </div>
      <div class="bp-grid">
        <label class="bp-field">
          <span>Shooter Speed</span>
          <input
            type="number"
            min="0"
            max={MAX_ERROR_WEIGHT}
            step="50"
            value={resolution.errorTerms.shooterSpeed}
            oninput={(e) => patchErrorTerm("shooter_speed", Number((e.currentTarget as HTMLInputElement).value) || 0)}
          />
        </label>
        <label class="bp-field">
          <span>Target Lateral</span>
          <input
            type="number"
            min="0"
            max={MAX_ERROR_WEIGHT}
            step="50"
            value={resolution.errorTerms.targetLateralSpeed}
            oninput={(e) => patchErrorTerm("target_lateral_speed", Number((e.currentTarget as HTMLInputElement).value) || 0)}
          />
        </label>
        <label class="bp-field">
          <span>Gunnery Weight</span>
          <input
            type="number"
            min="0"
            max={MAX_ERROR_WEIGHT}
            step="50"
            value={resolution.errorTerms.gunnery}
            oninput={(e) => patchErrorTerm("gunnery", Number((e.currentTarget as HTMLInputElement).value) || 0)}
          />
        </label>
        <label class="bp-field">
          <span>Sensor Condition</span>
          <input
            type="number"
            min="0"
            max={MAX_ERROR_WEIGHT}
            step="50"
            value={resolution.errorTerms.sensorCondition}
            oninput={(e) => patchErrorTerm("sensor_condition", Number((e.currentTarget as HTMLInputElement).value) || 0)}
          />
        </label>
        <label class="bp-field">
          <span>Beam Attenuation</span>
          <input
            type="number"
            min="0"
            max={MAX_ERROR_WEIGHT}
            step="50"
            value={resolution.errorTerms.beamAttenuation}
            oninput={(e) => patchErrorTerm("beam_attenuation", Number((e.currentTarget as HTMLInputElement).value) || 0)}
          />
        </label>
      </div>
    </div>

    <div class="bp-subbox" data-testid="resolution-knot-editor">
      <div class="bp-head">
        <strong>Hit-Curve Knots ({resolution.knots.length})</strong>
        <button type="button" class="bp-small-btn" onclick={addKnot}>+ Add Knot</button>
      </div>
      <div class="knot-list">
        {#each resolution.knots as k, idx (idx)}
          <div class="knot-row">
            <span class="knot-idx">#{idx + 1}</span>
            <input
              type="number"
              min="0"
              step="50"
              aria-label="Knot {idx + 1} x ratio"
              value={k.x}
              onchange={(e) => updateKnot(idx, 0, Number((e.currentTarget as HTMLInputElement).value) || 0)}
            />
            <input
              type="number"
              min="0"
              max="1000"
              step="10"
              aria-label="Knot {idx + 1} permille"
              value={k.pPermille}
              onchange={(e) => updateKnot(idx, 1, Number((e.currentTarget as HTMLInputElement).value) || 0)}
            />
            <span class="knot-pct">{(k.pPermille / 10).toFixed(1)}%</span>
            {#if resolution.knots.length > 2}
              <button type="button" class="bp-small-btn" onclick={() => removeKnot(idx)}>×</button>
            {/if}
          </div>
        {/each}
      </div>
    </div>

    <div class="bp-subbox" data-testid="resolution-reference-table">
      <strong>Canonical Engagement Table (Doc 16 §3.5)</strong>
      <div class="breach-list">
        {#each referenceRows as row (row.label)}
          <div class="breach-row">
            <span class="breach-lbl">{row.label}</span>
            <div class="bar-track">
              <div class="bar-fill hit-fill" style={`width: ${Math.min(100, row.hitChancePct)}%`}></div>
            </div>
            <span class="breach-val">{row.hitChancePct.toFixed(1)}% (x={row.xRatio})</span>
          </div>
        {/each}
      </div>
    </div>
  </div>
{:else if kind === "ammunition" && ammo}
  <div class="bp-card">
    <div class="bp-head">
      <strong>Ordnance &amp; Armor Breach Estimator</strong>
      <div class="bp-pills">
        {#if ammo.isBeam}
          <span class="bp-pill warn-pill">
            Beam 1/5th Armor ({ammo.effectiveArmorDamage} dmg/hit)
          </span>
        {/if}
        <span class="bp-pill">Total Load Output: {ammo.totalLoadDamage.toLocaleString()} dmg</span>
      </div>
    </div>
    <div class="preset-strip" role="group" aria-label="Ammunition archetype presets">
      <span class="preset-lbl">Presets:</span>
      {#each AMMUNITION_PRESETS as preset (preset.id)}
        <button
          type="button"
          class="bp-small-btn"
          onclick={() => handleApplyAmmoPreset(preset.id)}
        >
          {preset.shortLabel}
        </button>
      {/each}
    </div>
    <div class="bp-grid">
      <label class="bp-field">
        <span>Damage / Round</span>
        <input
          type="number"
          min="1"
          value={ammo.damage}
          oninput={(e) => onPatch({ damage: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1) })}
        />
      </label>
      <label class="bp-field">
        <span>Penetration Class</span>
        <select
          value={ammo.penetrationClass}
          onchange={(e) => onPatch({ penetration_class: (e.currentTarget as HTMLSelectElement).value })}
        >
          <option value="ball">ball</option>
          <option value="ap">ap</option>
          <option value="he">he</option>
          <option value="shaped">shaped</option>
          <option value="beam">beam</option>
          <option value="ke">ke</option>
          <option value="missile">missile</option>
        </select>
      </label>
      <label class="bp-field">
        <span>Rounds per Load</span>
        <input
          type="number"
          min="1"
          value={ammo.countPerLoad}
          oninput={(e) => onPatch({ count_per_load: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1) })}
        />
      </label>
    </div>
    {#if ammo.warnings.length > 0}
      <div class="bp-audit-warn">
        {#each ammo.warnings as w, idx (idx)}
          <div class="bp-warn">Warning: {w}</div>
        {/each}
      </div>
    {/if}
    <div class="breach-list" aria-label="Armor breach benchmark matrix">
      {#each ammo.benchmarks as b (b.plateLabel)}
        <div class="breach-row">
          <span class="breach-lbl">{b.plateLabel} ({b.armorPoints})</span>
          <div class="bar-track">
            <div class="bar-fill" style={`width: ${Math.min(100, b.loadPctUsed)}%`}></div>
          </div>
          <span class="breach-val">{b.roundsToBreach} rds ({b.loadPctUsed}% load)</span>
        </div>
      {/each}
    </div>
    <div class="bp-subbox" aria-label="Kill-shot armor penetration matrix">
      <strong>Kernel Kill-Shot Matrix (Armor + Internals)</strong>
      <div class="breach-list">
        {#each ammo.killMatrix as row (row.targetLabel)}
          <div class="breach-row kill-row">
            <span class="breach-lbl">{row.targetLabel} ({row.armorPoints}/{row.internalsPoints})</span>
            <div class="bar-track">
              <div
                class="bar-fill"
                class:hit-fill={!row.cannotBreach && row.killLoadPct <= 50}
                style={`width: ${row.cannotBreach ? 0 : Math.min(100, row.killLoadPct)}%`}
              ></div>
            </div>
            <span class="breach-val">
              {#if row.cannotBreach}
                Cannot breach
              {:else}
                {row.roundsToBreach} br / {row.roundsToKill} kill ({row.killsPerLoad}/load)
              {/if}
            </span>
          </div>
        {/each}
      </div>
    </div>
  </div>
{:else if kind === "core" && core}
  <div class="bp-card">
    <div class="bp-head">
      <strong>Compute Core Class &amp; Governance</strong>
      <span class="bp-pill" class:warn-pill={!core.governed}>
        Class {core.spec.coreClass} · {core.governed ? "Governed" : "Ungoverned"}
      </span>
    </div>
    <div class="preset-strip" role="group" aria-label="Compute core archetype presets">
      <span class="preset-lbl">Presets:</span>
      {#each COMPUTE_CORE_PRESETS as preset (preset.id)}
        <button
          type="button"
          class="bp-small-btn"
          onclick={() => handleApplyCorePreset(preset.id)}
        >
          {preset.shortLabel}
        </button>
      {/each}
    </div>
    <div class="bp-grid">
      <label class="bp-field">
        <span>Core Class</span>
        <select
          value={core.spec.coreClass}
          onchange={(e) => onPatch({ class: (e.currentTarget as HTMLSelectElement).value })}
        >
          <option value="I">Class I (Doctrine)</option>
          <option value="II">Class II (Line)</option>
          <option value="III">Class III (Command)</option>
        </select>
      </label>
      <label class="bp-check">
        <input
          type="checkbox"
          checked={core.governed}
          onchange={(e) => onPatch({ governed: (e.currentTarget as HTMLInputElement).checked })}
        />
        <span>Registry Governor Installed</span>
      </label>
    </div>
    <div class="spec-grid">
      <div class="spec-tile"><strong>{core.spec.opsPerThink.toLocaleString()}</strong><span>Ops / Think</span></div>
      <div class="spec-tile"><strong>{core.spec.thinkIntervalS}s</strong><span>Think Period</span></div>
      <div class="spec-tile"><strong>{core.spec.contactRows} ({core.spec.oddsRows} odds)</strong><span>Contacts</span></div>
      <div class="spec-tile"><strong>{core.spec.conditionSlots}</strong><span>Rule Slots</span></div>
      <div class="spec-tile"><strong>{core.spec.memoryKeys}</strong><span>Memory Keys</span></div>
    </div>
  </div>
{:else if kind === "plant" && plant}
  <div class="bp-card">
    <div class="bp-head">
      <strong>Power Plant Mass &amp; Lifecycle</strong>
      <span class="bp-pill">{plant.massTons} t · {plant.sizeTier} · {plant.fittingHullCount}/{plant.hullFits.length} hulls</span>
    </div>
    <div class="preset-strip" role="group" aria-label="Power plant archetype presets">
      <span class="preset-lbl">Presets:</span>
      {#each POWER_PLANT_PRESETS as preset (preset.id)}
        <button
          type="button"
          class="bp-small-btn"
          onclick={() => handleApplyPlantPreset(preset.id)}
        >
          {preset.shortLabel}
        </button>
      {/each}
    </div>
    <div class="bp-grid">
      <label class="bp-field">
        <span>Dry Mass (kg)</span>
        <input
          type="number"
          min="50"
          step="100"
          value={plant.massKg}
          oninput={(e) => onPatch({ mass_kg: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1) })}
        />
      </label>
      <label class="bp-field">
        <span>Lifecycle States (comma-separated)</span>
        <input
          type="text"
          value={plant.states.join(", ")}
          onchange={(e) =>
            onPatch({
              states: (e.currentTarget as HTMLInputElement).value
                .split(",")
                .map((s) => s.trim())
                .filter(Boolean),
            })}
        />
      </label>
    </div>
    <div class="bp-subbox" aria-label="Power plant hull mass-budget fit">
      <strong>Chassis Mass-Budget Fit (&le; 25% Hull Mass)</strong>
      <div class="breach-list">
        {#each plant.hullFits as hf (hf.hullLabel)}
          <div class="breach-row">
            <span class="breach-lbl">{hf.hullLabel}</span>
            <div class="bar-track">
              <div
                class="bar-fill"
                class:hit-fill={hf.fits}
                style={`width: ${Math.min(100, hf.massPct)}%`}
              ></div>
            </div>
            <span class="breach-val">{hf.massPct.toFixed(1)}% ({hf.fits ? "Fit" : "Heavy"})</span>
          </div>
        {/each}
      </div>
    </div>
    {#if plant.warnings.length > 0}
      <div class="bp-audit-warn" data-testid="plant-lifecycle-warnings">
        {#each plant.warnings as w, idx (idx)}
          <div class="bp-warn">Warning: {w}</div>
        {/each}
        <button type="button" class="bp-fix-btn" onclick={handleNormalizePlant}>
          Normalize Plant Lifecycle
        </button>
      </div>
    {/if}
  </div>
{/if}

<style>
  .bp-card {
    background: #0d1117;
    border: 1px solid #2b3240;
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .bp-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
  }
  .bp-pill {
    padding: 2px 8px;
    border-radius: 999px;
    background: rgba(88, 166, 255, 0.18);
    color: #79c0ff;
    font-size: 11px;
  }
  .bp-pill.warn-pill {
    background: rgba(248, 81, 73, 0.2);
    color: #ffa198;
  }
  .bp-svg {
    width: 100%;
    max-height: 190px;
    background: #080b10;
    border: 1px solid #21262d;
    border-radius: 4px;
  }
  .bp-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
    gap: 6px;
    align-items: end;
  }
  .bp-field {
    display: flex;
    flex-direction: column;
    gap: 2px;
    font-size: 11px;
    color: #c9d1d9;
  }
  .bp-field input,
  .bp-field select {
    background: #090c10;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font: inherit;
  }
  .bp-check {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    font-size: 11.5px;
    color: #e6edf3;
    padding-bottom: 4px;
  }
  .breach-list {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .breach-row {
    display: grid;
    grid-template-columns: 120px 1fr 110px;
    align-items: center;
    gap: 6px;
    font-size: 11px;
  }
  .breach-lbl {
    color: #c9d1d9;
  }
  .breach-val {
    text-align: right;
    color: #79c0ff;
    font-family: monospace;
  }
  .bar-track {
    height: 7px;
    background: #161b22;
    border-radius: 999px;
    overflow: hidden;
  }
  .bar-fill {
    height: 100%;
    background: #d29922;
  }
  .spec-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(105px, 1fr));
    gap: 6px;
  }
  .spec-tile {
    background: rgba(255, 255, 255, 0.03);
    border: 1px solid #21262d;
    border-radius: 5px;
    padding: 6px;
    display: flex;
    flex-direction: column;
    gap: 2px;
    text-align: center;
    font-size: 11px;
  }
  .spec-tile strong {
    color: #7ee787;
    font-size: 13px;
  }
  .spec-tile span {
    color: #8b949e;
    font-size: 10px;
  }
  .bp-warn {
    color: #ff7b72;
    font-size: 11px;
  }
  .bp-audit-warn {
    display: flex;
    flex-direction: column;
    gap: 5px;
    padding: 6px 8px;
    border-radius: 5px;
    background: rgba(248, 81, 73, 0.08);
    border: 1px solid rgba(248, 81, 73, 0.35);
  }
  .bp-fix-btn,
  .bp-small-btn {
    align-self: flex-start;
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
  .bp-subbox {
    border-top: 1px solid #21262d;
    padding-top: 6px;
    display: flex;
    flex-direction: column;
    gap: 5px;
    font-size: 11px;
  }
  .knot-list {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .knot-row {
    display: grid;
    grid-template-columns: 28px 1fr 1fr 48px auto;
    align-items: center;
    gap: 5px;
  }
  .knot-row input {
    background: #090c10;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 2px 5px;
    font: inherit;
    font-size: 11px;
  }
  .knot-idx,
  .knot-pct {
    color: #8b949e;
    font-family: monospace;
  }
  .hit-fill {
    background: #3fb950;
  }
  .bp-pills,
  .preset-strip {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 5px;
  }
  .preset-lbl {
    font-size: 11px;
    color: #8b949e;
  }
  .kill-row {
    grid-template-columns: 140px 1fr 140px;
  }
</style>
